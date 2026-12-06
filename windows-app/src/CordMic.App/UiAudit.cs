using CordMic.Core;

namespace CordMic.App;

/// <summary>
/// 1.1.3: checks run by <c>CordMic.exe --self-test-ui</c> on each Settings page after it is built, on the real
/// controls: every control forwards the wheel to the page, no two visible texts repeat each other (case and punctuation
/// ignored), no text is cut off, nothing sticks out to the right, and the scroll range reaches the last control.
/// A finding fails the self-test with the page, the control and the text, so a new row cannot ship broken.
/// </summary>
internal static class UiAudit
{
    public static List<string> Check(string where, ScrollableControl page, WheelRouter router)
    {
        var problems = new List<string>();
        var all = new List<Control>();
        Walk(page, all);

        // 1. Wheel: every control in the page, at any depth, forwards the wheel.
        foreach (var c in all)
            if (!router.IsHooked(c)) problems.Add($"{where}: {c.GetType().Name} does not forward the mouse wheel to the page");

        // 2. Repeated text among everything the user can see at once.
        var texts = new List<string>();
        foreach (var c in all)
        {
            if (!ShownToUser(c, page)) continue;
            string? t = c switch
            {
                ComboBox cb => cb.Text,
                Label or Button or CheckBox or RadioButton => c.Text,
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(t)) texts.Add(t);
        }
        foreach (var d in TextDuplicates.Find(texts))
            problems.Add($"{where}: repeated text \"{Short(d.First)}\" ~ \"{Short(d.Second)}\" ({d.Why})");

        // 3. Cut-off text and anything outside its row or the page.
        int pageW = page.ClientSize.Width;
        foreach (var c in all)
        {
            if (!ShownToUser(c, page)) continue;
            if (c is Label l && !string.IsNullOrEmpty(l.Text) && l.Parent is not null)
            {
                int need = Row.Measure(l, l.Width) - 2;
                if (need > l.Height + 1) problems.Add($"{where}: text cut off (needs {need}px, has {l.Height}px): \"{Short(l.Text)}\"");
            }
            else if (c is Button b && !string.IsNullOrEmpty(b.Text))
            {
                int tw = TextRenderer.MeasureText(b.Text, b.Font).Width;
                if (tw > b.Width) problems.Add($"{where}: button text cut off: \"{Short(b.Text)}\"");
            }
            if (c.Parent is Row row && c.Right > row.Width + 1) problems.Add($"{where}: {c.GetType().Name} sticks out of its row by {c.Right - row.Width}px");
            if (c is Row r && r.Right > pageW + 1) problems.Add($"{where}: a row sticks out of the page by {r.Right - pageW}px");
        }

        // 4. The scroll range reaches the last control.
        int oy = page.AutoScrollPosition.Y;
        int bottom = page.Controls.Cast<Control>().Where(c => c.Visible).Select(c => c.Bottom - oy).DefaultIfEmpty(0).Max();
        if (page.AutoScrollMinSize.Height < bottom) problems.Add($"{where}: scroll range {page.AutoScrollMinSize.Height}px ends above the last control ({bottom}px)");
        return problems;
    }

    private static void Walk(Control root, List<Control> into)
    {
        foreach (Control c in root.Controls) { into.Add(c); Walk(c, into); }
    }

    /// <summary>True when the control and all its parents up to the page are visible (a hidden row shows nothing).</summary>
    private static bool ShownToUser(Control c, Control page)
    {
        for (Control? p = c; p is not null && p != page; p = p.Parent)
            if (!p.Visible) return false;
        return true;
    }

    private static string Short(string s) => s.Length <= 60 ? s.Replace('\n', ' ') : s[..57].Replace('\n', ' ') + "...";
}
