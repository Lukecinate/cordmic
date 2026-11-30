using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using CordMic.Core;

namespace CordMic.Tests;

/// <summary>
/// Protocol v2 / audit follow-up: endpoint-bound peer lock and pairing, authenticated sessions, version-1 rejection,
/// arrival-interface binding, phone adapter classification and the installer hardening.
/// </summary>
public class ProtocolV2SecurityTests
{
    private static byte[] Audio(uint seq) =>
        Protocol.Encode(Protocol.TAudio, seq, Receiver.NowUs(), new byte[480], 240, Protocol.MakeFlags());

    private static Socket Client(string ip)
    {
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s.Bind(new IPEndPoint(IPAddress.Parse(ip), 0));
        s.ReceiveTimeout = 1500;
        return s;
    }

    private static bool WaitFor(Func<bool> cond, int ms = 1500)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { if (cond()) return true; Thread.Sleep(10); }
        return cond();
    }

    private static SourcePolicy Tether(byte[]? key = null) =>
        new(new[] { Ipv4Subnet.From(IPAddress.Parse("127.0.0.1"), 29) }, key, trustLoopback: false);

    /// <summary>Runs the v2 handshake from <paramref name="phone"/>; returns the session keys.</summary>
    private static SessionKeys Pair(Socket phone, IPEndPoint to, byte[] key)
    {
        var buf = new byte[512];
        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        phone.SendTo(Audio(1), to);
        byte[]? nc = null;
        while (nc is null)
        {
            int n = phone.ReceiveFrom(buf, ref from);
            if (Protocol.TryDecode(buf.AsSpan(0, n), out var h, out _) && h.Type == Protocol.TPairChallenge)
                nc = buf.AsSpan(Protocol.HeaderSize, Pairing.NonceSize).ToArray();
        }
        var np = Pairing.NewNonce();
        var proof = new byte[Pairing.ProofSize];
        Pairing.WriteProof(key, nc, np, proof);
        phone.SendTo(Protocol.Encode(Protocol.TPairProof, 1, 0, proof), to);
        while (true)
        {
            int n = phone.ReceiveFrom(buf, ref from);
            if (Protocol.TryDecode(buf.AsSpan(0, n), out var h, out _) && h.Type == Protocol.TPairConfirm)
            {
                Assert.True(Pairing.VerifyConfirm(key, nc, np, buf.AsSpan(Protocol.HeaderSize, n - Protocol.HeaderSize)));
                return Pairing.DeriveSession(key, nc, np);
            }
        }
    }

    // ------------------------------------------------------------------ confirmed finding: same-IP sender

    [Fact]
    public void NoPairing_SameIpSibling_CannotInjectTakeOverOrDisconnect()
    {
        using var rx = new Receiver(0, "0.0.0.0", 10, pingInterval: 0.1, peerTimeout: 5) { Policy = Tether() };
        rx.Start();
        var to = new IPEndPoint(IPAddress.Loopback, rx.Port);
        using var phone = Client("127.0.0.2");
        using var sibling = Client("127.0.0.2"); // another program on the phone's address, different port
        phone.SendTo(Audio(1), to);
        Assert.True(WaitFor(() => rx.Peer is not null));
        var phoneEp = (IPEndPoint)phone.LocalEndPoint!;
        Assert.Equal(phoneEp.Port, rx.Peer!.Port);
        for (uint i = 0; i < 20; i++) sibling.SendTo(Audio(100 + i), to);
        sibling.SendTo(Protocol.Encode(Protocol.TDiscover, 2, 0), to);
        var pong = new byte[Protocol.HeaderSize + 64];
        Protocol.WriteHeader(pong, Protocol.TPong, 1, Receiver.NowUs());
        int used = LinkControl.WritePong(pong.AsSpan(Protocol.HeaderSize), true, true, true, false, true, 24, "evil");
        sibling.SendTo(pong.AsSpan(0, Protocol.HeaderSize + used).ToArray(), to);
        sibling.SendTo(Protocol.Encode(Protocol.TBye, 3, 0), to);
        Thread.Sleep(250);
        Assert.NotNull(rx.Peer);
        Assert.Equal(phoneEp.Port, rx.Peer!.Port);
        Assert.Equal(1, rx.Snapshot().Received);
        Assert.False(rx.Phone.Known && rx.Phone.Name == "evil");
        phone.SendTo(Protocol.Encode(Protocol.TBye, 4, 0), to);
        Assert.True(WaitFor(() => rx.Peer is null));
    }

    // ------------------------------------------------------------------ authenticated session

    [Fact]
    public void Paired_Session_TagsEveryPacket_AndRejectsSiblingsForgeriesAndReplays()
    {
        var key = Pairing.DeriveKey(Pairing.NewCode());
        using var rx = new Receiver(0, "0.0.0.0", 10, pingInterval: 0.1, peerTimeout: 5) { Policy = Tether(key) };
        rx.Start();
        var to = new IPEndPoint(IPAddress.Loopback, rx.Port);
        using var phone = Client("127.0.0.2");
        var keys = Pair(phone, to, key);
        Assert.True(WaitFor(() => rx.Peer is not null && rx.PeerAuthenticated));

        for (uint i = 10; i < 20; i++) phone.SendTo(PacketAuth.Signed(keys.PhoneToPc, Audio(i)), to);
        Assert.True(WaitFor(() => rx.Snapshot().Received == 10));

        // PING from the PC carries the PC → phone tag.
        var buf = new byte[512];
        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        bool pingOk = false;
        for (int i = 0; i < 10 && !pingOk; i++)
        {
            int n = phone.ReceiveFrom(buf, ref from);
            if (n > Protocol.HeaderSize + PacketAuth.TagSize && buf[3] == Protocol.TPing)
                pingOk = PacketAuth.Verify(keys.PcToPhone, buf.AsSpan(0, n)) && !PacketAuth.Verify(keys.PhoneToPc, buf.AsSpan(0, n));
        }
        Assert.True(pingOk);

        using var sibling = Client("127.0.0.2");
        var wrong = Pairing.DeriveSession(Pairing.DeriveKey(Pairing.NewCode()), Pairing.NewNonce(), Pairing.NewNonce());
        for (uint i = 20; i < 30; i++)
        {
            sibling.SendTo(Audio(i), to);                                          // untagged
            sibling.SendTo(PacketAuth.Signed(wrong.PhoneToPc, Audio(i)), to);       // wrong key
            sibling.SendTo(PacketAuth.Signed(keys.PhoneToPc, Audio(i)), to);        // right key, wrong endpoint
            phone.SendTo(PacketAuth.Signed(wrong.PhoneToPc, Audio(i)), to);         // forged tag from the phone's endpoint
            phone.SendTo(PacketAuth.Signed(keys.PcToPhone, Audio(i)), to);          // reflected direction key
        }
        sibling.SendTo(PacketAuth.Signed(keys.PhoneToPc, Protocol.Encode(Protocol.TBye, 1, 0)), to);
        phone.SendTo(Protocol.Encode(Protocol.TBye, 1, 0), to);                     // untagged BYE
        Thread.Sleep(250);
        Assert.Equal(10, rx.Snapshot().Received);
        Assert.NotNull(rx.Peer);

        // An old authenticated packet far behind the newest one is a replay.
        for (uint i = 600; i < 605; i++) phone.SendTo(PacketAuth.Signed(keys.PhoneToPc, Audio(i)), to);
        Assert.True(WaitFor(() => rx.Snapshot().Received == 15));
        phone.SendTo(PacketAuth.Signed(keys.PhoneToPc, Audio(12)), to);
        Thread.Sleep(150);
        Assert.Equal(15, rx.Snapshot().Received);

        phone.SendTo(PacketAuth.Signed(keys.PhoneToPc, Protocol.Encode(Protocol.TBye, 2, 0)), to);
        Assert.True(WaitFor(() => rx.Peer is null));
    }

    [Fact]
    public void Paired_SiblingOnSameIp_IsChallengedButNeverAdmitted()
    {
        var key = Pairing.DeriveKey(Pairing.NewCode());
        using var rx = new Receiver(0, "0.0.0.0", 10, pingInterval: 0.1, peerTimeout: 5) { Policy = Tether(key) };
        rx.Start();
        var to = new IPEndPoint(IPAddress.Loopback, rx.Port);
        using var phone = Client("127.0.0.2");
        var keys = Pair(phone, to, key);
        phone.SendTo(PacketAuth.Signed(keys.PhoneToPc, Audio(5)), to);
        Assert.True(WaitFor(() => rx.Snapshot().Received == 1));
        var phonePort = ((IPEndPoint)phone.LocalEndPoint!).Port;
        // The old (0.6.1–1.1.1) receiver admitted any port on a paired address; now the sibling gets nothing.
        using var sibling = Client("127.0.0.2");
        for (uint i = 0; i < 20; i++) sibling.SendTo(Audio(50 + i), to);
        Thread.Sleep(200);
        Assert.Equal(phonePort, rx.Peer!.Port);
        Assert.Equal(1, rx.Snapshot().Received);
    }

    // ------------------------------------------------------------------ old peers fail clearly

    [Fact]
    public void Version1Packets_AreIgnored_AndReportedAsAnOldPhone()
    {
        using var rx = new Receiver(0, "0.0.0.0", 10, pingInterval: 0.1) { Policy = Tether() };
        rx.Start();
        var to = new IPEndPoint(IPAddress.Loopback, rx.Port);
        using var old = Client("127.0.0.2");
        var pkt = Audio(1); pkt[2] = Protocol.LegacyVersion;
        var lines = new List<string>();
        rx.Log = l => { lock (lines) lines.Add(l); };
        old.SendTo(pkt, to);
        Assert.True(WaitFor(() => rx.RecentLegacyPeer is not null));
        Assert.Null(rx.Peer);
        Assert.Equal(0, rx.Snapshot().Received);
        lock (lines) Assert.Contains(lines, l => l.Contains("protocol version 1") && l.Contains("Update CordMic on the phone"));
    }

    // ------------------------------------------------------------------ arrival interface binding

    [Fact]
    public void TrustedLink_RequiresTheArrivalInterface()
    {
        var sn = Ipv4Subnet.From(IPAddress.Parse("192.168.42.129"), 24);
        var p = new SourcePolicy(new[] { new TrustedLink(sn, 12) }, trustLoopback: false);
        Assert.True(p.IsTrustedNetwork(IPAddress.Parse("192.168.42.5"), 12));
        Assert.False(p.IsTrustedNetwork(IPAddress.Parse("192.168.42.5"), 7));   // forged source on another adapter
        Assert.False(p.IsTrustedNetwork(IPAddress.Parse("192.168.42.5"), -1));  // unknown arrival interface
        Assert.False(p.IsTrustedNetwork(IPAddress.Parse("10.0.0.5"), 12));
        var any = new SourcePolicy(new[] { sn }, trustLoopback: false);           // unbound (tests/tools)
        Assert.True(any.IsTrustedNetwork(IPAddress.Parse("192.168.42.5"), 7));
    }

    [Fact]
    public void Receiver_ChecksTheArrivalInterface()
    {
        int lo;
        try { lo = NetworkInterface.LoopbackInterfaceIndex; } catch (NetworkInformationException) { return; }
        var sn = Ipv4Subnet.From(IPAddress.Parse("127.0.0.1"), 29);
        using var rx = new Receiver(0, "0.0.0.0", 10, pingInterval: 0.1)
        {
            Policy = new SourcePolicy(new[] { new TrustedLink(sn, lo + 1000) }, trustLoopback: false),
        };
        rx.Start();
        var to = new IPEndPoint(IPAddress.Loopback, rx.Port);
        using var c = Client("127.0.0.2");
        c.SendTo(Audio(1), to);
        Assert.True(WaitFor(() => rx.RecentUntrustedSource is not null));
        Assert.Null(rx.Peer);
        rx.Policy = new SourcePolicy(new[] { new TrustedLink(sn, lo) }, trustLoopback: false);
        c.SendTo(Audio(2), to);
        Assert.True(WaitFor(() => rx.Peer is not null));
    }

    // ------------------------------------------------------------------ phone adapter classification

    [Theory]
    [InlineData(@"USB\VID_04E8&PID_6864&MI_00\6&1A2B3C4D&0&0000", TetherAdapterKind.Phone)]       // Samsung
    [InlineData(@"USB\VID_18D1&PID_4EE4&MI_00\7&2B&0&0000", TetherAdapterKind.Phone)]             // Pixel
    [InlineData(@"usb\vid_2717&pid_ff88&mi_00\x", TetherAdapterKind.Phone)]                       // Xiaomi, lower case
    [InlineData(@"USB\VID_0BDA&PID_8156\000001", TetherAdapterKind.NotPhone)]                     // Realtek 2.5G in NCM mode
    [InlineData(@"USB\VID_0B95&PID_1790\00000", TetherAdapterKind.NotPhone)]                      // ASIX
    [InlineData(@"USB\VID_1D6B&PID_0104&MI_00\x", TetherAdapterKind.NotPhone)]                    // Raspberry Pi gadget
    [InlineData(@"PCI\VEN_8086&DEV_15F3\3&11583659&0&E0", TetherAdapterKind.NotPhone)]
    [InlineData(@"USB\VID_1234&PID_5678&MI_00\x", TetherAdapterKind.Unverified)]
    [InlineData(null, TetherAdapterKind.Unverified)]
    public void AdapterClassification(string? pnp, TetherAdapterKind want) => Assert.Equal(want, PhoneAdapterRules.Classify(pnp));

    [Fact]
    public void AdapterClassification_AdminListAddsPhones()
    {
        var extra = PhoneAdapterRules.ParseExtraVendors("# my phone\n1234\n0xABCD  # tablet\nnot-hex\n");
        Assert.Equal(new ushort[] { 0x1234, 0xABCD }, extra);
        Assert.Equal(TetherAdapterKind.Phone, PhoneAdapterRules.Classify(@"USB\VID_1234&PID_5678&MI_00\x", extra));
    }

    [Fact]
    public void AdapterVendorLists_MatchTheSystemTaskScript()
    {
        var ps = File.ReadAllText(Path.Combine(PodcastChainTests.RepoRoot(), "windows-app/installer/tools/set-tether-metric.ps1"));
        static HashSet<ushort> List(string ps, string name)
        {
            var m = Regex.Match(ps, @"\$" + name + @"\s*=\s*@\(([^)]*)\)");
            Assert.True(m.Success, name);
            return Regex.Matches(m.Groups[1].Value, "'([0-9A-F]{4})'").Select(x => Convert.ToUInt16(x.Groups[1].Value, 16)).ToHashSet();
        }
        Assert.True(List(ps, "phoneVids").SetEquals(PhoneAdapterRules.PhoneVendors));
        Assert.True(List(ps, "netVids").SetEquals(PhoneAdapterRules.NetworkVendors));
    }

    // ------------------------------------------------------------------ installer hardening (Windows-only scripts)

    [Fact]
    public void Installer_SystemTaskRunsALockedCopy_AndRulesAreNarrow()
    {
        var root = PodcastChainTests.RepoRoot();
        var setup = File.ReadAllText(Path.Combine(root, "windows-app/installer/tools/cordmic-setup.ps1"));
        Assert.Contains("$binDir", setup);
        Assert.Contains("Join-Path $binDir 'set-tether-metric.ps1'", setup);
        Assert.DoesNotContain("$script = Join-Path $InstallDir 'set-tether-metric.ps1'", setup);
        Assert.Contains("Protect-CordMicDir", setup);
        var nsi = File.ReadAllText(Path.Combine(root, "windows-app/installer/cordmic.nsi"));
        Assert.DoesNotContain("remoteip=localsubnet", nsi);
        Assert.Contains("remoteip=127.0.0.1", nsi);
        Assert.Contains("icacls.exe\" \"$INSTDIR\" /inheritance:r", nsi);
        var task = File.ReadAllText(Path.Combine(root, "windows-app/installer/tools/set-tether-metric.ps1"));
        Assert.Contains("-InterfaceAlias", task);
        Assert.Contains("Get-CordMicAdapterKind", task);
    }
}
