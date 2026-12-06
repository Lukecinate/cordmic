using CordMic.Core.Updates;

namespace CordMic.Core;

/// <summary>One combination of row states that can be on screen together, as the list of every visible string.</summary>
public sealed record PageTextVariant(string Name, IReadOnlyList<string> Texts);

/// <summary>
/// 1.1.3: every visible string of a Settings page in the current language, for each combination of live row states
/// (phone link states, phone-data states, USB engine states, update phases, each choice's selected option). The
/// tests run <see cref="TextDuplicates"/> over every variant, so a new row or state that repeats its neighbour fails
/// before release. The Windows self-test (<c>--self-test-ui</c>) runs the same check on the controls it really builds.
/// </summary>
public static class SettingsTextModel
{
    public static IReadOnlyList<PageTextVariant> Variants(SettingsPage page)
    {
        var baseline = new List<string>();
        var dynamic = new List<(string Name, string[] Texts)>();
        baseline.Add(L.T(SettingsCatalog.TitleKey(page)));
        baseline.Add(page == SettingsPage.Updates ? L.T(SettingsCatalog.LeadKey(page), "1.1.3") : L.T(SettingsCatalog.LeadKey(page)));
        baseline.Add(L.T("set.keys"));

        foreach (var it in SettingsCatalog.Items(page))
        {
            baseline.Add(L.T(it.LabelKey));
            if (it.HelpKey is not null) baseline.Add(L.T(it.HelpKey));
            switch (it.Kind)
            {
                case SettingKind.Radio:
                case SettingKind.Segmented:
                    foreach (var k in it.OptionKeys ?? Array.Empty<string>()) baseline.Add(L.T(k));
                    foreach (var k in it.OptionHelpKeys ?? Array.Empty<string>()) baseline.Add(L.T(k));
                    break;
                case SettingKind.Choice:
                    foreach (var k in it.OptionKeys ?? Array.Empty<string>()) dynamic.Add(($"{it.Id} = {k}", new[] { L.T(k) }));
                    break;
            }
            switch (it.Id)
            {
                case "phone":
                    foreach (var link in Enum.GetValues<TetherLink>().Where(l => l != TetherLink.Ready))
                    {
                        var (t, d, g) = SettingsRowText.PhoneLink(link, 31);
                        dynamic.Add(($"phone: {link}", g is null ? new[] { t, d } : new[] { t, d, g }));
                    }
                    foreach (var k in L.En.Keys.Where(k => k.StartsWith("status.", StringComparison.Ordinal) && k.EndsWith(".title", StringComparison.Ordinal)))
                    {
                        var dk = k[..^".title".Length] + ".detail";
                        if (L.En.ContainsKey(dk) && !k.StartsWith("status.tether.", StringComparison.Ordinal))
                            dynamic.Add(($"phone: {k}", new[] { L.T(k), L.T(dk, "50005", 12, 0, 10, 0, 0) }));
                    }
                    break;
                case "phoneData":
                    foreach (var gap in Enum.GetValues<MicOnlyGap>())
                        foreach (var (adapter, micAdapter, blocked) in new[] { (false, false, false), (true, false, false), (true, true, true), (true, true, false) })
                        {
                            var (l1, l2) = SettingsRowText.PhoneData(adapter, micAdapter, blocked, gap);
                            dynamic.Add(($"phoneData: adapter={adapter} read={micAdapter} blocked={blocked} gap={gap}", l2 is null ? new[] { l1 } : new[] { l1, l2 }));
                        }
                    break;
                case "usbStatus":
                    foreach (var (off, exp) in new[] { (true, false), (false, false), (false, true) })
                        dynamic.Add(($"usbStatus: off={off} experimental={exp}", new[] { SettingsRowText.UsbStatus(off, exp) }));
                    break;
                case "pairing":
                    baseline.Add(L.T("set.pairing.code", "ABCDE-FGHJK"));
                    baseline.Add(L.T("ui.pair.waiting", "Pixel"));
                    baseline.Add(L.T("ui.pair.new"));
                    break;
                case "usbSetup":
                    dynamic.Add(("usbSetup: installed", new[] { L.T("set.usbSetup.installed", "oem12.inf") }));
                    break;
                case "updateCard":
                    // Card title, the note for both install kinds, and the status line and button of every phase.
                    foreach (var note in new[] { "set.update.noteInstalled", "set.update.notePortable" })
                        foreach (var key in L.En.Keys.Where(k => k.StartsWith("set.update.", StringComparison.Ordinal)
                                     && !k.StartsWith("set.update.step.", StringComparison.Ordinal)
                                     && !k.StartsWith("set.update.note", StringComparison.Ordinal) && !k.EndsWith("Ago", StringComparison.Ordinal)
                                     && k is not ("set.update.card" or "set.update.check" or "set.update.now" or "set.update.install" or "set.update.cancel" or "set.update.retry")))
                            dynamic.Add(($"update: {key} + {note}", new[] { L.T(key, "1.1.3", "1.0", "2.0", "x"), L.T(note), L.T("set.update.check") }));
                    break;
            }
        }
        var result = new List<PageTextVariant> { new("baseline", baseline) };
        // Each dynamic state on top of the baseline, one at a time; independent rows cannot repeat each other through
        // a combination that no single state explains.
        foreach (var (name, texts) in dynamic) result.Add(new(name, baseline.Concat(texts).ToList()));
        return result;
    }
}
