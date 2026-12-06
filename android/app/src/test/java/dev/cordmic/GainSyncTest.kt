package dev.cordmic

import android.app.Application
import android.content.Context
import android.os.Looper
import android.view.KeyEvent
import android.view.MotionEvent
import androidx.test.core.app.ApplicationProvider
import java.time.Duration
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

/**
 * Regression tests (found in 1.1.1 and 1.1.2) for the mic-gain sync between the phone and the PC: the revision rules (including the
 * simultaneous-edit tie), the wire format in both directions against the same golden bytes the Windows tests pin
 * (windows-app/tests/CordMic.Tests/GainSyncTests.cs), the live [Streamer] reacting to PINGs, and the gain control
 * following the PC while it keeps focus.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class GainSyncTest {
    private val ctx: Context get() = ApplicationProvider.getApplicationContext<Application>()

    @After fun clear() { MicService.current = null }

    private fun hex(s: String) = s.trim().split(Regex("\\s+")).map { it.toInt(16).toByte() }.toByteArray()
    private fun hexOf(b: ByteArray, off: Int = 0, len: Int = b.size - off) =
        (off until off + len).joinToString(" ") { "%02X".format(b[it].toInt() and 0xFF) }

    // ---- revision rules ----------------------------------------------------------------------------------

    @Test fun simultaneousEdit_pcWinsOnBothSides() {
        val pc = FieldRev(4, SyncOrigin.PC)
        val phone = FieldRev(4, SyncOrigin.PHONE)
        assertFalse(SettingsSync.shouldApply(pc, phone))   // the PC keeps its value
        assertTrue(SettingsSync.shouldApply(phone, pc))    // the phone takes the PC's value
        assertFalse(SettingsSync.shouldApply(pc, pc))      // echo
        assertFalse(SettingsSync.shouldApply(phone, phone))
        assertFalse(SettingsSync.shouldApply(phone, FieldRev(0, SyncOrigin.PC)))
        assertFalse(SettingsSync.shouldApply(FieldRev(5, SyncOrigin.PHONE), FieldRev(4, SyncOrigin.PC)))
    }

    @Test fun gainFollowRule_focusNeverHoldsAControl() {
        assertTrue(GainFollow.mayFollowHost(dragging = false, nowMs = 10_000, lastUserEditMs = null))
        assertFalse(GainFollow.mayFollowHost(dragging = true, nowMs = 10_000, lastUserEditMs = null))
        assertFalse(GainFollow.mayFollowHost(false, 10_000, 9_000))
        assertFalse(GainFollow.mayFollowHost(false, 10_000, 10_000 - GainFollow.HOLD_AFTER_EDIT_MS + 1))
        assertTrue(GainFollow.mayFollowHost(false, 10_000, 10_000 - GainFollow.HOLD_AFTER_EDIT_MS))
        assertTrue(GainFollow.mayFollowHost(false, 60_000, 9_000))
        assertFalse(GainFollow.mayFollowHost(true, 60_000, 9_000))
    }

    // ---- wire format (golden bytes shared with the Windows tests) -----------------------------------------

    private val goldenPingPayload = "C5 6F 00 03 C6 01 5C 00 01 01 01 05 01 01 C9 01 B5 FF"
    private val goldenPongStatus = "C5 67 00 29 50 69 78 65 6C 00 C6 01 0C 08 01 01 01 06 01 01 C9 01 B5 FF"

    private fun pingPacket(payload: ByteArray): ByteArray {
        val b = ByteArray(Protocol.HEADER_SIZE + payload.size)
        Protocol.writeHeader(b, Protocol.T_PING, 1, 0L, 0, 0)
        payload.copyInto(b, Protocol.HEADER_SIZE)
        return b
    }

    private fun ping(gainDb: Double, seq: Int, origin: SyncOrigin = SyncOrigin.PC, otherSeq: Int = 1, flags2: Int = 0x5C): Protocol.PingControl {
        val p = ByteArray(Protocol.LINK_SIZE + SettingsSync.SIZE + GainExt.SIZE)
        p[0] = Protocol.LINK_MAGIC; p[1] = 0x6F; p[2] = VoiceChain.legacyGainByte(gainDb).toByte(); p[3] = 3
        val revs = Array(SettingsSync.FIELD_COUNT) { FieldRev(otherSeq, SyncOrigin.PC) }
        revs[SyncField.GAIN.ordinal] = FieldRev(seq, origin)
        SettingsSync.write(p, Protocol.LINK_SIZE, flags2, revs)
        GainExt.write(p, Protocol.LINK_SIZE + SettingsSync.SIZE, gainDb)
        val pkt = pingPacket(p)
        return Protocol.readPingControl(pkt, pkt.size)!!
    }

    @Test fun goldenPing_decodesToSignedGainAndPcRevision() {
        val pkt = pingPacket(hex(goldenPingPayload))
        val c = Protocol.readPingControl(pkt, pkt.size)!!
        assertEquals(-7.5, c.gainDb, 1e-9)
        assertTrue(c.hasGainExt)
        assertEquals(3, c.changeSeq)
        assertEquals(FieldRev(5, SyncOrigin.PC), c.sync!!.revs[SyncField.GAIN.ordinal])
        assertEquals(FieldRev(1, SyncOrigin.PC), c.sync!!.revs[SyncField.NOISE.ordinal])
        assertEquals(0, goldenPingBytes()[2].toInt()) // the legacy byte never wraps a negative gain
    }

    private fun goldenPingBytes() = hex(goldenPingPayload)

    @Test fun pongWriter_producesTheGoldenBytes() {
        val clock = SyncClock()
        for (f in SyncField.values()) clock.applyRemote(f, FieldRev(1, SyncOrigin.PC))
        clock.applyRemote(SyncField.GAIN, FieldRev(6, SyncOrigin.PHONE))
        val buf = ByteArray(Protocol.HEADER_SIZE + 128)
        val n = Protocol.writePongStatus(buf, 0, noiseCancellation = true, agc = true, aaudio = true, exclusive = false,
            lowLatency = false, gainDb = -7.5, deviceName = "Pixel", noiseMode = NoiseMode.LIGHT, frontFocus = true,
            dirCode = 2, micCount = 2, frontFocusAr = false, speechLow = false, sync = clock, voiceClarity = true,
            writeGainExt = true)
        assertEquals(goldenPongStatus, hexOf(buf, 0, n))
    }

    @Test fun everyGainRoundTripsThroughPingAndPongBlocks() {
        val b = ByteArray(GainExt.SIZE)
        for (tenth in -240..240) {
            val db = tenth / 10.0
            GainExt.write(b, 0, db)
            assertEquals(db, GainExt.tryRead(b, 0)!!, 1e-9)
            assertEquals(db, ping(db, 2).gainDb, 1e-9)
        }
    }

    @Test fun gainFromTheNetworkIsValidatedAndClamped() {
        fun ext(lo: Int, hi: Int) = byteArrayOf(GainExt.MAGIC, GainExt.VERSION, lo.toByte(), hi.toByte())
        assertNull(GainExt.tryRead(ext(0xF1, 0x00), 0))   // +24.1
        assertNull(GainExt.tryRead(ext(0x0F, 0xFF), 0))   // -24.1
        assertNull(GainExt.tryRead(ext(0xFF, 0x7F), 0))   // 3276.7
        assertNull(GainExt.tryRead(ext(0x00, 0x80), 0))   // -3276.8
        assertNull(GainExt.tryRead(byteArrayOf(GainExt.MAGIC, 2, 0, 0), 0))
        assertNull(GainExt.tryRead(byteArrayOf(0, GainExt.VERSION, 0, 0), 0))
        assertNull(GainExt.tryRead(byteArrayOf(GainExt.MAGIC, GainExt.VERSION, 0), 0))
        assertEquals(24.0, GainExt.tryRead(ext(0xF0, 0x00), 0)!!, 0.0)
        assertEquals(-24.0, GainExt.tryRead(ext(0x10, 0xFF), 0)!!, 0.0)
        // a PING whose gain block is invalid falls back to the legacy byte, always inside 0..24
        val bad = pingPacket(hex(goldenPingPayload)).also { it[it.size - 2] = 0x7F; it[it.size - 1] = 0x7F }
        val c = Protocol.readPingControl(bad, bad.size)!!
        assertFalse(c.hasGainExt)
        assertTrue(c.gainDb in 0.0..24.0)
        for (v in 0..255) {
            val legacy = ByteArray(Protocol.HEADER_SIZE + Protocol.LINK_SIZE)
            legacy[Protocol.HEADER_SIZE] = Protocol.LINK_MAGIC; legacy[Protocol.HEADER_SIZE + 2] = v.toByte()
            assertTrue(Protocol.readPingControl(legacy, legacy.size)!!.gainDb in 0.0..24.0)
        }
    }

    // ---- the live session ----------------------------------------------------------------------------------

    @Test fun pcEditReachesThePhone_includingNegativeGain() {
        val s = Streamer(ctx, Streamer.Config(manualHost = null, gainDb = 6.0))
        s.applyPing(ping(-7.5, seq = 5))
        assertEquals(-7.5, s.gainDb, 1e-9)
        assertEquals(FieldRev(5, SyncOrigin.PC), s.sync[SyncField.GAIN])
        assertTrue(s.peerGainExt)
        s.applyPing(ping(11.0, seq = 6))
        assertEquals(11.0, s.gainDb, 1e-9)
    }

    @Test fun phoneEditReachesThePc_andTheEchoOfThePcDoesNotComeBack() {
        val s = Streamer(ctx, Streamer.Config(manualHost = null))
        s.applyPing(ping(2.0, seq = 3))                      // connected, the PC is at revision 3
        s.applyGain(-4.2)                                    // the user moves the phone's control
        assertEquals(-4.2, s.gainDb, 1e-9)
        assertEquals(FieldRev(4, SyncOrigin.PHONE), s.sync[SyncField.GAIN])
        s.applyPing(ping(2.0, seq = 3))                      // a PING still on the way, from before the edit
        assertEquals(-4.2, s.gainDb, 1e-9)
        s.applyPing(ping(-4.2, seq = 4, origin = SyncOrigin.PHONE)) // the PC repeats what it learned: an echo
        assertEquals(-4.2, s.gainDb, 1e-9)
        assertEquals(FieldRev(4, SyncOrigin.PHONE), s.sync[SyncField.GAIN]) // revision did not move: no ping-pong
        s.applyPing(ping(5.5, seq = 5))                      // a later PC edit wins
        assertEquals(5.5, s.gainDb, 1e-9)
    }

    @Test fun phoneEditBeforeTheFirstPing_isResolvedInFavourOfThePc() {
        val s = Streamer(ctx, Streamer.Config(manualHost = null, gainDb = 0.0))
        s.applyGain(9.0)                                     // revision 1 from the phone, before any PING
        assertEquals(FieldRev(1, SyncOrigin.PHONE), s.sync[SyncField.GAIN])
        s.applyPing(ping(0.0, seq = 1))                      // the PC seed is revision 1 as well
        assertEquals(0.0, s.gainDb, 1e-9)
        assertEquals(FieldRev(1, SyncOrigin.PC), s.sync[SyncField.GAIN])
    }

    @Test fun reconnectWithAFreshSession_takesThePcValue_andARestartedPcDoesNotUndoThePhone() {
        val fresh = Streamer(ctx, Streamer.Config(manualHost = null, gainDb = 8.0))
        fresh.applyPing(ping(-2.0, seq = 7))
        assertEquals(-2.0, fresh.gainDb, 1e-9)
        // phone at revision 9 from its own edit; the PC restarted and seeds revision 1: the phone value stays
        fresh.applyPing(ping(0.0, seq = 8))
        fresh.applyGain(3.0)                                 // revision 9, phone
        fresh.applyPing(ping(0.0, seq = 1))
        assertEquals(3.0, fresh.gainDb, 1e-9)
    }

    @Test fun remoteGainIsClampedAndEchoSafeAtTheEnds() {
        val s = Streamer(ctx, Streamer.Config(manualHost = null))
        s.applyPing(ping(24.0, seq = 2)); assertEquals(24.0, s.gainDb, 0.0)
        s.applyPing(ping(-24.0, seq = 3)); assertEquals(-24.0, s.gainDb, 0.0)
        s.applyGain(99.0); assertEquals(24.0, s.gainDb, 0.0)
        s.applyGain(-99.0); assertEquals(-24.0, s.gainDb, 0.0)
    }

    // ---- the gain control and the activity -------------------------------------------------------------

    @Test fun control_followsThePcWhileFocused_butNotWhileDraggedOrJustEdited() {
        val v = GainControlView(ctx)
        v.layout(0, 0, 800, 150)
        assertTrue(v.mayFollowHost(nowMs = 1_000))
        v.requestFocus()
        assertTrue("focus must not hold the control", v.mayFollowHost(nowMs = 1_000))
        v.setValueFromHost(6.0)
        assertEquals(6.0, v.value, 1e-9)

        val before = android.os.SystemClock.elapsedRealtime()
        var seen: Double? = null
        v.onGainChanged = { seen = it }
        assertTrue(v.onKeyDown(KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_DPAD_RIGHT)))
        assertEquals(6.5, seen!!, 1e-9)
        assertFalse(v.mayFollowHost(before + 500))
        assertTrue(v.mayFollowHost(before + GainFollow.HOLD_AFTER_EDIT_MS + 1_000))
        v.setValueFromHost(-3.0)
        assertEquals(-3.0, v.value, 1e-9)
        assertEquals("a host update must not look like a user edit", 6.5, seen!!, 1e-9)

        val t = 100_000L // far from the double-tap window of the first touch
        v.dispatchTouchEvent(MotionEvent.obtain(t, t, MotionEvent.ACTION_DOWN, 300f, 75f, 0))
        assertFalse("dragging holds the control", v.mayFollowHost(Long.MAX_VALUE / 2))
        v.dispatchTouchEvent(MotionEvent.obtain(t, t + 10, MotionEvent.ACTION_UP, 300f, 75f, 0))
        assertTrue(v.mayFollowHost(Long.MAX_VALUE / 2))
    }

    @Test fun activity_showsThePcGain_evenAfterTheUserTouchedTheControl() {
        val streamer = Streamer(ctx, Streamer.Config(manualHost = null))
        MicService.current = streamer
        val ctl = Robolectric.buildActivity(MainActivity::class.java).setup()
        val gain = ctl.get().findViewById<GainControlView>(R.id.gainControl)
        assertNotNull(gain)
        gain.requestFocus()
        val looper = shadowOf(Looper.getMainLooper())

        streamer.applyPing(ping(6.0, seq = 2))
        looper.idleFor(Duration.ofMillis(400))
        assertEquals("PC change while the control has focus", 6.0, gain.value, 1e-9)

        // the user nudges the control, then the PC changes it again: held for a moment, then followed
        gain.onKeyDown(KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_DPAD_RIGHT))
        assertEquals(6.5, gain.value, 1e-9)
        assertEquals("the edit reached the session", 6.5, streamer.gainDb, 1e-9)
        streamer.applyPing(ping(-3.0, seq = 20))
        looper.idleFor(Duration.ofMillis(300))
        assertEquals("held right after the user's own edit", 6.5, gain.value, 1e-9)
        looper.idleFor(Duration.ofMillis(GainFollow.HOLD_AFTER_EDIT_MS + 300))
        assertEquals("followed after the hold", -3.0, gain.value, 1e-9)

        // the value the phone shows is also what the next Start will use
        val saved = ctl.get().getPreferences(Context.MODE_PRIVATE).getFloat("gain", 99f)
        assertEquals(-3.0f, saved, 1e-6f)
        ctl.pause().stop().destroy()
    }
}
