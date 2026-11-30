package dev.cordmic.usb

import android.app.Activity
import android.content.Intent
import android.hardware.usb.UsbAccessory
import android.hardware.usb.UsbManager
import android.os.Build
import android.os.Bundle
import android.util.Log
import dev.cordmic.MicService

/**
 * Receives ACTION_USB_ACCESSORY_ATTACHED. Does not change USB functions.
 * The system may show "Open CordMic for this accessory?".
 *
 * The activity has to be exported for the system's USB intent, so any app can also launch it. Audit follow-up: the
 * microphone service is started only for a real, currently attached CordMic accessory that this app already has
 * permission for, never for an accessory object another app made up.
 */
class AccessoryActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val acc = accessoryFrom(intent)
        val usb = getSystemService(UsbManager::class.java)
        if (acc != null && usb != null && AccessoryGate.isTrusted(intent?.action, acc, usb.accessoryList, usb.hasPermission(acc))) {
            val i = Intent(this, MicService::class.java)
            i.action = MicService.ACTION_ACCESSORY
            i.putExtra(UsbManager.EXTRA_ACCESSORY, acc)
            startForegroundService(i)
        } else if (acc != null || intent?.action != null) {
            Log.w("CordMic", "accessory launch ignored: not an attached CordMic accessory with permission")
        }
        finish()
    }

    @Suppress("DEPRECATION")
    private fun accessoryFrom(i: Intent?): UsbAccessory? =
        if (Build.VERSION.SDK_INT >= 33) i?.getParcelableExtra(UsbManager.EXTRA_ACCESSORY, UsbAccessory::class.java)
        else i?.getParcelableExtra(UsbManager.EXTRA_ACCESSORY)
}

/** Pure checks for [AccessoryActivity] (unit-tested). */
object AccessoryGate {
    const val MANUFACTURER = "CordMic"
    const val MODEL = "CordMic Mic"

    fun isTrusted(action: String?, acc: UsbAccessory, attached: Array<UsbAccessory>?, hasPermission: Boolean): Boolean =
        isTrusted(action, acc.manufacturer, acc.model, attached?.any { it == acc } == true, hasPermission)

    fun isTrusted(action: String?, manufacturer: String?, model: String?, attached: Boolean, hasPermission: Boolean): Boolean =
        action == UsbManager.ACTION_USB_ACCESSORY_ATTACHED &&
            manufacturer == MANUFACTURER && model == MODEL &&
            attached && hasPermission
}
