using System.Net;
using System.Net.Sockets;
using CordMic.Core;
using Xunit;

namespace CordMic.Tests;

/// <summary>
/// Regression tests (found in 1.1.1 and 1.1.2) for the mic-gain sync between the PC and the phone: the revision rules (including the
/// simultaneous-edit tie), the wire format both directions with golden bytes shared with the Android tests, a real
/// <see cref="Receiver"/> talking to a fake phone, and the rule for when a control may follow the other device.
/// </summary>
public class GainSyncTests
{
    // ---- golden bytes: the same strings are pinned in android/.../GainSyncTest.kt -----------------------------

    /// <summary>PING payload (after the 20-byte header) for: NC Light, AGC on, clarity on, front focus on, gain -7.5 dB,
    /// control counter 3, gain revision 5 written by the PC, every other field revision 1, no studio, chain on.</summary>
    internal const string GoldenPingPayload = "C5 6F 00 03 C6 01 5C 00 01 01 01 05 01 01 C9 01 B5 FF";

    /// <summary>PONG status (after the 20-byte header) for the device name "Pixel": NC Light, AGC on, AAudio, gain -7.5 dB
    /// (legacy byte 0), gain revision 6 written by the phone, other revisions 1 from the PC, with the gain block.</summary>
    internal const string GoldenPongStatus = "C5 67 00 29 50 69 78 65 6C 00 C6 01 0C 08 01 01 01 06 01 01 C9 01 B5 FF";

    internal static byte[] Hex(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => Convert.ToByte(h, 16)).ToArray();

    private static FieldRev[] Revs(int gainSeq, SyncOrigin gainOrigin)
    {
        var r = new FieldRev[SettingsSync.FieldCount];
        for (int i = 0; i < r.Length; i++) r[i] = new FieldRev(1, SyncOrigin.Pc);
        r[(int)SyncField.Gain] = new FieldRev((byte)gainSeq, gainOrigin);
        return r;
    }

    // ---- revision rules -----------------------------------------------------------------------------------

    [Fact]
    public void SimultaneousEdit_PcWinsOnBothSides()
    {
        var pc = new FieldRev(4, SyncOrigin.Pc);       // PC moved the gain to revision 4
        var phone = new FieldRev(4, SyncOrigin.Phone); // phone moved it too, before it heard revision 4
        Assert.False(SettingsSync.ShouldApply(pc, phone));   // the PC keeps its value
        Assert.True(SettingsSync.ShouldApply(phone, pc));    // the phone takes the PC's value
        // same writer, same sequence: an echo, never applied
        Assert.False(SettingsSync.ShouldApply(pc, pc));
        Assert.False(SettingsSync.ShouldApply(phone, phone));
        // a tie never beats a real step ahead or a zero revision
        Assert.False(SettingsSync.ShouldApply(phone, new FieldRev(0, SyncOrigin.Pc)));
        Assert.False(SettingsSync.ShouldApply(new FieldRev(5, SyncOrigin.Phone), new FieldRev(4, SyncOrigin.Pc)));
    }

    /// <summary>Two peers with the real clocks and rules end up with the same gain after every kind of edit.</summary>
    private sealed class Peer
    {
        public readonly bool IsPc;
        public double Gain;
        public readonly SyncClock Clock = new();
        public Peer(bool isPc, double gain) { IsPc = isPc; Gain = gain; if (isPc) Clock.SeedPcDefaults(); }
        public void Edit(double db) { Gain = VoiceChain.SnapGain(db); Clock.Bump(SyncField.Gain, IsPc ? SyncOrigin.Pc : SyncOrigin.Phone); }
        public (FieldRev rev, double gain) Say() => (Clock[SyncField.Gain], Gain);
        public bool Hear((FieldRev rev, double gain) m)
        {
            if (!SettingsSync.ShouldApply(Clock[SyncField.Gain], m.rev)) return false;
            Gain = VoiceChain.SnapGain(m.gain);
            Clock.ApplyRemote(SyncField.Gain, m.rev);
            return true;
        }
    }

    private static void Exchange(Peer pc, Peer phone, int rounds = 3)
    {
        for (int i = 0; i < rounds; i++) { phone.Hear(pc.Say()); pc.Hear(phone.Say()); }
    }

