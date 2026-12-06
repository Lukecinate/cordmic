namespace CordMic.Core;

/// <summary>What the Settings window does with one mouse-wheel notch.</summary>
public enum WheelAction
{
    /// <summary>Not for the page (no movement, or the pointer is outside the scrolling page).</summary>
    Ignore,
    /// <summary>The page scrolls.</summary>
    ScrollPage,
    /// <summary>A control keeps the wheel: an open drop-down list, or a value editor the user has taken hold of.</summary>
    LeaveToControl,
}

/// <summary>
/// 1.1.3: the one rule for the wheel in the Settings window. The page scrolls from anywhere over it, over any label,
/// button, switch, list or slider, whatever control a future row adds. Only two things keep the wheel: a drop-down
/// list that is open, and a value editor that the user has focused while the pointer is over it. Every wheel path
/// (the window's message filter, and the per-control fallback for wheel messages that bypass it) asks this method.
/// </summary>
public static class WheelPolicy
{
    public static WheelAction Decide(int delta, bool pointerOverPage, bool listDroppedDown, bool valueEditorOwnsWheel)
    {
        if (delta == 0 || !pointerOverPage) return WheelAction.Ignore;
        if (listDroppedDown || valueEditorOwnsWheel) return WheelAction.LeaveToControl;
        return WheelAction.ScrollPage;
    }
}
