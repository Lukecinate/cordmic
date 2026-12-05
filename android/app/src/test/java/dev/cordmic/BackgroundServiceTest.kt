package dev.cordmic

import android.app.Application
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.net.wifi.WifiManager
import androidx.test.core.app.ApplicationProvider
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

/**
 * After 1.1.1: closing the app must not end the microphone session. These tests pin the manifest contract (type,
 * permissions, stopWithTask) and the service's reaction to a removed task, Stop and a null restart intent, on the JVM.
 * Nothing here opens the microphone or a socket.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class BackgroundServiceTest {
    private val ctx: Context get() = ApplicationProvider.getApplicationContext<Application>()

    @After fun clear() { MicService.current = null }

    private fun serviceInfo(): ServiceInfo =
        ctx.packageManager.getServiceInfo(ComponentName(ctx, MicService::class.java), 0)

    @Test
    fun manifest_microphoneService_survivesTaskRemoval_andIsPrivate() {
        val info = serviceInfo()
        assertEquals(ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE, info.foregroundServiceType)
        assertEquals("stopWithTask must be false", 0, info.flags and ServiceInfo.FLAG_STOP_WITH_TASK)
        assertFalse("the service must not be callable by other apps", info.exported)
    }

    @Test
    fun manifest_requestsOnlyTheForegroundServicePermissionsItUses() {
        val perms = ctx.packageManager.getPackageInfo(ctx.packageName, PackageManager.GET_PERMISSIONS)
            .requestedPermissions.orEmpty().toSet()
        assertTrue("android.permission.FOREGROUND_SERVICE" in perms)
        assertTrue("android.permission.FOREGROUND_SERVICE_MICROPHONE" in perms)
        assertTrue("android.permission.POST_NOTIFICATIONS" in perms)
        assertTrue("android.permission.WAKE_LOCK" in perms)
        assertFalse("no service uses the connected-device type", "android.permission.FOREGROUND_SERVICE_CONNECTED_DEVICE" in perms)
        assertFalse("no battery-optimisation exemption is requested", "android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS" in perms)
    }

    private fun serviceWithSession(): Pair<org.robolectric.android.controller.ServiceController<MicService>, Streamer> {
        val ctl = Robolectric.buildService(MicService::class.java).create()
        val streamer = Streamer(ctx, Streamer.Config(manualHost = null))
        val f = MicService::class.java.getDeclaredField("streamer").apply { isAccessible = true }
        f.set(ctl.get(), streamer)
        MicService.current = streamer
        return ctl to streamer
    }

    @Test
    fun taskRemoved_keepsTheSessionRunning() {
        val (ctl, streamer) = serviceWithSession()
        ctl.get().onTaskRemoved(Intent(ctx, MainActivity::class.java))
        assertFalse("the service must not stop itself", shadowOf(ctl.get()).isStoppedBySelf)
        assertSame("the live session must stay registered", streamer, MicService.current)
    }

    @Test
    fun taskRemoved_endsTheSession_whenNotificationsAreOff() {
        shadowOf(ctx.getSystemService(android.app.NotificationManager::class.java)).setNotificationsEnabled(false)
        val (ctl, _) = serviceWithSession()
        ctl.get().onTaskRemoved(Intent(ctx, MainActivity::class.java))
        assertTrue("no visible Stop control: closing the app must end the microphone session",
            shadowOf(ctl.get()).isStoppedBySelf)
        assertNull(MicService.current)
    }

    @Test
    fun taskRemoved_endsTheSession_whenTheChannelIsBlocked() {
        val nm = ctx.getSystemService(android.app.NotificationManager::class.java)
        nm.createNotificationChannel(android.app.NotificationChannel("cordmic", "x", android.app.NotificationManager.IMPORTANCE_NONE))
        val (ctl, _) = serviceWithSession()
        ctl.get().onTaskRemoved(Intent(ctx, MainActivity::class.java))
        assertTrue(shadowOf(ctl.get()).isStoppedBySelf)
    }

    @Test
    fun notificationPolicy_needsBothAppAndChannelEnabled() {
        assertTrue(NotificationPolicy.stopControlVisible(true, null))
        assertTrue(NotificationPolicy.stopControlVisible(true, 2))
        assertFalse(NotificationPolicy.stopControlVisible(false, 2))
        assertFalse(NotificationPolicy.stopControlVisible(true, 0))
        assertFalse(NotificationPolicy.stopControlVisible(false, null))
    }

    @Test
    fun onDestroy_releasesLocksEvenWithoutASession() {
        val ctl = Robolectric.buildService(MicService::class.java).create()
        val svc = ctl.get()
        MicService::class.java.getDeclaredMethod("acquireWifiLocks").apply { isAccessible = true }.invoke(svc)
        val locks = MicService::class.java.getDeclaredField("wifiLocks").apply { isAccessible = true }
        @Suppress("UNCHECKED_CAST") val held = locks.get(svc) as List<WifiManager.WifiLock>
        assertTrue(held.isNotEmpty() && held.all { it.isHeld })
        ctl.destroy()
        assertTrue(held.none { it.isHeld })
    }

    @Test
    fun stopAction_endsTheSession() {
        val (ctl, _) = serviceWithSession()
        val r = ctl.get().onStartCommand(Intent(ctx, MicService::class.java).setAction(MicService.ACTION_STOP), 0, 1)
        assertEquals(android.app.Service.START_NOT_STICKY, r)
        assertTrue(shadowOf(ctl.get()).isStoppedBySelf)
        assertNull(MicService.current)
    }

    @Test
    fun nullRestartIntent_isIgnored_notStickyAndNeverStartsTheMicrophone() {
        val ctl = Robolectric.buildService(MicService::class.java).create()
        val r = ctl.get().onStartCommand(null, 0, 1)
        assertEquals(android.app.Service.START_NOT_STICKY, r)
        assertTrue(shadowOf(ctl.get()).isStoppedBySelf)
        assertNull(MicService.current)
        assertNull("no foreground notification may be posted for a restart nobody asked for",
            shadowOf(ctl.get()).lastForegroundNotification)
    }

    @Test
    fun runningService_neverAsksForRestart() {
        val (ctl, _) = serviceWithSession()
        // e.g. a second start request (accessory attach) while the session is live
        val r = ctl.get().onStartCommand(Intent(ctx, MicService::class.java), 0, 2)
        assertEquals(android.app.Service.START_NOT_STICKY, r)
    }

    @Test
    fun wifiLock_isHeldWhileStreamingAndReleasedOnStop() {
        val ctl = Robolectric.buildService(MicService::class.java).create()
        val svc = ctl.get()
        val acquire = MicService::class.java.getDeclaredMethod("acquireWifiLocks").apply { isAccessible = true }
        val locks = MicService::class.java.getDeclaredField("wifiLocks").apply { isAccessible = true }
        acquire.invoke(svc)
        @Suppress("UNCHECKED_CAST") val held = locks.get(svc) as List<WifiManager.WifiLock>
        assertEquals(NetworkLockPolicy.modes(34).size, held.size)
        assertTrue(held.all { it.isHeld })
        MicService::class.java.getDeclaredMethod("releaseWifiLocks").apply { isAccessible = true }.invoke(svc)
        assertTrue(held.none { it.isHeld })
        assertTrue((locks.get(svc) as List<*>).isEmpty())
    }

    @Test
    fun wifiLockPolicy_choosesTheLockThatWorksOnEachAndroidVersion() {
        assertEquals(listOf(NetworkLockPolicy.MODE_FULL_LOW_LATENCY), NetworkLockPolicy.modes(34))
        assertEquals(listOf(NetworkLockPolicy.MODE_FULL_LOW_LATENCY), NetworkLockPolicy.modes(35))
        assertEquals(listOf(NetworkLockPolicy.MODE_FULL_LOW_LATENCY, NetworkLockPolicy.MODE_FULL_HIGH_PERF), NetworkLockPolicy.modes(29))
        assertEquals(NetworkLockPolicy.modes(29), NetworkLockPolicy.modes(33))
        // The inlined constants must match the platform's.
        @Suppress("DEPRECATION")
        assertEquals(WifiManager.WIFI_MODE_FULL_HIGH_PERF, NetworkLockPolicy.MODE_FULL_HIGH_PERF)
        assertEquals(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, NetworkLockPolicy.MODE_FULL_LOW_LATENCY)
    }
}
