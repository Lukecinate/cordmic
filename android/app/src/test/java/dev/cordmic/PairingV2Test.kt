package dev.cordmic

import dev.cordmic.usb.AccessoryGate
import java.io.File
import java.net.InetAddress
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Protocol v2 / audit follow-up on the phone side: pairing v2, packet tags, the control filter and the accessory gate. */
class PairingV2Test {
    private fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
    private fun unhex(s: String) = ByteArray(s.length / 2) { s.substring(2 * it, 2 * it + 2).toInt(16).toByte() }
    private fun ip(s: String) = InetAddress.getByName(s)
    private val nc = ByteArray(16) { it.toByte() }
    private val np = ByteArray(16) { (16 + it).toByte() }

    // Same vectors as windows-app/tests/CordMic.Tests/Fixes061Tests.cs (computed independently with Python).
    @Test fun pairingMatchesPcVectors() {
        val key = Pairing.deriveKey("K7Q2M9XPRT")
        assertEquals("f8701eac03b1c670bd4c033b4ca57834f3c5f14f60765d7163aac129ffd4f12e", hex(key))
        val proof = Pairing.proof(key, nc, np)
        assertEquals(Pairing.PROOF_SIZE, proof.size)
        assertArrayEquals(nc, proof.copyOf(16))
        assertArrayEquals(np, proof.copyOfRange(16, 32))
        assertEquals("01135e5a5c54370157360afb51fd48bd", hex(proof.copyOfRange(32, 48)))
        assertTrue(Pairing.verifyProof(key, nc, proof))
        assertFalse(Pairing.verifyProof(Pairing.deriveKey("K7Q2M9XPRV"), nc, proof))
        val confirm = Pairing.confirm(key, nc, np)
        assertEquals("26814d70094f086b33e9ad3cfdd41c4a", hex(confirm.copyOfRange(16, 32)))
        assertTrue(Pairing.verifyConfirm(key, nc, np, confirm))
        val forged = confirm.clone().also { it[31] = (it[31].toInt() xor 1).toByte() }
        assertFalse(Pairing.verifyConfirm(key, nc, np, forged))
        assertFalse(Pairing.verifyConfirm(Pairing.deriveKey("0000000000"), nc, np, confirm))
        val keys = Pairing.sessionKeys(key, nc, np)
        assertEquals("5155f6050001a259838044abf782adae7b33384c2b9df39e16afff5480192d82", hex(keys.phoneToPc))
        assertEquals("ff0b04294d75f9588e0846742f1f972f7d648effae9cf7bd7aedd435c54c814f", hex(keys.pcToPhone))
    }

    @Test fun packetTagMatchesPcAndRejectsTampering() {
        val keys = Pairing.sessionKeys(Pairing.deriveKey("K7Q2M9XPRT"), nc, np)
        val pkt = unhex("554d02010700000015cd5b0700000000040000000102030405060708")
        val buf = pkt.copyOf(pkt.size + PacketAuth.TAG_SIZE)
        val n = PacketAuth(keys.phoneToPc).sign(buf, pkt.size)
        assertEquals(pkt.size + 16, n)
        assertEquals("812ae05353b660947ea71dcf83175b8a", hex(buf.copyOfRange(pkt.size, n)))
        assertTrue(PacketAuth(keys.phoneToPc).verify(buf, n))
        assertFalse(PacketAuth(keys.pcToPhone).verify(buf, n)) // other direction: no reflection
        buf[5] = (buf[5].toInt() xor 1).toByte()
        assertFalse(PacketAuth(keys.phoneToPc).verify(buf, n))
    }

    @Test fun codeFormatAndNormalization() {
        assertEquals("K7Q2M9XPRT", Pairing.normalize(" k7q2m-9xprt "))
        assertEquals("01ABCDEFGH", Pairing.normalize("OIabc defgh"))
        assertEquals("K7Q2M-9XPRT", Pairing.format("K7Q2M9XPRT"))
        assertNull(Pairing.normalize("123456"))          // 1.1.1 codes no longer work
        assertNull(Pairing.normalize("K7Q2M9XPRU"))      // U is not in the alphabet
        assertNull(Pairing.normalize("K7Q2M9XPRTX"))
        assertNull(Pairing.normalize(""))
        assertNull(Pairing.normalize(null))
    }

    @Test fun protocolVersionAndTypesMatchPc() {
        assertEquals(2.toByte(), Protocol.VERSION)
        assertEquals(7.toByte(), Protocol.T_PAIR_CHALLENGE)
        assertEquals(8.toByte(), Protocol.T_PAIR_PROOF)
        assertEquals(9.toByte(), Protocol.T_PAIR_CONFIRM)
        val b = ByteArray(Protocol.HEADER_SIZE)
        Protocol.writeHeader(b, Protocol.T_HELLO, 1, 2, 0, 0)
        assertTrue(Protocol.parse(b, b.size) != null)
        b[2] = 1
        assertNull(Protocol.parse(b, b.size))
        assertTrue(Protocol.isLegacy(b, b.size))
    }

