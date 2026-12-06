using System.Text.RegularExpressions;
using CordMic.Core;

/// <summary>
/// 1.1.3: the Settings-window scroll bug came back in 0.2.2, 0.7.0, 1.0.0 and 1.1.x because each fix covered the control
/// types that existed that day. These tests pin the structure instead: one wheel rule, one router that covers every
/// control at any depth, no control type that can take the wheel on its own, and a page layout that cannot come out
/// shorter than its content. WinForms cannot run on the Linux build machine; the same rules are checked on the real
/// controls by <c>CordMic.exe --self-test-ui</c> (see UiAudit.cs), and the source checks below keep that wiring in place.
/// </summary>
public class SettingsScrollGuardTests
{
    private static string AppDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "CordMic.sln"))) d = d.Parent;
        Assert.NotNull(d);
        return Path.Combine(d!.FullName, "src", "CordMic.App");
    }

    private static IEnumerable<(string File, string Text)> AppSources() =>
        Directory.GetFiles(AppDir(), "*.cs", SearchOption.TopDirectoryOnly)
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f).Replace("\r\n", "\n")));

    private static string Src(string name) => File.ReadAllText(Path.Combine(AppDir(), name)).Replace("\r\n", "\n");

    private static string Body(string src, string signature)
    {
        int i = src.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(i >= 0, "not found: " + signature);
        int open = src.IndexOf('{', i), depth = 0;
        for (int j = open; j < src.Length; j++)
        {
            if (src[j] == '{') depth++;
            else if (src[j] == '}' && --depth == 0) return src.Substring(open, j - open + 1);
        }
        throw new InvalidOperationException("unbalanced braces after " + signature);
    }

    private static string EnclosingClass(string text, int index)
    {
        var m = Regex.Matches(text[..index], @"\b(?:class|struct)\s+(\w+)").Cast<Match>().LastOrDefault();
        return m?.Groups[1].Value ?? "";
    }

    // ---- one wheel rule --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(120, true, false, false, WheelAction.ScrollPage)]
    [InlineData(-120, true, false, false, WheelAction.ScrollPage)]
    [InlineData(15, true, false, false, WheelAction.ScrollPage)]            // touchpad: small deltas still scroll
    [InlineData(0, true, false, false, WheelAction.Ignore)]
    [InlineData(120, false, false, false, WheelAction.Ignore)]             // pointer outside the page
    [InlineData(120, true, true, false, WheelAction.LeaveToControl)]       // an open drop-down list keeps it
    [InlineData(120, true, false, true, WheelAction.LeaveToControl)]       // a focused value editor under the pointer keeps it
    [InlineData(120, true, true, true, WheelAction.LeaveToControl)]
    [InlineData(120, false, true, true, WheelAction.Ignore)]
    public void WheelPolicy_ScrollsPageFromAnywhereUnlessAListIsOpenOrAnEditorOwnsIt(int delta, bool over, bool dropped, bool editor, WheelAction expected) =>
        Assert.Equal(expected, WheelPolicy.Decide(delta, over, dropped, editor));

    [Fact]
    public void WheelPolicy_OnlyTwoThingsEverKeepTheWheel()
    {
        foreach (var delta in new[] { -240, -1, 1, 120 })
            foreach (var dropped in new[] { false, true })
                foreach (var editor in new[] { false, true })
                {
                    var a = WheelPolicy.Decide(delta, true, dropped, editor);
                    Assert.Equal(dropped || editor ? WheelAction.LeaveToControl : WheelAction.ScrollPage, a);
                }
    }

    // ---- no control type can take the wheel on its own ----------------------------------------------------------------

    [Fact]
    public void OnlyTheRouterAndTheKnownWheelOwnersTouchTheWheel()
    {
        // Any new control that overrides OnMouseWheel or reads WM_MOUSEWHEEL must be added here on purpose, with a
        // reason; otherwise a future control could swallow the wheel again.
        var allowed = new Dictionary<string, string>
        {
            ["GainControl"] = "value editor: adjusts only while hovered and focused, else base.OnMouseWheel lets the router scroll",
            ["PagePanel"] = "the scrolling page itself",
            ["WheelGuard"] = "forwards from native ComboBox/TrackBar WndProc",
            ["WheelRouter"] = "the single router",
        };
        var seen = new HashSet<string>();
        foreach (var (file, raw) in AppSources())
        {
            var text = Regex.Replace(raw, @"^\s*//.*$", "", RegexOptions.Multiline); // comments may mention the wheel
            foreach (Match m in Regex.Matches(text, @"override void OnMouseWheel|0x020A|WM_MOUSEWHEEL|MouseWheel\s*\+="))
            {
                var cls = EnclosingClass(text, m.Index);
                Assert.True(allowed.ContainsKey(cls), $"{file}: class {cls} handles the mouse wheel; Settings controls must leave it to WheelRouter (add it to the allow-list with a reason only if it truly owns a value)");
                seen.Add(cls);
            }
        }
        Assert.Contains("WheelRouter", seen);
        Assert.Contains("GainControl", seen);
    }

    [Fact]
    public void NativeWheelConsumersInTheSettingsPageAreWrappedSoTheyForwardTheWheel()
    {
        // ComboBox, TrackBar, list boxes, spin boxes and text boxes act on the wheel inside Windows itself. In the
        // Settings page they may only be created as the Page* wrappers, which forward to the page.
        string[] native = { "ComboBox", "TrackBar", "ListBox", "CheckedListBox", "NumericUpDown", "DomainUpDown", "TextBox", "RichTextBox", "MaskedTextBox", "ListView", "TreeView", "DateTimePicker", "MonthCalendar", "DataGridView", "WebBrowser", "PropertyGrid", "HScrollBar", "VScrollBar" };
        var rows = Src("SettingsRows.cs");
        var form = Src("SettingsForm.cs");
        foreach (var t in native)
        {
            Assert.False(Regex.IsMatch(rows + form, @"new\s+" + t + @"\s*[({]"), $"Settings code creates a bare {t}; use a Page{t} wrapper that forwards the wheel");
            Assert.False(Regex.IsMatch(rows + form, @":\s*" + t + @"\b(?!\w)") && !Regex.IsMatch(rows + form, @"class\s+Page" + t + @"\s*:\s*" + t), $"a {t} subclass in the Settings code must be named Page{t}");
        }
        foreach (Match m in Regex.Matches(rows, @"class\s+(Page\w+)\s*:\s*(\w+)"))
        {
            var body = Body(rows[m.Index..], "class " + m.Groups[1].Value);
            Assert.Contains("WheelGuard.Forward(this, ref m)", body);
        }
        Assert.Contains("class PageComboBox : ComboBox", rows);
        Assert.Contains("class PageTrackBar : TrackBar", rows);
    }

    [Fact]
    public void ValueEditorsHandBackTheWheelWhenTheyDoNotOwnIt()
    {
        var gain = Src("GainControl.cs");
        Assert.Contains("class GainControl : Control, IPreferWheelValue", gain);
        var wheel = Body(gain, "protected override void OnMouseWheel(MouseEventArgs e)");
        Assert.Contains("!WantsWheel", wheel);
        Assert.Contains("base.OnMouseWheel(e)", wheel);
        // In the Settings page the editor owns the wheel only when focused as well as hovered.
        Assert.Contains("public bool WantsWheel => _hover && (_compact || ContainsFocus);", gain);
        // Every IPreferWheelValue implementer is covered by this check.
        foreach (var (file, text) in AppSources())
            foreach (Match m in Regex.Matches(text, @"class\s+(\w+)[^{]*\bIPreferWheelValue\b"))
                Assert.True(m.Groups[1].Value == "GainControl", $"{file}: {m.Groups[1].Value} implements IPreferWheelValue; extend this test for it");
    }

    [Fact]
    public void GainEditor_WheelNeedsFocus_ButFocusNeverBlocksTheOtherDevice()
    {
        // 1.1.1 tied both rules to focus: the page did not scroll over the editor AND the readout stopped following
        // the phone. They are separate rules: the wheel needs hover + focus, remote updates only wait for a drag or a
        // fresh edit. Keep both.
        var gain = Src("GainControl.cs");
        var follow = Body(gain, "public bool MayFollowHost");
        foreach (var word in new[] { "Focus", "Focused", "WantsWheel", "_hover" })
            Assert.DoesNotContain(word, follow);
        Assert.Contains("GainFollow.MayFollowHost(", gain);
        foreach (var (file, text) in AppSources())
        {
            if (file == "GainControl.cs") continue;
            Assert.DoesNotMatch(@"_gain\.(ContainsFocus|Focused)\b", text);
            Assert.DoesNotMatch(@"if\s*\(\s*!?_gain\.Capture", text);
        }
        Assert.Contains("_gain.MayFollowHost", Src("MainForm.cs"));
        Assert.Contains("_gain.MayFollowHost", Src("SettingsRows.cs"));
        Assert.Contains("_lastUserEditMs = Environment.TickCount64", gain);
    }

    [Fact]
    public void ThereIsExactlyOneMessageFilter_AndItCoversEveryControlAddedLater()
    {
        int filters = 0;
        foreach (var (file, text) in AppSources())
        {
            filters += Regex.Matches(text, @":\s*IMessageFilter|,\s*IMessageFilter").Count;
            if (file != "WheelRouter.cs") Assert.DoesNotContain("AddMessageFilter", text);
        }
        Assert.True(filters == 1, "exactly one IMessageFilter (WheelRouter) is allowed, found " + filters);

        var router = Src("WheelRouter.cs");
        var hook = Body(router, "private void Hook(Control c)");
        Assert.Contains("c.MouseWheel += OnControlWheel;", hook);
        Assert.Contains("c.ControlAdded += OnAdded;", hook);                 // controls added at runtime, at any depth
        Assert.Contains("foreach (Control child in c.Controls) Hook(child);", hook); // controls that already exist
        Assert.Contains("Hook(c)", Body(router, "private void OnAdded(object? sender, ControlEventArgs e)") + "Hook(c)");
        Assert.Contains("WheelPolicy.Decide", router);
        Assert.Contains("Hook(viewport);", router);

        var form = Src("SettingsForm.cs");
        Assert.Contains("_wheel = new WheelRouter(_content, _content);", form);
        // The page adds rows to itself only through Controls.Add inside Rebuild; the router hooks the page itself.
        Assert.Single(Regex.Matches(form, @"new\s+PagePanel\("));
    }

    [Fact]
    public void SelfTestRunsTheControlAuditOnEveryPage()
    {
        var form = Src("SettingsForm.cs");
        Assert.Contains("UiAudit.Check(", Body(form, "internal IEnumerable<string> SelfTest(int dpi)"));
        var audit = Src("UiAudit.cs");
        Assert.Contains("router.IsHooked(c)", audit);
        Assert.Contains("TextDuplicates.Find(texts)", audit);
        Assert.Contains("scroll range", audit);
        // The self-test builds every page in both languages at 100, 150 and 200 %.
        var st = Src("UiSelfTest.cs");
        Assert.Contains("new[] { L.English, L.Indonesian }", st);
        Assert.Contains("{ 96, 144, 192 }", st);
    }

    [Fact]
    public void EveryRowIsBuiltByTheFactoryForThePage_SoNoRowEscapesTheRouter()
    {
        var rows = Src("SettingsRows.cs");
        var factory = Src("SettingsForm.cs");
        foreach (Match m in Regex.Matches(rows, @"class\s+(\w+Row)\s*:\s*Row\b"))
            Assert.True(Regex.IsMatch(factory, @"new\s+" + m.Groups[1].Value + @"\("), $"{m.Groups[1].Value} is never created by RowFactory");
        // Rows are only ever added to the page, never to a form or panel that the router does not watch.
        Assert.DoesNotContain("Controls.Add(row)", rows);
    }

    // ---- the page cannot be laid out shorter than its content -----------------------------------------------------------

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void LayoutWidth_IsTheSameWithOrWithoutTheScrollBar(int dpi)
    {
        int bar = SettingsLayout.Px(SettingsLayout.ScrollBarWidth, dpi);
        for (int full = SettingsLayout.Px(560, dpi); full < SettingsLayout.Px(1700, dpi); full += 37)
        {
            // Bar hidden: client width is the full width. Bar showing: the client is one bar narrower.
            Assert.Equal(SettingsLayout.LayoutWidth(full, false, dpi), SettingsLayout.LayoutWidth(full - bar, true, dpi));
        }
    }

    [Fact]
    public void PageHeightDoesNotChangeWhenTheScrollBarAppears()
    {
        // A wrapping measure: 7 px per character, so narrower means more lines (like real text).
        static int Wrap(string text, int width) => Math.Max(1, (int)Math.Ceiling(text.Length * 7.0 / Math.Max(1, width))) * 18;
        foreach (int dpi in new[] { 96, 120, 144 })
        {
            int bar = SettingsLayout.Px(SettingsLayout.ScrollBarWidth, dpi);
            int full = SettingsLayout.Px(760 - SettingsLayout.NavWidth, dpi);
            // Nine rows of different lengths, so some wrap onto an extra line once the bar takes its width.
            var rows = Enumerable.Range(0, 9).Select(i => (Func<int, int>)(w => 30 + Wrap(new string('x', 450 + i * 41), w))).ToList();
            PageGeometry Compose(int w) => SettingsLayout.Compose(w, dpi, _ => 30, _ => 20, rows, _ => 18);

            // The 1.1.2 behaviour: laid out for the full width, then shown with a bar that makes the page narrower.
            // Rows were measured too short, so the scroll range ended above the real content (and text ran under the bar).
            int staleTotal = Compose(full).Total;
            int realTotal = Compose(full - bar).Total;
            Assert.True(staleTotal < realTotal, "model must show the 1.1.2 failure: stale layout is shorter than the real one");

            // 1.1.3: laid out for the width with the bar, whatever the bar is doing now.
            int shown = Compose(SettingsLayout.LayoutWidth(full - bar, true, dpi)).Total;
            int hidden = Compose(SettingsLayout.LayoutWidth(full, false, dpi)).Total;
            Assert.Equal(realTotal, shown);
            Assert.Equal(shown, hidden);
        }
    }

    [Fact]
    public void LayoutGate_RemembersARequestThatArrivesWhileAPassIsRunning()
    {
        var g = new LayoutGate();
        Assert.False(g.TryEnter());
        Assert.False(g.Pending);               // before the page is built a request is simply refused
        g.MarkBuilt();
        Assert.True(g.TryEnter());
        Assert.False(g.TryEnter());
        Assert.True(g.Pending);                 // 1.1.2 dropped this one
        Assert.True(g.TakePending());
        Assert.False(g.TakePending());
        g.Exit();
        Assert.True(g.TryEnter());
        Assert.False(g.Pending);
        g.Exit();
    }

    [Fact]
    public void PageArrange_UsesTheBarProofWidthAndRepeatsWhenTheWidthMoved()
    {
        var form = Src("SettingsForm.cs");
        var arrange = Body(form, "private void Arrange()");
        Assert.Contains("SettingsLayout.LayoutWidth(ClientSize.Width, VerticalScroll.Visible", arrange);
        Assert.Contains("_gate.TakePending()", arrange);
        Assert.Contains("pass < 3", arrange);
        Assert.Contains("AutoScrollMinSize = new Size(0, g.Total)", Body(form, "private void ApplyGeometry(int width)"));
    }
}