    [Fact]
    public void BothDirections_InitialSync_Reconnect_AndConcurrentEdits_Converge()
    {
        // initial connect: the phone starts with its saved gain and an empty clock, the PC with its own (seed revision 1)
        var pc = new Peer(true, -3); var phone = new Peer(false, 6);
        Exchange(pc, phone);
        Assert.Equal(-3, phone.Gain); Assert.Equal(-3, pc.Gain);

        // PC -> phone and phone -> PC, negative values included
        pc.Edit(-12.5); Exchange(pc, phone);
        Assert.Equal(-12.5, phone.Gain, 6);
        phone.Edit(7.3); Exchange(pc, phone);
        Assert.Equal(7.3, pc.Gain, 6);

        // no echo loop: after convergence the revisions stop moving
        var before = (pc.Clock[SyncField.Gain], phone.Clock[SyncField.Gain]);
        Exchange(pc, phone, 10);
        Assert.Equal(before, (pc.Clock[SyncField.Gain], phone.Clock[SyncField.Gain]));

        // phone edits before its first PING arrives: both start at revision 1, the PC's value wins on both sides
        var pc2 = new Peer(true, 0); var phone2 = new Peer(false, 0);
        phone2.Edit(9);
        Exchange(pc2, phone2);
        Assert.Equal(0, phone2.Gain); Assert.Equal(0, pc2.Gain);

        // simultaneous edits mid-session
        pc.Edit(2); phone.Edit(-5);
        Exchange(pc, phone);
        Assert.Equal(pc.Gain, phone.Gain);

        // PC restarts (clock back to the seed) while the phone keeps its session: both settle on one value
        var pcRestart = new Peer(true, 1.5);
        Exchange(pcRestart, phone);
        Assert.Equal(pcRestart.Gain, phone.Gain);

        // the 8-bit revision wraps without freezing the sync
        for (int i = 0; i < 300; i++) { pc.Edit(i % 2 == 0 ? 4 : -4); Exchange(pc, phone, 1); Assert.Equal(pc.Gain, phone.Gain); }
        for (int i = 0; i < 300; i++) { phone.Edit(i % 2 == 0 ? 8 : -8); Exchange(pc, phone, 1); Assert.Equal(phone.Gain, pc.Gain); }
    }

    // ---- when a control may follow the other device -----------------------------------------------------------

    [Fact]
    public void Control_FollowsTheOtherDevice_EvenWhileItKeepsFocus_ButNotWhileDraggedOrJustEdited()
    {
        Assert.True(GainFollow.MayFollowHost(dragging: false, nowMs: 10_000, lastUserEditMs: null));   // never touched
        Assert.False(GainFollow.MayFollowHost(dragging: true, nowMs: 10_000, lastUserEditMs: null));   // being dragged
        Assert.False(GainFollow.MayFollowHost(false, 10_000, 9_000));                                  // edited 1 s ago
        Assert.False(GainFollow.MayFollowHost(false, 10_000, 10_000 - GainFollow.HoldAfterEditMs + 1));
        Assert.True(GainFollow.MayFollowHost(false, 10_000, 10_000 - GainFollow.HoldAfterEditMs));     // hold is over
        Assert.True(GainFollow.MayFollowHost(false, 60_000, 9_000));                                   // focused long ago: still follows
        Assert.False(GainFollow.MayFollowHost(true, 60_000, 9_000));
    }

    // ---- wire format --------------------------------------------------------------------------------------