    private val link = TetherNet.Iface("rndis0", ip("192.168.42.129"), ip("192.168.42.255"), 24)

    @Test fun manualModeAcceptsOnlyTheConfiguredPc() {
        val pc = ip("192.168.1.10")
        for (t in listOf(Protocol.T_HELLO, Protocol.T_PING, Protocol.T_PAIR_CHALLENGE)) {
            assertTrue(ControlFilter.accept(t, pc, pc, pc, null))
            assertFalse(ControlFilter.accept(t, ip("192.168.1.99"), pc, pc, null))
        }
        assertFalse(ControlFilter.accept(Protocol.T_PING, null, pc, pc, null))
    }

    // Confirmed finding: a HELLO from another address moved the live stream. Now it cannot, while a PC is connected.
    @Test fun helloCannotRedirectAStreamingPhone() {
        val pc = ip("192.168.42.10")
        val other = ip("192.168.42.7")
        assertFalse(ControlFilter.accept(Protocol.T_HELLO, other, null, pc, link))
        assertTrue(ControlFilter.accept(Protocol.T_HELLO, pc, null, pc, link))
        assertFalse(ControlFilter.accept(Protocol.T_PING, other, null, pc, link))
        assertFalse(ControlFilter.accept(Protocol.T_PAIR_CHALLENGE, other, null, pc, link))
        assertTrue(ControlFilter.accept(Protocol.T_HELLO, other, null, null, link)) // first PC on the link, before streaming
    }

    // Needs-validation item: Wi-Fi hosts and other apps on the phone cannot announce themselves as the PC.
    @Test fun onlyTheTetherLinkCanAnnounceAPc() {
        assertFalse(ControlFilter.accept(Protocol.T_HELLO, ip("192.168.1.50"), null, null, link))   // Wi-Fi LAN host
        assertFalse(ControlFilter.accept(Protocol.T_HELLO, ip("192.168.42.129"), null, null, link)) // the phone itself
        assertFalse(ControlFilter.accept(Protocol.T_HELLO, ip("127.0.0.1"), null, null, link))
        assertFalse(ControlFilter.accept(Protocol.T_HELLO, ip("192.168.42.10"), null, null, null))  // no tether link known
        assertTrue(ControlFilter.accept(Protocol.T_HELLO, ip("192.168.42.10"), null, null, link))
        assertTrue(TetherNet.sameSubnet(ip("10.0.0.1"), ip("10.0.0.200"), 24))
        assertFalse(TetherNet.sameSubnet(ip("10.0.0.1"), ip("10.0.1.1"), 24))
    }

    // Needs-validation item: the exported AccessoryActivity starts the microphone only for a real attached accessory.
    @Test fun accessoryGateNeedsTheSystemIntentAnAttachedAccessoryAndPermission() {
        val action = "android.hardware.usb.action.USB_ACCESSORY_ATTACHED"
        assertTrue(AccessoryGate.isTrusted(action, "CordMic", "CordMic Mic", attached = true, hasPermission = true))
        assertFalse(AccessoryGate.isTrusted(null, "CordMic", "CordMic Mic", attached = true, hasPermission = true))
        assertFalse(AccessoryGate.isTrusted(action, "CordMic", "CordMic Mic", attached = false, hasPermission = true))
        assertFalse(AccessoryGate.isTrusted(action, "CordMic", "CordMic Mic", attached = true, hasPermission = false))
        assertFalse(AccessoryGate.isTrusted(action, "Evil", "CordMic Mic", attached = true, hasPermission = true))
    }

    // Needs-validation item: the update-status receiver is not exported on Android 10–12 either.
    @Test fun updateStatusReceiverIsNotExportedOnAnyVersion() {
        val src = File("src/main/java/dev/cordmic/UpdateInstaller.kt").readText()
        assertTrue(src.contains("ContextCompat.registerReceiver(ctx, r, filter, ContextCompat.RECEIVER_NOT_EXPORTED)"))
        assertFalse(src.contains("else ctx.registerReceiver(r, filter)"))
        assertTrue(src.contains("isSystemInstallerIntent(context, confirm)"))
    }

    @Test fun phoneSocketDoesNotShareItsPort() {
        val src = File("src/main/java/dev/cordmic/Streamer.kt").readText()
        assertTrue(src.contains("reuseAddress = false"))
        assertFalse(src.contains("reuseAddress = true"))
    }
}
