package dev.cordmic

import android.content.Context
import android.os.Build
import android.os.Process
import android.os.SystemClock
import android.util.Log
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.SocketTimeoutException
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import dev.cordmic.usb.TransportSink

/** Captures 5 ms frames and sends them over UDP to the PC on the USB-tethering link. */
class Streamer(context: Context, private val cfg: Config) {
    // Only the application context is kept.
    private val ctx: Context = context.applicationContext

    data class Config(
        val manualHost: String?,   // null/blank = auto discovery on the tethering subnet
        val port: Int = Protocol.DEFAULT_PORT,
        val preset: Int = 6,       // 6 VOICE_RECOGNITION, 7 VOICE_COMMUNICATION, 9 UNPROCESSED
        val useAAudio: Boolean = true,
        val sampleRate: Int = 48000,
        val frames: Int = 240,     // 5 ms @ 48 kHz
        val noiseCancellation: Boolean = true,
        val gainDb: Double = VoiceChain.DEFAULT_GAIN_DB,
        val noiseMode: NoiseMode = if (noiseCancellation) NoiseMode.LIGHT else NoiseMode.OFF,
        val voiceClarity: Boolean = true,
        val autoVolume: Boolean = true,
        val frontFocus: Boolean = true,
        val frontFocusAr: Boolean = false,
        val autoOptimize: Boolean = true,
        val userSetGain: Boolean = false,
        val upgradeGainNudge: Boolean = false,
        /** Pairing code (10 characters since protocol v2). When set, the phone streams only to a PC that proves it. */
        val pairingCode: String? = null,
    )

    @Volatile private var running = false
    @Volatile private var sock: DatagramSocket? = null
    /** Accessory (or test) sink; when open, audio is framed and sent here instead of UDP. */
    @Volatile var usbSink: TransportSink? = null
    @Volatile private var target: InetSocketAddress? = null
    @Volatile private var lastHeard = 0L
    /** Connection state shown by the app and the notification. */
    enum class State { STARTING, MIC_FAILED, WAITING_TETHER, SEARCHING, STREAMING, STOPPED }

    @Volatile var state: State = State.STARTING; private set
    /** PC address while [State.STREAMING]. */
    @Volatile var targetAddress: InetSocketAddress? = null; private set
    /** Name of the open capture engine ("AAudio" / "AudioRecord"), empty before the mic opens. */
    @Volatile var engineName: String = ""; private set
    /** Refreshed about once per second from the capture thread. */
    @Volatile var engineStats: EngineStats? = null; private set
    val engineInfo: String get() = engineStats?.toString().orEmpty()
    /** elapsedRealtime of the last HELLO/PING from the PC, 0 = never. */
    val lastHeardAt: Long get() = lastHeard
    private val peak = AtomicInteger(0)
    private val voice = VoiceChain(cfg.sampleRate)
    /** Live voice-chain controls. The PC can push a new value on PING; the phone UI writes these too. */
    @Volatile var noiseMode: NoiseMode = cfg.noiseMode
    var noiseCancellation: Boolean
        get() = noiseMode != NoiseMode.OFF
        set(value) { noiseMode = if (value) (if (noiseMode == NoiseMode.OFF) NoiseMode.LIGHT else noiseMode) else NoiseMode.OFF }
    @Volatile var voiceClarity: Boolean = cfg.voiceClarity
    @Volatile var agc: Boolean = cfg.autoVolume
    @Volatile var gainDb: Double = VoiceChain.clampGain(cfg.gainDb)
    /** True when the latest PING carried a GainExt block (1.1.1 PC). */
    @Volatile var peerGainExt: Boolean = false
        private set
    @Volatile var frontFocus: Boolean = cfg.frontFocus
    @Volatile var frontFocusAr: Boolean = cfg.frontFocusAr
    @Volatile var speechLow: Boolean = false
        private set
    @Volatile var dirCode: Int = if (cfg.frontFocus) 2 else 0
        private set
    @Volatile private var ctrlSeq = -1
    @Volatile private var reopenEngine = false
    @Volatile private var peerSync = false
    @Volatile private var wantDiag = false
    @Volatile private var wantPhoneKey = false
    val sync = SyncClock()
    val detectedSummary: String get() = DeviceProbe.summary
    private val platformNs = PlatformNs()
    /** 0.6.0: the PC runs Studio noise reduction (FLAG_STUDIO on the last PING); cleared when the PC goes quiet. */
    @Volatile var pcStudio: Boolean = false; private set
    /** 1.1.0: podcast voice chain wanted (default on; the PC can turn it off with FLAG_CHAIN_OFF). */
    @Volatile var podcastChain: Boolean = true; private set
    private val silenceWatch = SilenceWatch(ctx)
    /** 0.6.0: Android silenced this capture because another app uses the microphone. */
    val micSilenced: Boolean get() = silenceWatch.silenced
    private val nsCheck = NsSuspectDetector(blockMs = maxOf(1, cfg.frames * 1000 / cfg.sampleRate))
    @Volatile private var nsSuspected = false
    val noiseLatencyMs: Double get() = voice.noiseLatencyMs
    @Volatile var sent = 0L; private set
    @Volatile var sendErrors = 0L; private set
    private var audioThread: Thread? = null
    private var ctlThread: Thread? = null
    @Volatile private var manualAddr: InetAddress? = null
    // Pairing state, protocol v2 (control thread only, except the volatile fields).
    private val pairCode: String? = Pairing.normalize(cfg.pairingCode)
    /** A pairing code is set: audio goes only to a PC that completed the handshake, and every packet is tagged. */
    private val secure = pairCode != null
    private var pairKey: ByteArray? = null
    private var challengesSinceHello = 0
    @Volatile private var pairingAskedAt = 0L
    @Volatile private var pairingStuck = false
    /** The PC asked for a pairing code in the last 5 s and none is set, or the one set is not accepted. */
    val pairingNeeded: Boolean
        get() = pairingStuck && SystemClock.elapsedRealtime() - pairingAskedAt < 5000

