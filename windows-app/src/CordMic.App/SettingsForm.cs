using System.Diagnostics;
using System.Drawing.Drawing2D;
using CordMic.Core;
using CordMic.Core.Dsp;
using CordMic.Core.Updates;

namespace CordMic.App;

/// <summary>
/// 0.7.0 Settings window: pages on the left (Connection, Sound, Noise &amp; voice, Updates, Advanced), one scrolling
/// column of settings on the right, each with a plain-language label and one help line. What is shown and in which
/// order comes from <see cref="SettingsCatalog"/>; geometry from <see cref="SettingsLayout"/> (device pixels for the
/// window's current DPI, re-laid out on every resize or DPI change). Keyboard: Tab / Shift+Tab, arrow keys inside a
/// group, Ctrl+Tab / Ctrl+Shift+Tab (or Ctrl+PageDown/PageUp) for pages, Esc closes.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly AppController _app;
    private readonly Panel _nav;
    private readonly List<NavItem> _navItems = new();
    private readonly Label _version;
    private readonly PagePanel _content;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 500 };
    private SettingsPage _page;
    private readonly DpiResources<FontSet> _fonts;
    private readonly WheelRouter _wheel;

    public SettingsPage Page => _page;
    /// <summary>Fonts for this window's current DPI (audit M7).</summary>
    internal FontSet Fonts => _fonts.Current;

    public SettingsForm(AppController app, SettingsPage page)
    {
        _app = app;
        _fonts = new DpiResources<FontSet>(DeviceDpi, Theme.FontsFor);
        Text = L.T("set.title");
        Icon = Theme.SharedAppIcon();
        Font = Fonts.Body;
        BackColor = Theme.Surface;
        ForeColor = Theme.Ink;
        AutoScaleMode = AutoScaleMode.None; // every position is computed from DeviceDpi in the layout passes below
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        ShowInTaskbar = true;

        _nav = new DoubleBufferedPanel { BackColor = Theme.Background, Dock = DockStyle.Left };
        _nav.Paint += (_, e) => { using var pen = new Pen(Theme.Line); e.Graphics.DrawLine(pen, _nav.Width - 1, 0, _nav.Width - 1, _nav.Height); };
        foreach (var p in SettingsCatalog.Pages)
        {
            var it = new NavItem(this, p, L.T(SettingsCatalog.TitleKey(p)));
            it.Click += (_, _) => ShowPage(it.Page);
            _navItems.Add(it);
            _nav.Controls.Add(it);
        }
        _version = new Label
        {
            Font = Fonts.Small, ForeColor = Theme.Muted, BackColor = Color.Transparent, AutoSize = false, UseMnemonic = false,
            Text = L.T("set.version", _app.CurrentVersion) + (_app.InstallKind == InstallKind.Portable ? "\n" + L.T("set.portable") : ""),
        };
        _nav.Controls.Add(_version);
        _nav.Layout += (_, _) => LayoutNav();

        _content = new PagePanel(this) { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        Controls.Add(_content);
        Controls.Add(_nav);
        _wheel = new WheelRouter(_content, _content); // hooks the page and every control added to it, now or later

        _refresh.Tick += (_, _) => RefreshNow();
        Load += (_, _) => { ApplyFonts(DeviceDpi, rebuild: false); ApplyInitialSize(); ShowPage(page); _refresh.Start(); };
        // Audit M7: per-monitor DPI. Move to the rectangle Windows suggests, rebuild fonts for the new DPI (the old ones
        // are disposed after every control switched), then lay everything out again.
        DpiChanged += (_, e) =>
        {
            Bounds = e.SuggestedRectangle;
            ApplyMinimum();
            _nav.Width = Sx(SettingsLayout.NavWidth);
            if (!ApplyFonts(e.DeviceDpiNew, rebuild: true)) _content.Rebuild();
        };
        FormClosed += (_, _) => { _refresh.Stop(); _refresh.Dispose(); };
    }

    private bool ApplyFonts(int dpi, bool rebuild) => _fonts.Switch(dpi, fs =>
    {
        Font = fs.Body;
        _version.Font = fs.Small;
        foreach (var it in _navItems) it.ApplyFonts();
        if (rebuild) _content.Rebuild();
        else _content.ApplyHeaderFonts();
    });

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _wheel.Dispose();
            _fonts.Dispose();
        }
        base.Dispose(disposing);
    }

    internal int Sx(int logical) => SettingsLayout.Px(logical, Dpi);
    /// <summary>DPI used for layout: the window's, or a forced one for the UI self-test (<see cref="SelfTest"/>).</summary>
    internal int Dpi => _dpiOverride ?? DeviceDpi;
    private int? _dpiOverride;

    /// <summary>
    /// 0.7.2: builds every page at <paramref name="dpi"/> without showing the window (used by
    /// <c>CordMic.exe --self-test-ui</c>). Returns one line per page; throws on the first failure.
    /// </summary>
    internal IEnumerable<string> SelfTest(int dpi)
    {
        _dpiOverride = dpi;
        _fonts.Switch(dpi, fs => { Font = fs.Body; _version.Font = fs.Small; foreach (var it in _navItems) it.ApplyFonts(); });
        _content.Size = new Size(SettingsLayout.Px(SettingsLayout.DefaultWidth - SettingsLayout.NavWidth, dpi), SettingsLayout.Px(SettingsLayout.DefaultHeight, dpi));
        foreach (var p in SettingsCatalog.Pages)
        {
            ShowPage(p);
            RefreshNow();
            _content.ArrangeNow();
            int expected = SettingsCatalog.Items(p).Count();
            if (_content.RowCount != expected) throw new InvalidOperationException($"page {p}: {_content.RowCount} of {expected} rows built");
            if (_content.ContentHeight <= 0) throw new InvalidOperationException($"page {p}: empty layout");
            var problems = UiAudit.Check($"page {p}", _content, _wheel);
            if (problems.Count > 0) throw new InvalidOperationException(string.Join("; ", problems.Distinct()));
            yield return $"{p} @ {dpi * 100 / 96}%: {_content.RowCount} rows, {_content.ContentHeight} px";
        }
    }
    internal AppController App => _app;

    private void ApplyInitialSize()
    {
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        var (w, h) = SettingsLayout.InitialSize(Dpi, wa.Width, wa.Height);
        ApplyMinimum();
        Size = new Size(w, h);
        Location = new Point(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2);
        _nav.Width = Sx(SettingsLayout.NavWidth);
    }

    private void ApplyMinimum()
    {
        var wa = Screen.FromControl(this).WorkingArea;
        var (mw, mh) = SettingsLayout.MinimumSize(Dpi, wa.Width, wa.Height);
        MinimumSize = new Size(mw, mh);
    }

    private void LayoutNav()
    {
        int y = Sx(14), x = Sx(10), w = _nav.Width - Sx(20), h = Sx(38);
        foreach (var it in _navItems) { it.SetBounds(x, y, w, h); y += h + Sx(2); }
        int vh = Sx(40);
        _version.SetBounds(Sx(22), _nav.ClientSize.Height - vh - Sx(12), w - Sx(12), vh);
    }

    public void ShowPage(SettingsPage p)
    {
        _page = p;
        foreach (var it in _navItems) { it.Selected = it.Page == p; it.TabIndex = (int)it.Page; }
        _content.Show(p);
        Text = L.T("set.title") + " – " + L.T(SettingsCatalog.TitleKey(p));
    }

    /// <summary>Pulls current values into the visible page (500 ms timer, and immediately on updater events).</summary>
    public void RefreshNow()
    {
        if (IsDisposed) return;
        foreach (var it in _navItems) it.Badge = it.Page == SettingsPage.Updates && _app.Update.ReadyToInstall;
        _content.RefreshRows();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (ActiveControl is ComboBox { DroppedDown: true }) return base.ProcessCmdKey(ref msg, keyData);
            Close();
            return true;
        }
        if (keyData is (Keys.Control | Keys.Tab) or (Keys.Control | Keys.PageDown)) { Step(+1); return true; }
        if (keyData is (Keys.Control | Keys.Shift | Keys.Tab) or (Keys.Control | Keys.PageUp)) { Step(-1); return true; }
        if (keyData is Keys.PageDown or Keys.PageUp)
        {
            if (ActiveControl is ComboBox { DroppedDown: true }) return base.ProcessCmdKey(ref msg, keyData);
            _content.PageScroll(keyData == Keys.PageDown ? +1 : -1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Step(int d)
    {
        int n = SettingsCatalog.Pages.Length;
        var next = SettingsCatalog.Pages[(((int)_page + d) % n + n) % n];
        ShowPage(next);
        _navItems[(int)next].Focus();
    }

    // ------------------------------------------------------------------ page

    /// <summary>Scrolling page: title, one lead line, then the rows, stacked by <see cref="SettingsLayout.Stack"/>.</summary>
    private sealed class PagePanel : DoubleBufferedPanel, IWheelScroll
    {
        private readonly SettingsForm _f;
        private readonly Label _title, _lead, _keys;
        private readonly List<Row> _rows = new();
        private SettingsPage _page;
        // 0.7.2: 0.7.0/0.7.1 set AutoScroll first; WinForms ran a layout pass inside this constructor, before the labels
        // existed, and the Settings window never opened (NullReferenceException in Row.Measure). Every field is now
        // created first and layout is refused until the constructor has finished.
        private readonly LayoutGate _gate = new();

        public PagePanel(SettingsForm f)
        {
            _f = f;
            _title = new Label { Font = f.Fonts.Title, ForeColor = Theme.Ink, BackColor = Color.Transparent, AutoSize = false, UseMnemonic = false };
            _lead = new Label { Font = f.Fonts.Body, ForeColor = Theme.Muted, BackColor = Color.Transparent, AutoSize = false, UseMnemonic = false };
            _keys = new Label { Font = f.Fonts.Small, ForeColor = Theme.Muted, BackColor = Color.Transparent, AutoSize = false, UseMnemonic = false, Text = L.T("set.keys") };
            _gate.MarkBuilt();
            AutoScroll = true; // may raise Layout; safe now
        }

        internal int RowCount => _rows.Count;
        internal int ContentHeight => AutoScrollMinSize.Height;

        public void Show(SettingsPage p) { _page = p; Rebuild(); }

        public void Wheel(int delta)
        {
            int lines = SystemInformation.MouseWheelScrollLines;
            int step = lines < 0 ? ClientSize.Height : _f.Sx(16) * Math.Max(1, lines);
            ApplyScroll(delta, step);
        }

        /// <summary>PageUp / PageDown: one viewport, minus a small overlap, per keypress.</summary>
        public void PageScroll(int direction)
        {
            int step = Math.Max(1, ClientSize.Height - _f.Sx(32));
            ApplyScroll(direction < 0 ? 120 : -120, step);
        }

        private void ApplyScroll(int delta, int step)
        {
            int max = Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height);
            AutoScrollPosition = new Point(0, SettingsLayout.NextWheelScrollY(AutoScrollPosition.Y, delta, step, max));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Wheel(e.Delta);
            if (e is HandledMouseEventArgs h) h.Handled = true;
        }

        public void ApplyHeaderFonts()
        {
            _title.Font = _f.Fonts.Title;
            _lead.Font = _f.Fonts.Body;
            _keys.Font = _f.Fonts.Small;
        }

        public void Rebuild()
        {
            SuspendLayout();
            ApplyHeaderFonts();
            foreach (var r in _rows) r.Dispose();
            _rows.Clear();
            Controls.Clear();
            AutoScrollPosition = Point.Empty;
            _title.Text = L.T(SettingsCatalog.TitleKey(_page));
            _lead.Text = _page == SettingsPage.Updates
                ? L.T(SettingsCatalog.LeadKey(_page), _f.App.CurrentVersion)
                : L.T(SettingsCatalog.LeadKey(_page));
            Controls.Add(_title);
            Controls.Add(_lead);
            int tab = 0;
            foreach (var item in SettingsCatalog.Items(_page))
            {
                var row = RowFactory.Create(_f, item);
                if (row is null) continue;
                row.TabIndex = tab++;
                _rows.Add(row);
                Controls.Add(row);
            }
            _keys.TabIndex = tab;
            Controls.Add(_keys);
            foreach (var r in _rows) r.RefreshValue();
            ResumeLayout(false);
            PerformLayout();
        }

        public void RefreshRows()
        {
            bool relayout = false;
            foreach (var r in _rows)
            {
                bool wasShown = r.Wanted;
                if (r.RefreshValue()) relayout = true;
                if (r.Wanted != wasShown) relayout = true;
            }
            if (relayout) PerformLayout();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!_gate.TryEnter()) return; // not built yet, or a pass is already running
            try { Arrange(); }
            finally { _gate.Exit(); }
        }

        internal void ArrangeNow() { if (_gate.TryEnter()) { try { Arrange(); } finally { _gate.Exit(); } } }

        private void Arrange()
        {
            // Geometry comes from SettingsLayout.Compose (Core, unit-tested headless); this only measures and applies it.
            // The page is laid out for the width it has WITH the scroll bar showing, so text never runs under the bar
            // and the height we compute is the height we get. A layout request that arrives while we apply (WinForms
            // resizing the page because the bar appeared) is not dropped: the pass repeats, at most three times.
            for (int pass = 0; pass < 3; pass++)
            {
                int w = SettingsLayout.LayoutWidth(ClientSize.Width, VerticalScroll.Visible, _f.Dpi);
                ApplyGeometry(w);
                bool again = _gate.TakePending() || SettingsLayout.LayoutWidth(ClientSize.Width, VerticalScroll.Visible, _f.Dpi) != w;
                if (!again) break;
            }
            Invalidate();
        }

        private void ApplyGeometry(int width)
        {
            var shown = _rows.Where(r => r.Wanted).ToList();
            var g = SettingsLayout.Compose(width, _f.Dpi, w => Row.Measure(_title, w), w => Row.Measure(_lead, w),
                shown.Select(r => (Func<int, int>)r.Arrange).ToList(), w => Row.Measure(_keys, w));
            int oy = AutoScrollPosition.Y;
            _title.SetBounds(g.Title.X, g.Title.Y + oy, g.Title.W, g.Title.H);
            _lead.SetBounds(g.Lead.X, g.Lead.Y + oy, g.Lead.W, g.Lead.H);
            for (int i = 0; i < shown.Count; i++) shown[i].SetBounds(g.Rows[i].X, g.Rows[i].Y + oy, g.Rows[i].W, g.Rows[i].H);
            _keys.SetBounds(g.Keys.X, g.Keys.Y + oy, g.Keys.W, g.Keys.H);
            if (AutoScrollMinSize.Height != g.Total) AutoScrollMinSize = new Size(0, g.Total);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(Theme.Line);
            var shown = _rows.Where(r => r.Wanted).ToList();
            for (int i = 1; i < shown.Count; i++)
            {
                int y = shown[i].Top - _f.Sx(SettingsLayout.RowGap) / 2;
                e.Graphics.DrawLine(pen, shown[i].Left, y, shown[i].Right, y);
            }
        }

    }

    // ------------------------------------------------------------------ nav

    private sealed class NavItem : Control
    {
        private readonly SettingsForm _f;
        private bool _selected, _badge, _hover;
        public SettingsPage Page { get; }

        public NavItem(SettingsForm f, SettingsPage page, string text)
        {
            _f = f; Page = page; Text = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            TabStop = true; Cursor = Cursors.Hand; Font = f.Fonts.Body;
            AccessibleRole = AccessibleRole.PageTab; AccessibleName = text;
        }

        public bool Selected { get => _selected; set { if (_selected == value) return; _selected = value; ApplyFonts(); } }
        public void ApplyFonts() { Font = _selected ? _f.Fonts.Strong : _f.Fonts.Body; Invalidate(); }
        public bool Badge { get => _badge; set { if (_badge == value) return; _badge = value; AccessibleDescription = value ? L.T("menu.updateReady", _f.App.Update.Tag) : null; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override bool IsInputKey(Keys k) => k is Keys.Up or Keys.Down || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Enter or Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; return; }
            if (e.KeyCode is Keys.Up or Keys.Down)
            {
                int n = SettingsCatalog.Pages.Length;
                var next = SettingsCatalog.Pages[(((int)Page + (e.KeyCode == Keys.Down ? 1 : -1)) % n + n) % n];
                _f.ShowPage(next);
                _f._navItems[(int)next].Focus();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (_selected || _hover)
            {
                using var path = Theme.Rounded(r, _f.Sx(6));
                using var b = new SolidBrush(_selected ? Theme.Surface : Theme.SurfaceMuted);
                g.FillPath(b, path);
            }
            if (_selected)
            {
                using var bar = new SolidBrush(Theme.Accent);
                g.FillRectangle(bar, 0, _f.Sx(8), _f.Sx(3), Height - _f.Sx(16));
            }
            var tr = new Rectangle(_f.Sx(12), 0, Width - _f.Sx(40), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (_badge)
            {
                int d = _f.Sx(9);
                using var b = new SolidBrush(Theme.Accent);
                g.FillEllipse(b, Width - _f.Sx(14) - d, (Height - d) / 2, d, d);
            }
            if (Focused && ShowFocusCues)
            {
                using var pen = new Pen(Theme.Ink) { DashStyle = DashStyle.Dot };
                g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
            }
        }
    }
}

/// <summary>Panel with double buffering (no flicker while the page scrolls or the 500 ms refresh runs).</summary>
internal class DoubleBufferedPanel : Panel
{
    public DoubleBufferedPanel() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); }
}

