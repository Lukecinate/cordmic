package dev.cordmic

import java.security.MessageDigest
import javax.crypto.Mac
import javax.crypto.SecretKeyFactory
import javax.crypto.spec.PBEKeySpec
import javax.crypto.spec.SecretKeySpec

/**
 * Optional pairing code, protocol version 2 (same derivation as the PC, windows-app/src/CordMic.Core/Pairing.cs).
 * The code is 10 Crockford Base32 characters (50 bits), shown on the PC as ABCDE-FGHJK.
 *   K       = PBKDF2-HMAC-SHA256(code, "CordMic-pair-v2", 200000 iterations, 32 bytes)
 *   PC → phone  T_PAIR_CHALLENGE : Nc (16 bytes)
 *   phone → PC  T_PAIR_PROOF     : Nc ‖ Np ‖ HMAC(K, "CordMic-v2 phone proof" ‖ Nc ‖ Np)[0..16)
 *   PC → phone  T_PAIR_CONFIRM   : Np ‖ HMAC(K, "CordMic-v2 pc confirm" ‖ Nc ‖ Np)[0..16)
 * After the confirm both sides use one key per direction (see [sessionKeys]) to tag every packet ([PacketAuth]).
 * The phone sends audio only after the PC has proven it knows the code.
 *
 * A PAKE would also remove offline guessing from a recorded exchange, but needs elliptic-curve group operations the
 * Android SDK does not expose at minSdk 29; the 50-bit code and 200,000 iterations make an exhaustive offline search
 * take centuries on current GPUs. See docs/SECURITY.md.
 */
object Pairing {
    const val CODE_LENGTH = 10
    const val NONCE_SIZE = 16
    const val MAC_SIZE = 16
    const val PROOF_SIZE = 2 * NONCE_SIZE + MAC_SIZE
    const val CONFIRM_SIZE = NONCE_SIZE + MAC_SIZE
    const val KEY_SIZE = 32
    const val ITERATIONS = 200_000
    const val ALPHABET = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"
    private val SALT = "CordMic-pair-v2".toByteArray(Charsets.US_ASCII)
    private val PROOF_LABEL = "CordMic-v2 phone proof".toByteArray(Charsets.US_ASCII)
    private val CONFIRM_LABEL = "CordMic-v2 pc confirm".toByteArray(Charsets.US_ASCII)
    private val P2C_LABEL = "CordMic-v2 key phone->pc".toByteArray(Charsets.US_ASCII)
    private val C2P_LABEL = "CordMic-v2 key pc->phone".toByteArray(Charsets.US_ASCII)

    class SessionKeys(val phoneToPc: ByteArray, val pcToPhone: ByteArray)

    fun isValidCode(code: String?): Boolean = code != null && code.length == CODE_LENGTH && code.all { it in ALPHABET }

    /** Accepts any case, spaces and dashes, and O/I/L for 0/1/1; returns the canonical 10-character code or null. */
    fun normalize(input: String?): String? {
        if (input == null) return null
        val sb = StringBuilder(CODE_LENGTH)
        for (raw in input) {
            if (raw.isWhitespace() || raw == '-') continue
            val c = when (val u = raw.uppercaseChar()) { 'O' -> '0'; 'I', 'L' -> '1'; else -> u }
            if (c !in ALPHABET || sb.length == CODE_LENGTH) return null
            sb.append(c)
        }
        return sb.toString().takeIf { isValidCode(it) }
    }

    fun format(code: String): String = if (isValidCode(code)) code.substring(0, 5) + "-" + code.substring(5) else code

    fun deriveKey(code: String): ByteArray {
        require(isValidCode(code)) { "pairing code must be 10 Base32 characters" }
        val spec = PBEKeySpec(code.toCharArray(), SALT, ITERATIONS, KEY_SIZE * 8)
        return try {
            SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(spec).encoded
        } finally { spec.clearPassword() }
    }

    private fun hmac(key: ByteArray, label: ByteArray, nc: ByteArray, np: ByteArray): ByteArray {
        require(nc.size == NONCE_SIZE && np.size == NONCE_SIZE) { "bad nonce" }
        val mac = Mac.getInstance("HmacSHA256").apply { init(SecretKeySpec(key, "HmacSHA256")) }
        mac.update(label); mac.update(nc)
        return mac.doFinal(np)
    }

    /** Phone side: Nc ‖ Np ‖ MAC. */
    fun proof(key: ByteArray, nc: ByteArray, np: ByteArray): ByteArray =
        nc + np + hmac(key, PROOF_LABEL, nc, np).copyOf(MAC_SIZE)

    /** PC side (tests keep both implementations equal). */
    fun confirm(key: ByteArray, nc: ByteArray, np: ByteArray): ByteArray =
        np + hmac(key, CONFIRM_LABEL, nc, np).copyOf(MAC_SIZE)

    /** Phone side: constant-time check of a PAIR_CONFIRM payload for the handshake (Nc, Np). */
    fun verifyConfirm(key: ByteArray, nc: ByteArray, np: ByteArray, payload: ByteArray, off: Int = 0, len: Int = payload.size - off): Boolean {
        if (len < CONFIRM_SIZE || nc.size != NONCE_SIZE || np.size != NONCE_SIZE) return false
        val got = payload.copyOfRange(off, off + CONFIRM_SIZE)
        return MessageDigest.isEqual(got, confirm(key, nc, np))
    }

    /** PC-side proof check, used by tests. */
    fun verifyProof(key: ByteArray, nc: ByteArray, proof: ByteArray): Boolean {
        if (proof.size < PROOF_SIZE) return false
        val np = proof.copyOfRange(NONCE_SIZE, 2 * NONCE_SIZE)
        return MessageDigest.isEqual(proof.copyOf(PROOF_SIZE), proof(key, nc, np))
    }

    fun sessionKeys(key: ByteArray, nc: ByteArray, np: ByteArray): SessionKeys =
        SessionKeys(hmac(key, P2C_LABEL, nc, np), hmac(key, C2P_LABEL, nc, np))
}

/**
 * Per-packet tag inside a paired session: the first 16 bytes of HMAC-SHA256(direction key, datagram), appended to the
 * datagram (header and payload covered). One instance per thread: [Mac] is not thread-safe. Signing and verifying reuse
 * one Mac and one scratch buffer, so the audio path allocates nothing per packet; the cost is one HMAC over ~500 bytes
 * every 5 ms (a few microseconds on any phone CPU) and 16 bytes on the wire.
 */
class PacketAuth(key: ByteArray) {
    private val mac = Mac.getInstance("HmacSHA256").apply { init(SecretKeySpec(key, "HmacSHA256")) }
    private val scratch = ByteArray(32)

    /** Writes the tag at [len]; returns the new length. [buf] needs [TAG_SIZE] spare bytes. */
    fun sign(buf: ByteArray, len: Int): Int {
        mac.update(buf, 0, len)
        mac.doFinal(scratch, 0)
        System.arraycopy(scratch, 0, buf, len, TAG_SIZE)
        return len + TAG_SIZE
    }

    /** Constant-time check of the last [TAG_SIZE] bytes of buf[0, len). */
    fun verify(buf: ByteArray, len: Int): Boolean {
        if (len < Protocol.HEADER_SIZE + TAG_SIZE) return false
        val body = len - TAG_SIZE
        mac.update(buf, 0, body)
        mac.doFinal(scratch, 0)
        var diff = 0
        for (i in 0 until TAG_SIZE) diff = diff or (scratch[i].toInt() xor buf[body + i].toInt())
        return diff == 0
    }

    companion object { const val TAG_SIZE = 16 }
}