    /** Authenticated session with one PC (protocol v2). Written by the control thread, read by the capture thread. */
    private class PcSession(val pc: InetAddress, val keys: Pairing.SessionKeys)
    @Volatile private var session: PcSession? = null
    private var pendingNc: ByteArray? = null
    private var pendingNp: ByteArray? = null
    private var pendingFrom: InetAddress? = null
    private var ctlSession: PcSession? = null
    private var ctlRx: PacketAuth? = null
    private var ctlTx: PacketAuth? = null
    private var lastPingSeq: Int? = null
    private var hellosWithoutChallenge = 0
    private var lastUnicastDiscover = 0L
    @Volatile private var pcNoPairingAt = 0L
    @Volatile private var pcOutdatedAt = 0L
    /** USB tether interface the socket is bound to (auto mode); only the PC on this link may control the phone. */
    @Volatile private var linkIface: TetherNet.Iface? = null

    /** A pairing code is set here, but the PC (seen in the last 5 s) does not ask for one; nothing is streamed. */
    val pcWithoutPairing: Boolean
        get() = pcNoPairingAt != 0L && SystemClock.elapsedRealtime() - pcNoPairingAt < 5000
    /** A PC running CordMic 1.1.1 or older (protocol version 1) was heard in the last 5 s. */
    val pcOutdated: Boolean
        get() = pcOutdatedAt != 0L && SystemClock.elapsedRealtime() - pcOutdatedAt < 5000

    fun start() {
        if (running) return
        running = true
        DeviceProbe.ensureStarted(ctx)
        DeviceProbe.refresh(ctx, tryOpen = false, reason = "session")
        DeviceProbe.markCaptureActive(true)
        silenceWatch.start() // before the capture thread calls startRecording()
        cfg.manualHost?.takeIf { it.isNotBlank() }?.let {
            val addr = InetAddress.getByName(it.trim()) // numeric IP: no DNS
            manualAddr = addr
            target = InetSocketAddress(addr, cfg.port)
        }
        audioThread = Thread(::audioLoop, "cordmic-audio").apply { start() }
        ctlThread = Thread(::controlLoop, "cordmic-ctl").apply { isDaemon = true; start() }
    }