/// <summary>Builds the control for one catalog item and binds it to <see cref="AppController"/>.</summary>
internal static class RowFactory
{
    static (string Line1, string? Line2) PhoneDataText(AppController app) =>
        SettingsRowText.PhoneData(app.HasTetherAdapter, app.MicOnly.HasAdapter, app.MicOnly.Blocked, app.MicOnly.Gap);
    public static Row? Create(SettingsForm f, SettingItem item)
    {
        var app = f.App;
        string T(string k) => L.T(k);
        string? H(SettingItem i) => i.HelpKey is null ? null : L.T(i.HelpKey);
        switch (item.Id)
        {
            // Connection
            case "phone":
                return new StatusRow(f, T(item.LabelKey), H(item), () => app.Status.Title, () => app.Status.Detail) { Guidance = () => app.Status.Help };
            case "phoneData":
                return new StatusRow(f, T(item.LabelKey), H(item),
                    () => PhoneDataText(app).Line1, () => PhoneDataText(app).Line2)
                {
                    LineColor = () => !app.HasTetherAdapter ? Theme.Muted
                        : app.MicOnly.Blocked ? Theme.Accent
                        : Theme.Amber,
                };
            case "pairing":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.PairingEnabled, v => app.SetPairing(v))
                {
                    Extra = () => app.PairingCode is { } pc ? L.T("set.pairing.code", Pairing.Format(pc))
                        + (app.PairingWaitingFor is { } wf ? "\n" + L.T("ui.pair.waiting", wf) : "") : null,
                    ExtraLink = (L.T("ui.pair.new"), () => app.NewPairingCode()),
                };
            case "startup":
                return new ToggleRow(f, T(item.LabelKey), H(item), SafeStartup, v => app.SetStartup(v));
            case "language":
                return new ChoiceRow(f, T(item.LabelKey), H(item),
                    () => new List<(object, string)> { (L.Auto, L.T("menu.language.auto")), (L.English, "English"), (L.Indonesian, "Bahasa Indonesia") },
                    () => app.Language, k => app.SetLanguage((string)k));
            // Sound
            case "output":
                return new ChoiceRow(f, T(item.LabelKey), H(item), () => OutputItems(app), () => (object?)app.OutputDeviceId ?? AutoKey.Value,
                    k => app.SetOutput(k is RenderDevice d ? d : null), keyEquals: (a, b) => KeyOf(a) == KeyOf(b), onDropDown: app.RecheckDevices);
            case "installCable":
                return new ButtonRow(f, T(item.LabelKey), H(item), async () => await app.InstallVbCableAsync(), () => app.CableInstallStatus)
                { ShowWhen = () => app.CableName is null && app.OutputDeviceId is null };
            case "autoVolume":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.DisplayedAutoVolume, v => app.SetAutoVolume(v));
            case "gain":
                return new GainRow(f, T(item.LabelKey), H(item), () => app.DisplayedGain, v => app.SetMicGain(v));
            case "delay":
                return new SegmentedRow(f, T(item.LabelKey), H(item),
                    SettingsChoices.DelayChoices.Select(c => ((object)c, L.T(SettingsChoices.DelayKey(c)))).ToList(),
                    () => app.DisplayedDelay, k => app.SetDelayChoice((DelayChoice)k))
                {
                    Extra = () =>
                    {
                        var parts = new List<string>();
                        if (app.DisplayedDelay == DelayChoice.Custom) parts.Add(L.T("set.delay.custom"));
                        if (app.EstLatencyMs() is { } ms) parts.Add(L.T("set.delay.now", ms.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)));
                        return parts.Count == 0 ? null : string.Join(" ", parts);
                    },
                };
            // Noise & voice
            case "noise":
                return new RadioRow(f, T(item.LabelKey), H(item),
                    SettingsChoices.NoiseChoices.Select(c => ((object)c, L.T(SettingsChoices.NoiseKey(c)), L.T(SettingsChoices.NoiseKey(c) + ".help"))).ToList(),
                    () => app.DisplayedNoiseChoice, k => app.SetNoiseChoice((NoiseChoice)k))
                {
                    Note = () =>
                    {
                        var notes = new List<string>();
                        if (app.MicSilenced) notes.Add(L.T("ui.mic.silenced"));
                        if (!string.IsNullOrEmpty(app.StudioNotice) && app.StudioNotice != L.T("ui.studio.on")) notes.Add(app.StudioNotice);
                        if (app.MoveCloserHint) notes.Add(L.T("ui.hint.closer"));
                        return notes.Count == 0 ? null : string.Join("\n", notes);
                    },
                };
            case "clarity":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.DisplayedVoiceClarity, v => app.SetVoiceClarity(v));
            case "podcast":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.PodcastVoiceChain, v => app.SetPodcastVoiceChain(v));
            case "frontFocus":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.DisplayedFrontFocus, v => app.SetFrontFocus(v));
            case "detected":
                return new NoteRow(f, T(item.LabelKey), () =>
                {
                    var lines = new List<string>();
                    if (!string.IsNullOrEmpty(app.DetectedSummary)) lines.Add(app.DetectedSummary);
                    if (app.SpeechLow) lines.Add(L.T("ui.speechLow"));
                    return lines.Count == 0 ? null : string.Join("\n", lines);
                }, () => app.SpeechLow ? Theme.Amber : Theme.Muted);
            // Updates
            case "updateCard":
                return new UpdateCardRow(f);
            case "autoUpdate":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.DisplayedAutoUpdate, v => app.SetAutoUpdate(v));
            case "installOnQuit":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.InstallOnQuit, v => app.SetInstallOnQuit(v));
            case "releasePage":
                return new LinkRow(f, T(item.LabelKey) + " \u2197", null, app.OpenReleasePage);
            // Advanced
            case "jitter":
                return new ChoiceRow(f, T(item.LabelKey), H(item),
                    () => Enum.GetValues<JitterPreset>().Select(p => ((object)p, Presets.Label(p))).ToList(),
                    () => app.Jitter, k => app.SetJitter((JitterPreset)k));
            case "outMode":
                return new ChoiceRow(f, T(item.LabelKey), H(item),
                    () => OutputModes.All.Select(m => ((object)m, OutputModes.Label(m))).ToList(),
                    () => app.OutputMode, k => app.SetOutputMode((OutputMode)k));
            case "frontFocusAr":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.DisplayedFrontFocusAr, v => app.SetFrontFocusAudioRecord(v));
            case "optimizeCable":
                return new ButtonRow(f, T(item.LabelKey), H(item), async () =>
                {
                    if (app.OptimizeRunning) { app.CancelOptimizeCable(); return; }
                    await app.RequestOptimizeCableAsync();
                }, () => string.Join("\n", new[] { app.OptimizeStatus, app.PeriodHint }.Where(s => !string.IsNullOrEmpty(s))))
                {
                    ShowWhen = () => app.CableFound || app.CableNeedsOptimize || app.OptimizeRunning,
                    Caption = () => app.OptimizeRunning ? L.T("ui.cable.optimizeCancel") : L.T("ui.cable.optimize"),
                };
            case "usbStatus":
                return new StatusRow(f, T(item.LabelKey), H(item), () => app.UsbStatusText, () => null);
            case "usbMode":
                return new ChoiceRow(f, T(item.LabelKey), H(item),
                    () => new List<(object, string)>
                    {
                        (CordMic.Core.Usb.UsbConnectionModeName.Auto, L.T("set.usbMode.auto")),
                        (CordMic.Core.Usb.UsbConnectionModeName.UsbOnly, L.T("set.usbMode.usb")),
                        (CordMic.Core.Usb.UsbConnectionModeName.TetherOnly, L.T("set.usbMode.tether")),
                    },
                    () => app.UsbConnectionMode, k => app.SetUsbConnectionMode((string)k));
            case "usbEngineOff":
                return new ToggleRow(f, T(item.LabelKey), H(item), () => app.UsbEngineOff, v => app.SetUsbEngineOff(v));
            case "usbRetry":
                return new ButtonRow(f, T(item.LabelKey), H(item), () => { app.TryUsbAgain(); return Task.CompletedTask; }, () => null);
            case "usbSetup":
                return new ButtonRow(f, T(item.LabelKey), H(item), () => { app.UsbSetup(); return Task.CompletedTask; }, () => app.UsbBindingOem is { } oem ? L.T("set.usbSetup.installed", oem) : null) { Caption = () => app.UsbSetupCaption };
            case "copyDiagnostics":
                return new ButtonRow(f, T(item.LabelKey), H(item), () => { app.CopySanitizedDiagnostics(); return Task.CompletedTask; }, () => null);
            case "fixRoute":
                return new ButtonRow(f, T(item.LabelKey), H(item), () => { app.FixRoute(); return Task.CompletedTask; }, () => null)
                { CanClick = () => app.HasTetherAdapter, DisabledHint = () => L.T("menu.fixRoute.off") };
            case "micMode":
                return new LinkRow(f, T(item.LabelKey), null, app.ShowMicModeInfo);
            case "getCable":
                return new LinkRow(f, T(item.LabelKey) + " \u2197", null, () => { try { Process.Start(new ProcessStartInfo("https://vb-audio.com/Cable/") { UseShellExecute = true }); } catch (Exception) { } });
            case "openLog":
                return new LinkRow(f, T(item.LabelKey), null, app.OpenLog);
            case "resetAudio":
                return new LinkRow(f, T(item.LabelKey), H(item), app.ResetAudioSettings);
        }
        return null;
    }

    private sealed class AutoKey { public static readonly AutoKey Value = new(); }

    private static string KeyOf(object? o) => o switch { RenderDevice d => d.Id, string s => s, _ => "" };

    private static bool SafeStartup() { try { return Startup.IsEnabled(); } catch (Exception) { return false; } }

    private static List<(object, string)> OutputItems(AppController app)
    {
        var auto = app.CableName is null ? L.T("menu.output.autoNone") : L.T("menu.output.auto", app.CableName);
        var items = new List<(object, string)> { (AutoKey.Value, auto) };
        foreach (var d in app.Devices.OrderBy(d => DeviceRules.VirtualCableRank(d.Name) is var r && r >= 0 ? r : 99).ThenBy(d => d.Name))
            items.Add((d, d.Name));
        return items;
    }
}