    [Fact]
    public void GoldenPingPayload_IsWhatTheReceiverSendsAndCarriesSignedGain()
    {
        using var rx = new Receiver(0, "127.0.0.1", 10, pingInterval: 0.05);
        rx.NoiseMode = NoiseMode.Light; rx.VoiceClarity = true; rx.FrontFocus = true; rx.FrontFocusAudioRecord = false;
        rx.Agc = true; rx.PodcastVoiceChain = true;
        // revisions: gain 5 written by the PC, everything else 1 (the seed)
        rx.MicGainDb = -7.5;
        for (int i = 0; i < 4; i++) rx.Sync.Bump(SyncField.Gain, SyncOrigin.Pc);
        while (rx.ControlSeq != 3) rx.NotifyLinkControlChanged();
        rx.Start();
        using var phone = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        phone.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        phone.ReceiveTimeout = 500;
        phone.SendTo(Protocol.Encode(Protocol.TAudio, 0, Receiver.NowUs(), new byte[480], 240, 0), new IPEndPoint(IPAddress.Loopback, rx.Port));
        var buf = new byte[1500];
        byte[]? payload = null;
        var until = DateTime.UtcNow.AddSeconds(3);
        while (payload is null && DateTime.UtcNow < until)
        {
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            int n;
            try { n = phone.ReceiveFrom(buf, ref from); } catch (SocketException) { continue; }
            if (Protocol.TryDecode(buf.AsSpan(0, n), out var h, out _) && h.Type == Protocol.TPing)
                payload = buf.AsSpan(Protocol.HeaderSize, n - Protocol.HeaderSize).ToArray();
        }
        Assert.NotNull(payload);
        Assert.Equal(GoldenPingPayload, string.Join(" ", payload!.Select(b => b.ToString("X2"))));

        // and it decodes to the signed gain on the same reader the phone logic mirrors
        Assert.True(LinkControl.TryReadPing(payload, out _, out _, out double gain, out byte seq));
        Assert.Equal(-7.5, gain);
        Assert.Equal(3, seq);
        Assert.Equal(0, payload[2]); // the legacy byte never wraps a negative gain
    }

    [Fact]
    public void GoldenPongStatus_ParsesToTheSignedGainAndPhoneRevision()
    {
        Assert.True(LinkControl.TryReadPong(Hex(GoldenPongStatus), out var phone));
        Assert.Equal("Pixel", phone.Name);
        Assert.Equal(-7.5, phone.GainDb);
        Assert.True(phone.SyncCapable);
        Assert.Equal(new FieldRev(6, SyncOrigin.Phone), phone.SyncRevs![(int)SyncField.Gain]);
        Assert.Equal(new FieldRev(1, SyncOrigin.Pc), phone.SyncRevs[(int)SyncField.Noise]);
    }

    [Fact]
    public void PongWriter_ProducesTheGoldenBytes_AndRoundTripsEveryGain()
    {
        var buf = new byte[64];
        int n = LinkControl.WritePong(buf, true, true, aaudio: true, exclusive: false, lowLatency: false, gainDb: -7.5,
            deviceName: "Pixel", mode: NoiseMode.Light, frontFocus: true, dirCode: 2, micCount: 2, frontFocusAudioRecord: false,
            speechLow: false, sync: Revs(6, SyncOrigin.Phone), voiceClarity: true, writeGainExt: true);
        Assert.True(LinkControl.TryReadPong(buf.AsSpan(0, n), out var round));
        Assert.Equal(-7.5, round.GainDb);
        Assert.Equal(new FieldRev(6, SyncOrigin.Phone), round.SyncRevs![(int)SyncField.Gain]);
        Assert.Equal(Hex(GoldenPongStatus), buf.AsSpan(0, n).ToArray());

        for (int tenth = -240; tenth <= 240; tenth++)
        {
            double db = tenth / 10.0;
            int len = LinkControl.WritePong(buf, true, true, true, false, false, db, "Pixel", sync: Revs(2, SyncOrigin.Phone), writeGainExt: true);
            Assert.True(LinkControl.TryReadPong(buf.AsSpan(0, len), out var p));
            Assert.Equal(db, p.GainDb, 6);
            var ping = new byte[LinkControl.Size + SettingsSync.Size + GainExt.Size];
            LinkControl.WritePing(ping, true, true, db, 1, extended: true, voiceClarity: true, NoiseMode.Light);
            SettingsSync.Write(ping.AsSpan(LinkControl.Size), SettingsSync.FlagPeerSync, Revs(2, SyncOrigin.Pc));
            GainExt.Write(ping.AsSpan(LinkControl.Size + SettingsSync.Size), db);
            Assert.True(LinkControl.TryReadPing(ping, out _, out _, out double g, out _));
            Assert.Equal(db, g, 6);
        }
    }