    fun stop(reason: String = "stop") {
        Log.i(TAG, "stop reason: $reason")
        running = false
        audioThread?.join(1000)
        // A capture read blocked in the driver can outlive the join. The next session then waits for this thread to
        // release the microphone (captureLock) instead of failing to open it (0.6.1, audit L8).
        if (audioThread?.isAlive == true) Log.w(TAG, "capture thread still in a read after 1 s; next session will wait for it")
        val s = sock; val t = target; val ss = session
        if (s != null && t != null && (!secure || ss != null)) try {
            val b = ByteArray(Protocol.HEADER_SIZE + PacketAuth.TAG_SIZE)
            Protocol.writeHeader(b, Protocol.T_BYE, 0, 0, 0, 0)
            val n = if (ss != null) PacketAuth(ss.keys.phoneToPc).sign(b, Protocol.HEADER_SIZE) else Protocol.HEADER_SIZE
            s.send(DatagramPacket(b, n, t))
        } catch (_: Exception) {}
        try { usbSink?.sendBye() } catch (_: Exception) {}
        try { usbSink?.close() } catch (_: Exception) {}
        usbSink = null
        sock?.close(); sock = null
        ctlThread?.join(1000)
        state = State.STOPPED; targetAddress = null
        silenceWatch.stop()
        DeviceProbe.markCaptureActive(false)
    }

    /** Highest absolute PCM16 sample (0..32768) captured since the previous call. */
    fun takePeak(): Int = peak.getAndSet(0)

    fun applyFrontFocus(on: Boolean, fromUser: Boolean = true) {
        if (frontFocus == on) return
        if (fromUser) sync.bump(SyncField.FRONT_FOCUS, SyncOrigin.PHONE)
        frontFocus = on
        reopenEngine = true
    }

    fun applyFrontFocusAr(on: Boolean, fromUser: Boolean = true) {
        if (frontFocusAr == on) return
        if (fromUser) sync.bump(SyncField.FRONT_FOCUS_AR, SyncOrigin.PHONE)
        frontFocusAr = on
        if (on && !frontFocus) {
            if (fromUser) sync.bump(SyncField.FRONT_FOCUS, SyncOrigin.PHONE)
            frontFocus = true
        }
        reopenEngine = true
    }

    fun applyNoiseMode(mode: NoiseMode, fromUser: Boolean = true) {
        if (noiseMode == mode) return
        if (fromUser) sync.bump(SyncField.NOISE, SyncOrigin.PHONE)
        noiseMode = mode
    }

    fun applyClarity(on: Boolean, fromUser: Boolean = true) {
        if (voiceClarity == on) return
        if (fromUser) sync.bump(SyncField.CLARITY, SyncOrigin.PHONE)
        voiceClarity = on
    }

    fun applyAgc(on: Boolean, fromUser: Boolean = true) {
        if (agc == on) return
        if (fromUser) sync.bump(SyncField.AGC, SyncOrigin.PHONE)
        agc = on
    }

    fun applyGain(db: Double, fromUser: Boolean = true) {
        val v = VoiceChain.snapGain(db)
        if (kotlin.math.abs(gainDb - v) < 0.05) return
        // Value first, revision second: the control thread reads the revision, then the value. The other order let a PONG
        // carry the new revision with the old gain, and the PC kept the old gain for good.
        gainDb = v
        if (fromUser) sync.bump(SyncField.GAIN, SyncOrigin.PHONE)
    }

    private fun openEngine(): CaptureEngine? {
        val wantAaudio = cfg.useAAudio && !frontFocusAr
        if (wantAaudio) {
            val e = AAudioCapture(cfg.sampleRate, cfg.preset)
            if (e.open()) {
                dirCode = if (frontFocus) 2 else 0
                return e
            }
        }
        val e = AudioRecordCapture(cfg.sampleRate, cfg.preset, frontFocus)
        if (!e.open()) return null
        dirCode = e.dirCode
        return e
    }

