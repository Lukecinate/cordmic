namespace CordMic.Core;

/// <summary>
/// When a gain control may be moved by the other side. 1.1.1 and 1.1.2 refused while the control merely had keyboard
/// focus or the pointer over it. The control keeps focus after the first click, so the readout stopped following the
/// other device until the user clicked somewhere else. Only a drag in progress, or an edit made a moment ago, holds the
/// control back.
/// </summary>
public static class GainFollow
{
    /// <summary>How long after the user's own edit a control ignores outside updates (a PONG still in flight).</summary>
    public const long HoldAfterEditMs = 1500;

    /// <param name="dragging">The knob or slider is being dragged right now.</param>
    /// <param name="nowMs">A monotonic clock in milliseconds.</param>
    /// <param name="lastUserEditMs">When the user last changed the control, or null if they have not.</param>
    public static bool MayFollowHost(bool dragging, long nowMs, long? lastUserEditMs) =>
        !dragging && (lastUserEditMs is not { } t || nowMs - t >= HoldAfterEditMs);
}
