using System.Globalization;
using System.Text.RegularExpressions;

namespace CordMic.Core;

/// <summary>What a network adapter whose name looks like USB tethering (RNDIS / NCM) really is.</summary>
public enum TetherAdapterKind
{
    /// <summary>A USB function whose vendor ID belongs to a phone maker (or one an administrator listed).</summary>
    Phone,
    /// <summary>USB, but the vendor is unknown or could not be read: used with narrow trust and no route changes.</summary>
    Unverified,
    /// <summary>Not a phone: a USB Ethernet adapter, dock or board using the same in-box driver, or not on USB at all.</summary>
    NotPhone,
}

/// <summary>
/// The adapter name alone (UsbNcm, Remote NDIS, ...) cannot tell a phone from a USB Ethernet adapter or dock that uses
/// the same in-box Windows driver (audit follow-up, protocol v2). The USB vendor ID in the adapter's PnP device ID
/// (<c>USB\VID_04E8&amp;PID_6864&amp;MI_00\...</c>) can: phone makers and phone chipset vendors are recognised, network
/// chip and dock vendors are rejected. Anything else is <see cref="TetherAdapterKind.Unverified"/>: the app still
/// listens to the phone's address on that adapter only, and the SYSTEM task does not touch its routes, DNS or network
/// category. An administrator can mark more vendors as phones, one hex VID per line, in
/// <c>%ProgramData%\CordMic\phone-usb-vids.txt</c> (the folder is writable by administrators only).
/// set-tether-metric.ps1 uses the same lists; a test keeps them equal.
/// </summary>
public static class PhoneAdapterRules
{
    /// <summary>USB vendor IDs of phone makers and phone chipset vendors (Android tethering uses the maker's VID).</summary>
    public static readonly IReadOnlySet<ushort> PhoneVendors = new HashSet<ushort>
    {
        0x18D1, // Google (Pixel, AOSP default)
        0x04E8, // Samsung
        0x2717, // Xiaomi / Redmi / POCO
        0x22D9, // OPPO / realme / OnePlus (newer)
        0x2A70, // OnePlus
        0x2D95, // vivo / iQOO
        0x12D1, // Huawei
        0x339B, // Honor
        0x22B8, // Motorola
        0x1004, // LG
        0x0FCE, // Sony (Xperia)
        0x0B05, // ASUS
        0x2E04, // HMD (Nokia phones)
        0x0BB4, // HTC
        0x19D2, // ZTE / nubia
        0x0E8D, // MediaTek (many Tecno, Infinix, itel and other MediaTek phones)
        0x05C6, // Qualcomm reference designs
        0x1782, // Unisoc / Spreadtrum
        0x2A45, // Meizu
        0x1BBB, // TCL / Alcatel
        0x0482, // Kyocera
        0x04DD, // Sharp
        0x2AE5, // Fairphone
        0x1EBF, // Coolpad
        0x109B, // Hisense
    };

    /// <summary>USB vendor IDs of network-chip, adapter and dock makers. Their RNDIS/NCM adapters are never the phone.</summary>
    public static readonly IReadOnlySet<ushort> NetworkVendors = new HashSet<ushort>
    {
        0x0BDA, // Realtek (RTL8152/8153/8156 adapters and most docks, also in NCM mode)
        0x0B95, // ASIX
        0x0424, // Microchip / SMSC
        0x0A46, // Davicom
        0x067B, // Prolific
        0x9710, // MosChip
        0x05AC, // Apple USB Ethernet
        0x050D, // Belkin
        0x13B1, // Linksys
        0x2001, // D-Link
        0x2357, // TP-Link
        0x0846, // NETGEAR
        0x17EF, // Lenovo docks and adapters
        0x413C, // Dell docks
        0x03F0, // HP docks
        0x045E, // Microsoft Surface adapters and docks
        0x8087, // Intel
        0x1D6B, // Linux Foundation (Raspberry Pi and other USB gadget boards)
        0x0525, // Netchip / PLX (Linux g_ether default)
    };

    private static readonly Regex UsbVid = new(@"^USB\\VID_([0-9A-F]{4})&", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex OtherBus = new(@"^(PCI|ROOT|ACPI|SWD|BTH|HTREE|VMBUS)\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>USB vendor ID from a PnP device instance ID, or null.</summary>
    public static ushort? VendorId(string? pnpDeviceId)
    {
        var m = UsbVid.Match(pnpDeviceId ?? "");
        return m.Success ? ushort.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null;
    }

    public static TetherAdapterKind Classify(string? pnpDeviceId, IEnumerable<ushort>? extraPhoneVendors = null)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId)) return TetherAdapterKind.Unverified;
        if (OtherBus.IsMatch(pnpDeviceId)) return TetherAdapterKind.NotPhone;
        if (VendorId(pnpDeviceId) is not { } vid) return TetherAdapterKind.Unverified;
        if (extraPhoneVendors is not null && extraPhoneVendors.Contains(vid)) return TetherAdapterKind.Phone;
        if (NetworkVendors.Contains(vid)) return TetherAdapterKind.NotPhone;
        return PhoneVendors.Contains(vid) ? TetherAdapterKind.Phone : TetherAdapterKind.Unverified;
    }

    /// <summary>Parses phone-usb-vids.txt: one hex VID per line ("04E8", "0x04e8"); '#' starts a comment.</summary>
    public static IReadOnlyList<ushort> ParseExtraVendors(string? text)
    {
        var list = new List<ushort>();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) line = line[2..];
            if (line.Length is > 0 and <= 4 && ushort.TryParse(line, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) list.Add(v);
        }
        return list;
    }
}
