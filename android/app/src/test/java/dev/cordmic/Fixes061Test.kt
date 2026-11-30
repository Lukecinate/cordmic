package dev.cordmic

import java.net.InetAddress
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Regression tests for the 0.6.1 audit fixes on the phone side. */
class Fixes061Test {
    private fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
    private fun ip(s: String) = InetAddress.getByName(s)

    // Pairing and control-filter tests moved to PairingV2Test (protocol v2).

    @Test fun wakeLockIsRenewedBeforeItExpires() {
        assertTrue(WakeLockPolicy.RENEW_EVERY_MS < WakeLockPolicy.TIMEOUT_MS)
        assertTrue(WakeLockPolicy.shouldRenew(force = true, nowMs = 5, lastMs = 5))
        assertTrue(WakeLockPolicy.shouldRenew(force = false, nowMs = 5, lastMs = 0))
        assertFalse(WakeLockPolicy.shouldRenew(false, 1_000 + WakeLockPolicy.RENEW_EVERY_MS - 1, 1_000))
        assertTrue(WakeLockPolicy.shouldRenew(false, 1_000 + WakeLockPolicy.RENEW_EVERY_MS, 1_000))
        // Simulate 24 h of 1 s ticks: the lock is never allowed to lapse.
        var last = 0L; var heldUntil = 0L
        var t = 1L
        while (t <= 24 * 3600_000L) {
            if (WakeLockPolicy.shouldRenew(last == 0L, t, last)) { last = t; heldUntil = t + WakeLockPolicy.TIMEOUT_MS }
            assertTrue("lapsed at $t", heldUntil > t)
            t += 1000
        }
    }

    @Test fun updateIsStagedUnderAFixedName() {
        assertEquals("update.apk", UpdateInstaller.LOCAL_APK)
    }
}
