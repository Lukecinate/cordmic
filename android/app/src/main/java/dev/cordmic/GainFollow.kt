package dev.cordmic

/**
 * When the gain control may be moved by the PC. 1.1.1 and 1.1.2 refused while the control merely had focus. It keeps
 * focus after the first touch, so the readout stopped following the PC until another control took focus. Only a drag in
 * progress, or an edit made a moment ago, holds the control back. Mirrors CordMic.Core.GainFollow (C#).
 */
object GainFollow {
    /** How long after the user's own edit the control ignores outside updates (a PING still in flight). */
    const val HOLD_AFTER_EDIT_MS = 1500L

    fun mayFollowHost(dragging: Boolean, nowMs: Long, lastUserEditMs: Long?): Boolean =
        !dragging && (lastUserEditMs == null || nowMs - lastUserEditMs >= HOLD_AFTER_EDIT_MS)
}