    private fun ensureSocket(): DatagramSocket? {
        sock?.let { if (!it.isClosed) return it }
        val iface = TetherNet.find()
        if (iface == null && cfg.manualHost.isNullOrBlank()) return null
        return try {
            // Prefer the well-known port on the tether interface: the PC app (0.2+) then also finds us by
            // sending HELLO straight to <gateway>:port, even if Windows drops our broadcast DISCOVER.
            // Fall back to an ephemeral port if it is taken (e.g. a second instance).
            val s = if (iface != null) bindOrNull(InetSocketAddress(iface.local, cfg.port))
                ?: bindOrNull(InetSocketAddress(iface.local, 0))!!
            else DatagramSocket()
            s.broadcast = true
            s.trafficClass = 0xB8 // DSCP EF (expedited forwarding)
            s.soTimeout = 500
            s.sendBufferSize = 64 * 1024
            Log.i(TAG, "socket on ${iface?.name} ${s.localSocketAddress}")
            linkIface = iface
            sock = s
            s
        } catch (e: Exception) {
            Log.w(TAG, "socket: $e"); null
        }
    }

    // No SO_REUSEADDR (audit follow-up): with it another app could bind the same address and port and send as CordMic.
    // UDP has no TIME_WAIT, so a restarted session can rebind without it.
    private fun bindOrNull(addr: InetSocketAddress): DatagramSocket? = try {
        DatagramSocket(null).apply { reuseAddress = false; bind(addr) }
    } catch (e: Exception) {
        Log.w(TAG, "bind $addr: $e"); null
    }

    private fun sendDiscover(s: DatagramSocket) {
        val b = ByteArray(Protocol.HEADER_SIZE)
        Protocol.writeHeader(b, Protocol.T_DISCOVER, 0, nowUs(), 0, 0)
        val iface = TetherNet.find()
        manualAddr?.let { try { s.send(DatagramPacket(b, b.size, it, cfg.port)) } catch (_: Exception) {} ; return }
        val dests = listOfNotNull(iface?.broadcast, InetAddress.getByName("255.255.255.255"))
        for (d in dests) try { s.send(DatagramPacket(b, b.size, d, cfg.port)) } catch (_: Exception) {}
    }

