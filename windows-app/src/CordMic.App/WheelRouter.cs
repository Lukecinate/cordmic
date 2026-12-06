using CordMic.Core;

namespace CordMic.App;

/// <summary>
/// 1.1.3: the single place that decides what the mouse wheel does in the Settings window.
///
/// Why it exists. WinForms hands WM_MOUSEWHEEL to the control under (or focused near) the pointer, and each control
/// type answers differently: labels and panels pass it on, a combo box or slider changes its own value, a custom
/// control may do anything. Fixing one control type at a time is how the "page only scrolls over the scroll bar"
/// bug came back in 0.2.2, 0.7.0, 1.0.0 and 1.1.x. This class does not look at control types:
///  1. a message filter sees every wheel message that goes through the window's message loop and scrolls the page
///     whenever the pointer is over it (the rule is <see cref="WheelPolicy"/>);
///  2. every control in the page, now or added later at any depth, also forwards its own MouseWheel event, which
///     covers wheel messages that are sent straight to a window and never reach the message loop (some touchpad
///     drivers do this) and wheel events a control raised but did not handle.
/// Only an open drop-down list, or a value editor the user focused with the pointer on it, keeps the wheel.
/// </summary>
internal sealed class WheelRouter : IMessageFilter, IDisposable
{
    private const int WM_MOUSEWHEEL = 0x020A;
    private readonly Control _viewport;
    private readonly IWheelScroll _page;
    private readonly HashSet<Control> _hooked = new();
    private bool _disposed;

    public WheelRouter(Control viewport, IWheelScroll page)
    {
        _viewport = viewport;
        _page = page;
        Hook(viewport);
        Application.AddMessageFilter(this);
    }

    /// <summary>Number of controls currently forwarding the wheel (the viewport itself included).</summary>
    internal int HookedCount => _hooked.Count;

    /// <summary>True when <paramref name="c"/> forwards the wheel to the page.</summary>
    internal bool IsHooked(Control c) => _hooked.Contains(c);

    private void Hook(Control c)
    {
        if (_disposed || !_hooked.Add(c)) return;
        c.MouseWheel += OnControlWheel;
        c.ControlAdded += OnAdded;
        c.ControlRemoved += OnRemoved;
        foreach (Control child in c.Controls) Hook(child);
    }

    private void Unhook(Control c)
    {
        if (!_hooked.Remove(c)) return;
        c.MouseWheel -= OnControlWheel;
        c.ControlAdded -= OnAdded;
        c.ControlRemoved -= OnRemoved;
        foreach (Control child in c.Controls) Unhook(child);
    }

    private void OnAdded(object? sender, ControlEventArgs e) { if (e.Control is { } c) Hook(c); }
    private void OnRemoved(object? sender, ControlEventArgs e) { if (e.Control is { } c) Unhook(c); }

    private WheelAction Evaluate(int delta)
    {
        if (_disposed || _viewport.IsDisposed || !_viewport.IsHandleCreated) return WheelAction.Ignore;
        var form = _viewport.FindForm();
        if (form is null || form.IsDisposed || !form.Visible) return WheelAction.Ignore;
        bool over = _viewport.ClientRectangle.Contains(_viewport.PointToClient(Control.MousePosition));
        return WheelPolicy.Decide(delta, over, ComboDropped(form), EditorOwnsWheel(form));
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != WM_MOUSEWHEEL) return false;
        int delta = unchecked((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
        if (Evaluate(delta) != WheelAction.ScrollPage) return false;
        _page.Wheel(delta);
        return true;
    }

    private void OnControlWheel(object? sender, MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs { Handled: true }) return;
        if (Evaluate(e.Delta) != WheelAction.ScrollPage) return;
        _page.Wheel(e.Delta);
        if (e is HandledMouseEventArgs h) h.Handled = true;
    }

    /// <summary>True when the control under the pointer is, or sits inside, a value editor that currently owns the wheel.</summary>
    internal static bool EditorOwnsWheel(Control root)
    {
        var c = DeepChildAt(root, root.PointToClient(Control.MousePosition));
        for (Control? p = c; p is not null; p = p.Parent)
            if (p is IPreferWheelValue v && v.WantsWheel) return true;
        return false;
    }

    internal static Control? DeepChildAt(Control root, Point client)
    {
        Control? cur = root;
        var pt = client;
        while (true)
        {
            var child = cur.GetChildAtPoint(pt, GetChildAtPointSkip.Invisible | GetChildAtPointSkip.Disabled);
            if (child is null || child == cur) return cur;
            pt = child.PointToClient(cur.PointToScreen(pt));
            cur = child;
        }
    }

    internal static bool ComboDropped(Control root)
    {
        if (root is ComboBox { DroppedDown: true, Visible: true }) return true;
        foreach (Control c in root.Controls)
            if (ComboDropped(c)) return true;
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Application.RemoveMessageFilter(this);
        foreach (var c in _hooked.ToList()) { c.MouseWheel -= OnControlWheel; c.ControlAdded -= OnAdded; c.ControlRemoved -= OnRemoved; }
        _hooked.Clear();
        _disposed = true;
    }
}
