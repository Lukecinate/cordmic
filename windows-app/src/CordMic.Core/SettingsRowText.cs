namespace CordMic.Core;

/// <summary>
/// 1.1.3: the words of the Settings rows whose text depends on live state, kept here (not in the WinForms rows) so the
/// tests can walk every state and check that no two lines on a page say the same thing.
/// </summary>
public static class SettingsRowText
{
    /// <summary>
    /// Phone data row: a short state line and an optional detail line. Without a phone adapter there is only the
    /// state line; the detail never repeats it (1.1.2 showed "Connect the phone with USB tethering first" twice).
    /// </summary>
    public static (string Line1, string? Line2) PhoneData(bool hasTetherAdapter, bool micOnlyHasAdapter, bool blocked, MicOnlyGap gap)
    {
        if (!hasTetherAdapter) return (L.T("menu.fixRoute.off"), null);
        if (!micOnlyHasAdapter) return (L.T("set.phoneData.checking"), L.T("status.dataUnknown.detail"));
        if (blocked) return (L.T("set.phoneData.blocked"), L.T("status.dataBlocked.detail"));
        var key = MicOnlySnapshot.GapKey(gap);
        string item = string.IsNullOrEmpty(key) ? L.T("status.dataFail.ignoreDefault") : L.T(key);
        return (L.T("set.phoneData.notBlocked"), L.T("status.dataNotBlocked.detail", item));
    }

    /// <summary>USB status row, one line: what the USB engine is doing. The long explanation sits once, under "USB connection".</summary>
    public static string UsbStatus(bool engineOff, bool experimentalEnabled) =>
        engineOff ? L.T("set.usbStatus.off")
        : !experimentalEnabled ? L.T("set.usbStatus.standby")
        : L.T("set.usbStatus.on");

    /// <summary>
    /// Phone row for a link state that is not "ready": the state, one sentence, and the long guidance when there is any.
    /// The static help under the row no longer repeats the cable sentence.
    /// </summary>
    public static (string Title, string Detail, string? Guidance) PhoneLink(TetherLink link, int problemCode = 0)
    {
        var (title, detail, _) = TetherDiagnosis.Keys(link);
        string? help = TetherDiagnosis.HelpKey(link) is { } hk ? L.T(hk) : null;
        if (link == TetherLink.DriverProblem) help = L.T("status.tether.steps") + "\n\n" + help;
        return (L.T(title), L.T(detail, problemCode), help);
    }
}