    private fun audioLoop() {
        Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO)
        var holding = false
        while (running && !holding) {
            holding = try { captureLock.tryAcquire(200, TimeUnit.MILLISECONDS) } catch (_: InterruptedException) { false }
            if (!holding) state = State.STARTING
        }
        if (!holding) return
        try { captureLoop() } finally { captureLock.release() }
    }

    private fun captureLoop() {
        val buf = ByteArray(Protocol.HEADER_SIZE + cfg.frames * 2 + PacketAuth.TAG_SIZE)
        val pkt = DatagramPacket(buf, buf.size)
        var txSession: PcSession? = null
        var txAuth: PacketAuth? = null
        var flags = Protocol.flags(1, 0)
        var engine: CaptureEngine? = null
        var seq = 0
        var lastDiscover = 0L
        var lastSockTry = 0L
        var lastStats = 0L
        var measureFrames = 0
        var measureSumSq = 0.0
        var speechFrames = 0
        var speechSumSq = 0.0
        var measured = false
        val measureNeed = cfg.sampleRate * 2
        while (running) {
            if (reopenEngine && engine != null) {
                Log.i(TAG, "reopening capture for updated mic direction")
                engine.close(); engine = null; reopenEngine = false
            }
            if (engine == null) {
                engine = openEngine()
                if (engine == null) { state = State.MIC_FAILED; SystemClock.sleep(1000); continue }
                engineName = engine.name
                engineStats = engine.stats().copy(dirCode = dirCode, micCount = DeviceProbe.profile.micCount)
                DeviceProbe.noteEngine(engineStats!!, directionWorks = dirCode == 1)
                Log.i(TAG, engineInfo + " " + DeviceProbe.capabilityLog())
            }
            val n = engine.read(buf, Protocol.HEADER_SIZE, cfg.frames)
            if (n <= 0) { // error / disconnected (e.g. route change): reopen
                Log.w(TAG, "read returned $n, reopening ${engine.name}")
                engine.close(); engine = null; continue
            }
            if (!measured) {
                val (sumSq, peak) = DeviceProbe.measureBlock(buf, Protocol.HEADER_SIZE, n)
                measureSumSq += sumSq
                measureFrames += n
                if (peak > 1000) { speechSumSq += sumSq; speechFrames += n }
                if (measureFrames >= measureNeed) {
                    measured = true
                    val floor = DeviceProbe.rmsDbfs(measureSumSq, measureFrames)
                    val speech = if (speechFrames > cfg.sampleRate / 5)
                        DeviceProbe.rmsDbfs(speechSumSq, speechFrames) else null
                    DeviceProbe.noteLevels(floor, speech)
                    voice.setNoiseFloorDbfs(floor)
                    val speechAfter = speech?.let { it + gainDb }
                    speechLow = speechAfter != null && speechAfter < VoiceChain.SPEECH_LOW_DBFS
                    // 1.1.1: never auto-raise gain. The user sets it; peak protection may only reduce it.
                }
            }
            if (!nsCheck.done) {
                val (sumSq, pk) = DeviceProbe.measureBlock(buf, Protocol.HEADER_SIZE, n)
                nsCheck.feed(DeviceProbe.rmsDbfs(sumSq, n), speech = pk > 1000)
                if (nsCheck.suspected && !nsSuspected) { nsSuspected = true; Log.i(TAG, "device NS suspected (room tone fell > 8 dB after start)") }
            }
            // Light uses the platform suppressor when it is available (no extra delay).
            // Strong uses only our STFT so the two modes stay audibly different.
            // With PC Studio (0.6.0) everything but gain, clarity EQ and the limiter is bypassed (voicePlan).
            val studio = pcStudio && SystemClock.elapsedRealtime() - lastHeard < 3000
            platformNs.apply(engine.sessionId(), voicePlan(noiseMode, agc, studio, false).platformNs)
            val plan = voicePlan(noiseMode, agc, studio, platformNs.active, podcastChain)
            voice.podcast = plan.podcast
            voice.podcastParams = PodcastPresets.forNoise(noiseMode)
            voice.mode = plan.mode
            voice.expander = plan.expander // pause expander follows the user's choice, even with the platform suppressor
            voice.voiceClarity = voiceClarity
            voice.agc = plan.agc
            voice.gainDb = gainDb
            voice.process(buf, Protocol.HEADER_SIZE, n)
            // Level meter after gain, so the bar matches what the PC receives.
            val p = pcm16Peak(buf, Protocol.HEADER_SIZE, n)
            peak.accumulateAndGet(p) { a, b -> if (a > b) a else b }
            val now = SystemClock.elapsedRealtime()
            if (now - lastStats > 1000) { lastStats = now; engineStats = engine.stats() }
            val usb = usbSink
            val usbUp = usb != null && usb.isOpen
            val s = if (usbUp) null else (sock ?: if (now - lastSockTry > 1000) { lastSockTry = now; ensureSocket() } else null)
            if (!usbUp && s == null) { state = State.WAITING_TETHER; targetAddress = null; continue }
            val auto = cfg.manualHost.isNullOrBlank()
            if (auto && target != null && now - lastHeard > 3000) { target = null; session = null; Log.i(TAG, "PC timeout, rediscover") }
            if (!auto && secure && session != null && now - lastHeard > 3000) { session = null; Log.i(TAG, "PC session timeout, pairing again") }
            val ss = session
            // Protocol v2: with a pairing code, audio goes only to the PC that proved the code (PAIR_CONFIRM).
            val t = if (secure && (ss == null || target?.address != ss.pc)) null else target
            if (!usbUp && t == null) {
                state = State.SEARCHING; targetAddress = null
                if (now - lastDiscover > 500) { lastDiscover = now; sendDiscover(s!!) }
                continue
            }
            flags = Protocol.flags(1, 0, noiseCancellation, agc = agc, aaudio = engine.name == "AAudio")
            Protocol.writeHeader(buf, Protocol.T_AUDIO, seq++, nowUs(), n, flags)
            if (usbUp) {
                val body = Protocol.HEADER_SIZE + n * 2
                if (usb!!.send(buf, 0, body, now)) {
                    state = State.STREAMING
                }
                continue
            }
            val udp = s ?: continue
            var len = Protocol.HEADER_SIZE + n * 2
            if (ss != null) {
                if (ss !== txSession) { txSession = ss; txAuth = PacketAuth(ss.keys.phoneToPc) }
                len = txAuth!!.sign(buf, len)
            }
            pkt.setData(buf, 0, len)
            pkt.socketAddress = t
            try {
                udp.send(pkt); sent++
                targetAddress = t; state = State.STREAMING
            } catch (e: Exception) { // cable unplugged / tethering off: rebuild socket
                sendErrors++
                Log.w(TAG, "send: $e")
                udp.close(); sock = null
                if (auto) { target = null; session = null }
            }
        }
        platformNs.release()
        engine?.close()
    }

    internal fun applyPing(c: Protocol.PingControl) {
        val payload = c.sync
        if (payload != null) {
            peerSync = true
            wantDiag = payload.wantDiag
            wantPhoneKey = payload.wantPhoneKey
            if (pcStudio != payload.studio) Log.i(TAG, if (payload.studio) "PC Studio on: sending raw capture" else "PC Studio off")
            pcStudio = payload.studio
            podcastChain = !payload.chainOff
            fun take(field: SyncField, apply: () -> Unit) {
                val remote = payload.revs[field.ordinal]
                if (SettingsSync.shouldApply(sync[field], remote)) {
                    apply()
                    sync.applyRemote(field, remote)
                }
            }
            take(SyncField.NOISE) { noiseMode = c.noiseMode }
            if (c.extended) {
                take(SyncField.CLARITY) { voiceClarity = c.voiceClarity }
                take(SyncField.AGC) { agc = c.agc }
                take(SyncField.FRONT_FOCUS) { applyFrontFocus(c.frontFocus, fromUser = false) }
                take(SyncField.FRONT_FOCUS_AR) { applyFrontFocusAr(c.frontFocusAr, fromUser = false) }
            }
            take(SyncField.GAIN) { gainDb = c.gainDb }
            peerGainExt = c.hasGainExt
            ctrlSeq = c.changeSeq
            return
        }
        if (c.changeSeq != 0 && c.changeSeq != ctrlSeq) {
            ctrlSeq = c.changeSeq
            noiseMode = c.noiseMode
            if (c.extended) {
                voiceClarity = c.voiceClarity
                agc = c.agc
                applyFrontFocus(c.frontFocus, fromUser = false)
                applyFrontFocusAr(c.frontFocusAr, fromUser = false)
            }
            gainDb = c.gainDb
        }
        peerGainExt = c.hasGainExt
    }

    /**
     * Handles HELLO (discovery reply), PING (RTT and settings) and pairing from the PC. Protocol v2: only the PC on the
     * USB tether link (or the manual address) is heard, a HELLO never moves a running stream to another address, and
     * with a pairing code set every HELLO/PING must carry a valid session tag.
     */
    private fun controlLoop() {
        // PING -> PONG latency is part of the RTT the PC shows; at default priority this thread could wait
        // behind other apps while the phone is busy. Audio priority keeps the reply prompt (it only sleeps in receive()).
        Process.setThreadPriority(Process.THREAD_PRIORITY_AUDIO)
        // Derive the pairing key once, before the first challenge arrives (PBKDF2, a fraction of a second).
        if (secure) try { pairKey = Pairing.deriveKey(pairCode!!) } catch (e: Exception) { Log.w(TAG, "pairing key: $e") }
        val rb = ByteArray(512)
        val rp = DatagramPacket(rb, rb.size)
        val tb = ByteArray(Protocol.HEADER_SIZE + 128)
        val tbSigned = ByteArray(tb.size + PacketAuth.TAG_SIZE)
        while (running) {
            val s = sock
            if (s == null || s.isClosed) { SystemClock.sleep(100); continue }
            try {
                rp.setData(rb, 0, rb.size)
                s.receive(rp)
                var len = rp.length
                val from = rp.address
                val link = if (manualAddr == null) linkIface else null
                if (Protocol.isLegacy(rb, len)) {
                    if (ControlFilter.accept(rb[3], from, manualAddr, target?.address, link)) {
                        if (pcOutdatedAt == 0L || SystemClock.elapsedRealtime() - pcOutdatedAt > 10_000)
                            Log.i(TAG, "ignored protocol-1 packets from $from: update CordMic on the PC")
                        pcOutdatedAt = SystemClock.elapsedRealtime()
                    }
                    continue
                }
                val h = Protocol.parse(rb, len) ?: continue
                if (!ControlFilter.accept(h.type, from, manualAddr, target?.address, link)) continue
                if (h.type == Protocol.T_PAIR_CHALLENGE) { onPairChallenge(s, rb, len, rp.socketAddress); continue }
                if (h.type == Protocol.T_PAIR_CONFIRM) { if (secure) onPairConfirm(rb, len, from); continue }
                var auth: PacketAuth? = null
                if (secure) {
                    val ss = session
                    if (ss != null && ss !== ctlSession) {
                        ctlSession = ss; ctlRx = PacketAuth(ss.keys.pcToPhone); ctlTx = PacketAuth(ss.keys.phoneToPc); lastPingSeq = null
                    }
                    if (ss == null || from != ss.pc || !ctlRx!!.verify(rb, len)) {
                        if (h.type == Protocol.T_HELLO && ss == null) onUnauthenticatedHello(s, from)
                        continue
                    }
                    len -= PacketAuth.TAG_SIZE
                    auth = ctlTx
                }
                when (h.type) {
                    Protocol.T_HELLO -> {
                        lastHeard = SystemClock.elapsedRealtime()
                        challengesSinceHello = 0; pairingStuck = false
                        if (cfg.manualHost.isNullOrBlank()) {
                            val pc = InetSocketAddress(from, cfg.port)
                            if (target != pc) Log.i(TAG, "PC found at $pc")
                            target = pc
                        }
                    }
                    Protocol.T_PING -> {
                        if (auth != null) {
                            // Inside a session a PING must be newer than the last one (a replay cannot reapply settings).
                            val last = lastPingSeq
                            if (last != null && h.seq - last <= 0) continue
                            lastPingSeq = h.seq
                        }
                        lastHeard = SystemClock.elapsedRealtime()
                        Protocol.readPingControl(rb, len)?.let { c ->
                            applyPing(c)
                        }
                        val st = engineStats
                        val n = Protocol.writePongStatus(
                            tb, Protocol.HEADER_SIZE,
                            noiseCancellation, agc = agc,
                            aaudio = engineName == "AAudio",
                            exclusive = st?.exclusive == true,
                            lowLatency = st?.lowLatency == true,
                            gainDb, Build.MODEL, noiseMode,
                            frontFocus = frontFocus,
                            dirCode = dirCode,
                            micCount = DeviceProbe.profile.micCount,
                            frontFocusAr = frontFocusAr,
                            speechLow = speechLow,
                            sync = if (peerSync) sync else null,
                            voiceClarity = voiceClarity,
                            diag = if (peerSync && wantDiag) voice.diagnostics.copy(
                                silenced = micSilenced, studioBypass = pcStudio, nsSuspected = nsSuspected) else null,
                            installId = if (peerSync && wantPhoneKey) InstallId.get(ctx) else null,
                            writeGainExt = peerGainExt,
                        )
                        Protocol.writeHeader(tb, Protocol.T_PONG, h.seq, h.tsUs, 0, 0)
                        val plain = Protocol.HEADER_SIZE + n
                        if (auth != null) {
                            System.arraycopy(tb, 0, tbSigned, 0, plain)
                            s.send(DatagramPacket(tbSigned, auth.sign(tbSigned, plain), rp.socketAddress))
                        } else s.send(DatagramPacket(tb, plain, rp.socketAddress))
                    }
                }
            } catch (_: SocketTimeoutException) {
            } catch (e: Exception) {
                if (running) SystemClock.sleep(50)
            }
        }
    }

    /**
     * With a code set, an unauthenticated HELLO only means "a PC is there": ask it for a challenge with a unicast
     * DISCOVER. A PC that keeps answering HELLO instead does not have pairing on; the UI says so.
     */
    private fun onUnauthenticatedHello(s: DatagramSocket, from: InetAddress) {
        val now = SystemClock.elapsedRealtime()
        if (++hellosWithoutChallenge >= 4) {
            if (pcNoPairingAt == 0L || now - pcNoPairingAt > 10_000) Log.i(TAG, "PC at $from does not ask for a pairing code; not streaming")
            pcNoPairingAt = now
        }
        if (now - lastUnicastDiscover < 500) return
        lastUnicastDiscover = now
        val b = ByteArray(Protocol.HEADER_SIZE)
        Protocol.writeHeader(b, Protocol.T_DISCOVER, 0, nowUs(), 0, 0)
        try { s.send(DatagramPacket(b, b.size, from, cfg.port)) } catch (_: Exception) {}
    }

    /** Answers a PC pairing challenge with the configured code; flags the UI when no code is set or it is refused. */
    private fun onPairChallenge(s: DatagramSocket, rb: ByteArray, len: Int, from: java.net.SocketAddress) {
        if (len < Protocol.HEADER_SIZE + Pairing.NONCE_SIZE) return
        pairingAskedAt = SystemClock.elapsedRealtime()
        challengesSinceHello++
        hellosWithoutChallenge = 0; pcNoPairingAt = 0L
        val key = pairKey
        if (!secure || key == null) {
            if (!pairingStuck) Log.i(TAG, "PC asks for a pairing code; none is set")
            pairingStuck = true
            return
        }
        val addr = (from as? InetSocketAddress)?.address ?: return
        val nc = rb.copyOfRange(Protocol.HEADER_SIZE, Protocol.HEADER_SIZE + Pairing.NONCE_SIZE)
        val np = ByteArray(Pairing.NONCE_SIZE).also { java.security.SecureRandom().nextBytes(it) }
        pendingNc = nc; pendingNp = np; pendingFrom = addr
        val proof = Pairing.proof(key, nc, np)
        val out = ByteArray(Protocol.HEADER_SIZE + proof.size)
        Protocol.writeHeader(out, Protocol.T_PAIR_PROOF, 0, nowUs(), 0, 0)
        proof.copyInto(out, Protocol.HEADER_SIZE)
        s.send(DatagramPacket(out, out.size, from))
        // The PC answers a correct proof with PAIR_CONFIRM; more challenges mean the code is wrong.
        if (challengesSinceHello >= 3 && !pairingStuck) { pairingStuck = true; Log.i(TAG, "pairing code not accepted by the PC") }
    }

    /** The PC proves it knows the code; only then does the phone stream to it (protocol v2). */
    private fun onPairConfirm(rb: ByteArray, len: Int, from: InetAddress) {
        val key = pairKey ?: return
        val nc = pendingNc ?: return
        val np = pendingNp ?: return
        if (from != pendingFrom) return
        if (!Pairing.verifyConfirm(key, nc, np, rb, Protocol.HEADER_SIZE, len - Protocol.HEADER_SIZE)) {
            Log.w(TAG, "PAIR_CONFIRM from $from did not prove the pairing code; ignored")
            return
        }
        pendingNc = null; pendingNp = null; pendingFrom = null
        session = PcSession(from, Pairing.sessionKeys(key, nc, np))
        lastHeard = SystemClock.elapsedRealtime()
        challengesSinceHello = 0; pairingStuck = false; hellosWithoutChallenge = 0; pcNoPairingAt = 0L
        target = InetSocketAddress(manualAddr ?: from, cfg.port)
        Log.i(TAG, "paired with the PC at $from")
    }

    private fun nowUs() = SystemClock.elapsedRealtimeNanos() / 1000

    companion object {
        const val TAG = "CordMic"
        /** One capture at a time across sessions: a new session waits until an old capture thread has let go. */
        private val captureLock = Semaphore(1)
    }
}

/**
 * Which control packets the phone accepts, by source address (0.6.1 audit L12; protocol v2 audit follow-up). Packet
 * authentication (pairing code) is checked separately. With a manual PC address only that address is accepted. In auto
 * mode only a host on the USB tethering subnet is heard, never the phone's own tether address (another app on the
 * phone) and never a host on Wi-Fi; and once the phone streams to a PC, only that PC: a HELLO from anyone else no longer
 * moves the stream. A new PC is accepted after the current one has been silent for 3 s.
 */
object ControlFilter {
    fun accept(type: Byte, from: InetAddress?, manualHost: InetAddress?, target: InetAddress?, link: TetherNet.Iface?): Boolean = when {
        from == null -> false
        manualHost != null -> from == manualHost
        link == null || !link.contains(from) || from == link.local -> false
        target != null -> from == target
        else -> true
    }
}
