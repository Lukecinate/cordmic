using CordMic.Core;

/// <summary>
/// 1.1.3: no Settings page may say the same thing twice. The 1.1.2 Connection page repeated the USB tethering
/// instructions and showed "Connect the phone with USB tethering first" twice (once in lower case).
/// </summary>
public class SettingsTextGuardTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("id")]
    public void NoPageRepeatsItselfInAnyState(string lang)
    {
        var old = L.Current;
        try
        {
            L.Set(lang);
            var problems = new List<string>();
            foreach (var page in SettingsCatalog.Pages)
                foreach (var v in SettingsTextModel.Variants(page))
                    foreach (var d in TextDuplicates.Find(v.Texts))
                        problems.Add($"[{lang}] {page}: \"{d.First}\" ~ \"{d.Second}\" ({d.Why}) in state {v.Name}");
            Assert.True(problems.Count == 0, string.Join("\n", problems.GroupBy(p => p[..p.IndexOf(" in state ", StringComparison.Ordinal)]).Select(g => g.First())));
        }
        finally { L.Set(old); }
    }

    // ---- the detector itself: the exact 1.1.2 mistakes must be caught, ordinary neighbours must not ----------------------

    [Fact]
    public void Detector_FlagsTheDuplicatesShippedIn112()
    {
        // Phone data: the state line and the detail were the same sentence, once capitalised and once not.
        Assert.Single(TextDuplicates.Find(new[] { "Connect the phone with USB tethering first", "connect the phone with USB tethering first" }));
        // Phone: the help line repeated the cable instruction that the status detail already gave.
        var cable = TextDuplicates.Find(new[]
        {
            "Connect the phone with a USB data cable, then turn on USB tethering on the phone.",
            "Connect the phone with a USB data cable and turn on USB tethering. CordMic finds it on its own and only reads the connection.",
        });
        Assert.Single(cable);
        // USB status and USB connection showed the same help paragraph.
        const string help = "Until a hardware gate is decided, Automatic uses USB tethering only, like 0.7.2. USB is experimental and off by default.";
        Assert.Single(TextDuplicates.Find(new[] { help, "x", help }));
        // A toggle label repeated as the status line above it.
        Assert.Single(TextDuplicates.Find(new[] { "Turn off the USB engine", "Turn off the USB engine" }));
        // A page title repeated by the card title below it (Indonesian 1.1.2).
        Assert.Single(TextDuplicates.Find(new[] { "Pembaruan", "Pembaruan" }));
    }

    [Fact]
    public void Detector_IgnoresCaseSpacingAndPunctuation_ButNotDifferentSentences()
    {
        Assert.Single(TextDuplicates.Find(new[] { "Plug in the cable.", "  PLUG   IN the cable " }));
        Assert.Empty(TextDuplicates.Find(new[] { "Phone", "Phone data" }));
        Assert.Empty(TextDuplicates.Find(new[] { "Noise reduction", "Removes steady hum and hiss, keeps your voice natural." }));
        Assert.Empty(TextDuplicates.Find(new[] { "Update now", "CordMic 1.1.3 is available." }));
        // List numbers do not make two different steps look alike or the same step look different.
        Assert.Empty(TextDuplicates.Find(new[] { "1. Use a USB data cable plugged straight into the PC.", "2. Unlock the phone and keep it unlocked." }));
        Assert.Single(TextDuplicates.Find(new[] { "Steps:\n1. Unlock the phone and keep it unlocked while you switch.", "Unlock the phone and keep it unlocked while you switch." }));
        Assert.Empty(TextDuplicates.Find(new string?[] { null, "", "  " }));
    }

    [Fact]
    public void TextModel_CoversEveryCatalogStringAndEveryLiveState()
    {
        var old = L.Current;
        try
        {
            L.Set(L.English);
            foreach (var page in SettingsCatalog.Pages)
            {
                var vars = SettingsTextModel.Variants(page);
                var baseline = vars[0].Texts;
                foreach (var it in SettingsCatalog.Items(page))
                {
                    Assert.Contains(L.T(it.LabelKey), baseline);
                    if (it.HelpKey is not null) Assert.Contains(L.T(it.HelpKey), baseline);
                }
                Assert.Contains(L.T(SettingsCatalog.TitleKey(page)), baseline);
            }
            // The Connection page has a variant for every phone link state, phone-data state and USB engine state.
            var conn = SettingsTextModel.Variants(SettingsPage.Connection).Select(v => v.Name).ToList();
            foreach (var link in Enum.GetValues<TetherLink>().Where(l => l != TetherLink.Ready)) Assert.Contains($"phone: {link}", conn);
            Assert.Contains(conn, n => n.StartsWith("phoneData: adapter=False", StringComparison.Ordinal));
            Assert.Contains(conn, n => n.StartsWith("phoneData: adapter=True read=True blocked=False gap=DnsNotLoopback", StringComparison.Ordinal));
            Assert.Equal(3, conn.Count(n => n.StartsWith("usbStatus:", StringComparison.Ordinal)));
            Assert.True(SettingsTextModel.Variants(SettingsPage.Updates).Count > 15);
        }
        finally { L.Set(old); }
    }

    [Fact]
    public void PhoneData_NeverShowsTheSameSentenceTwice_AndStartsWithACapital()
    {
        foreach (var lang in new[] { L.English, L.Indonesian })
        {
            var old = L.Current;
            try
            {
                L.Set(lang);
                foreach (var gap in Enum.GetValues<MicOnlyGap>())
                    foreach (var (a, r, b) in new[] { (false, false, false), (true, false, false), (true, true, true), (true, true, false) })
                    {
                        var (l1, l2) = SettingsRowText.PhoneData(a, r, b, gap);
                        Assert.False(string.IsNullOrWhiteSpace(l1));
                        Assert.True(char.IsUpper(l1[0]), $"[{lang}] line 1 should start with a capital: {l1}");
                        if (l2 is not null)
                        {
                            Assert.NotEqual(TextDuplicates.Normalize(l1), TextDuplicates.Normalize(l2));
                            Assert.True(char.IsUpper(l2[0]), $"[{lang}] line 2 should start with a capital: {l2}");
                        }
                        if (!a) Assert.Null(l2); // nothing to add when no phone is connected
                    }
            }
            finally { L.Set(old); }
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("id")]
    public void SettingsText_HasNoInternalJargonOrOldVersionNumbers(string lang)
    {
        // Words from the hardware checklist and "like 0.7.2" mean nothing to a user and age badly.
        var jargon = new System.Text.RegularExpressions.Regex(@"G-M\d|hardware gate|gerbang perangkat keras|\b0\.\d+\.\d+\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var old = L.Current;
        try
        {
            L.Set(lang);
            foreach (var page in SettingsCatalog.Pages)
                foreach (var v in SettingsTextModel.Variants(page))
                    foreach (var t in v.Texts)
                        Assert.False(jargon.IsMatch(t), $"[{lang}] {page}: internal wording in \"{t}\"");
        }
        finally { L.Set(old); }
    }
}