    [Fact]
    public void GainFromTheNetwork_IsValidatedAndClamped()
    {
        // out-of-range or wrong-version gain blocks are refused, never turned into a huge or NaN gain
        Assert.False(GainExt.TryRead(new byte[] { GainExt.Magic, GainExt.Version, 0xF1, 0x00 }, out _));  // +24.1
        Assert.False(GainExt.TryRead(new byte[] { GainExt.Magic, GainExt.Version, 0x0F, 0xFF }, out _));  // -24.1
        Assert.False(GainExt.TryRead(new byte[] { GainExt.Magic, GainExt.Version, 0xFF, 0x7F }, out _));  // 3276.7
        Assert.False(GainExt.TryRead(new byte[] { GainExt.Magic, GainExt.Version, 0x00, 0x80 }, out _));  // -3276.8
        Assert.False(GainExt.TryRead(new byte[] { GainExt.Magic, 2, 0, 0 }, out _));
        Assert.False(GainExt.TryRead(new byte[] { 0x00, GainExt.Version, 0, 0 }, out _));
        Assert.False(GainExt.TryRead(new byte[] { GainExt.Magic, GainExt.Version, 0 }, out _));            // short
        Assert.True(GainExt.TryRead(new byte[] { GainExt.Magic, GainExt.Version, 0xF0, 0x00 }, out double top)); Assert.Equal(24, top);
        Assert.True(GainExt.TryRead(new byte[] { GainExt.Magic, GainExt.Version, 0x10, 0xFF }, out double bottom)); Assert.Equal(-24, bottom);
        // a PONG whose gain block is invalid falls back to the legacy byte, which is always inside 0..24
        var pong = Hex(GoldenPongStatus);
        pong[^2] = 0x7F; pong[^1] = 0x7F;
        Assert.True(LinkControl.TryReadPong(pong, out var p));
        Assert.InRange(p.GainDb, 0, 24);
        // every possible legacy byte stays in range
        for (int b = 0; b < 256; b++)
        {
            var legacy = new byte[] { LinkControl.Magic, 0x01, (byte)b, 0x01 };
            Assert.True(LinkControl.TryReadPong(legacy, out var q));
            Assert.InRange(q.GainDb, 0, 24);
        }
    }

    [Fact]
    public void FakePhone_PongWithGain_IsVisibleOnTheReceiver()
    {
        using var rx = new Receiver(0, "127.0.0.1", 10, pingInterval: 0.05); rx.Start();
        using var phone = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        phone.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        phone.ReceiveTimeout = 500;
        var to = new IPEndPoint(IPAddress.Loopback, rx.Port);
        phone.SendTo(Protocol.Encode(Protocol.TAudio, 0, Receiver.NowUs(), new byte[480], 240, 0), to);
        var buf = new byte[1500];
        var seenGain = new List<double>();
        var until = DateTime.UtcNow.AddSeconds(4);
        int answered = 0;
        while (DateTime.UtcNow < until && answered < 8)
        {
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            int n;
            try { n = phone.ReceiveFrom(buf, ref from); } catch (SocketException) { continue; }
            if (!Protocol.TryDecode(buf.AsSpan(0, n), out var h, out _) || h.Type != Protocol.TPing) continue;
            if (LinkControl.TryReadPing(buf.AsSpan(Protocol.HeaderSize, n - Protocol.HeaderSize), out _, out _, out double g, out _)) seenGain.Add(g);
            // the phone answers with its own gain, as a phone user moved it to -11.2 dB at revision 9
            var pong = new byte[Protocol.HeaderSize + 64];
            int used = LinkControl.WritePong(pong.AsSpan(Protocol.HeaderSize), true, true, true, false, false, -11.2, "Pixel",
                sync: Revs(9, SyncOrigin.Phone), writeGainExt: true);
            Protocol.WriteHeader(pong, Protocol.TPong, h.Seq, h.TsUs);
            phone.SendTo(pong.AsSpan(0, Protocol.HeaderSize + used).ToArray(), from);
            answered++;
        }
        Assert.True(answered >= 8, $"answered {answered}");
        Thread.Sleep(100);
        var p = rx.Snapshot().Phone;
        Assert.True(p.Known && p.SyncCapable);
        Assert.Equal(-11.2, p.GainDb, 6);
        Assert.Equal(new FieldRev(9, SyncOrigin.Phone), p.SyncRevs![(int)SyncField.Gain]);
        Assert.All(seenGain, g => Assert.Equal(0.0, g)); // the PC's own gain (default 0 dB) was sent on every PING
    }
}
