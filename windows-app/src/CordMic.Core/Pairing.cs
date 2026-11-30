using System.Security.Cryptography;
using System.Text;

namespace CordMic.Core;

/// <summary>
/// Optional pairing code, protocol version 2. Off by default: a phone on the USB tethering link is accepted
/// automatically. When the user turns it on, the PC shows a 10-character code (Crockford Base32, 50 bits, shown as
/// <c>ABCDE-FGHJK</c>) that is entered once in the phone app.
/// <para>Handshake (all MACs are HMAC-SHA256 truncated to 16 bytes, <c>K = PBKDF2-SHA256(code, "CordMic-pair-v2",
/// 200000, 32)</c>):</para>
/// <list type="bullet">
/// <item>PC → phone <see cref="Protocol.TPairChallenge"/>: <c>Nc</c> (16 random bytes).</item>
/// <item>phone → PC <see cref="Protocol.TPairProof"/>: <c>Nc ‖ Np ‖ MAC(K, "CordMic-v2 phone proof" ‖ Nc ‖ Np)</c>.</item>
/// <item>PC → phone <see cref="Protocol.TPairConfirm"/>: <c>Np ‖ MAC(K, "CordMic-v2 pc confirm" ‖ Nc ‖ Np)</c>.</item>
/// </list>
/// Both sides then derive one key per direction (<see cref="DeriveSession"/>) and every later datagram of the session
/// carries a 16-byte tag (<see cref="PacketAuth"/>). The phone streams only after the confirm checks out, so a host
/// that does not know the code can neither receive the microphone nor inject audio or control packets.
/// <para>Strength: the nonces make every exchange single-use, but a recorded exchange still allows an offline guess of
/// the code. The 50-bit code and 200,000 PBKDF2 iterations put an exhaustive search at roughly 10^20 HMAC operations
/// (centuries on a current GPU). A PAKE (CPace/SPAKE2) would remove the offline guess entirely, but needs elliptic-curve
/// group operations that neither the Android SDK (minSdk 29) nor .NET 8 exposes; a longer code keeps both apps on
/// platform crypto only. Android implements the same derivation (Pairing.kt); shared test vectors keep them equal.</para>
/// </summary>
public static class Pairing
{
    public const int CodeLength = 10;
    public const int NonceSize = 16;
    public const int MacSize = 16;
    /// <summary>Phone → PC proof payload: Nc ‖ Np ‖ MAC.</summary>
    public const int ProofSize = 2 * NonceSize + MacSize;
    /// <summary>PC → phone confirm payload: Np ‖ MAC.</summary>
    public const int ConfirmSize = NonceSize + MacSize;
    public const int KeySize = 32;
    public const int Iterations = 200_000;
    /// <summary>Crockford Base32: no I, L, O or U, so the code reads aloud and types without ambiguity.</summary>
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private static readonly byte[] Salt = Encoding.ASCII.GetBytes("CordMic-pair-v2");
    private static readonly byte[] ProofLabel = Encoding.ASCII.GetBytes("CordMic-v2 phone proof");
    private static readonly byte[] ConfirmLabel = Encoding.ASCII.GetBytes("CordMic-v2 pc confirm");
    private static readonly byte[] PhoneToPcLabel = Encoding.ASCII.GetBytes("CordMic-v2 key phone->pc");
    private static readonly byte[] PcToPhoneLabel = Encoding.ASCII.GetBytes("CordMic-v2 key pc->phone");

    public static string NewCode()
    {
        Span<char> c = stackalloc char[CodeLength];
        for (int i = 0; i < CodeLength; i++) c[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(c);
    }

    /// <summary>Canonical form only: exactly <see cref="CodeLength"/> upper-case alphabet symbols.</summary>
    public static bool IsValidCode(string? code)
    {
        if (code is null || code.Length != CodeLength) return false;
        foreach (char c in code) if (Alphabet.IndexOf(c) < 0) return false;
        return true;
    }

    /// <summary>
    /// Accepts what a person types: any case, spaces or dashes, and O/I/L for 0/1/1. Returns the canonical code or null.
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (input is null) return null;
        var sb = new StringBuilder(CodeLength);
        foreach (char raw in input)
        {
            if (char.IsWhiteSpace(raw) || raw == '-') continue;
            char c = char.ToUpperInvariant(raw) switch { 'O' => '0', 'I' => '1', 'L' => '1', var x => x };
            if (Alphabet.IndexOf(c) < 0 || sb.Length == CodeLength) return null;
            sb.Append(c);
        }
        var s = sb.ToString();
        return IsValidCode(s) ? s : null;
    }

    /// <summary>"ABCDE-FGHJK" for display.</summary>
    public static string Format(string code) => IsValidCode(code) ? code[..5] + "-" + code[5..] : code;

    /// <summary>True for the 6-digit codes of CordMic 0.6.1–1.1.1, which protocol version 2 no longer accepts.</summary>
    public static bool IsLegacyCode(string? code) => code is { Length: 6 } && code.All(char.IsAsciiDigit);

    public static byte[] DeriveKey(string code)
    {
        if (!IsValidCode(code)) throw new ArgumentException("pairing code must be 10 Base32 symbols", nameof(code));
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(code), Salt, Iterations, HashAlgorithmName.SHA256, KeySize);
    }

    public static byte[] NewNonce() => RandomNumberGenerator.GetBytes(NonceSize);

    /// <summary>Phone side: writes Nc ‖ Np ‖ MAC (<see cref="ProofSize"/> bytes).</summary>
    public static void WriteProof(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nc, ReadOnlySpan<byte> np, Span<byte> dst)
    {
        CheckNonces(nc, np);
        if (dst.Length < ProofSize) throw new ArgumentException("buffer too small", nameof(dst));
        nc.CopyTo(dst);
        np.CopyTo(dst[NonceSize..]);
        Mac(key, ProofLabel, nc, np, dst.Slice(2 * NonceSize, MacSize));
    }

    /// <summary>PC side: constant-time check of a proof against the outstanding challenge; returns the phone nonce.</summary>
    public static bool VerifyProof(ReadOnlySpan<byte> key, ReadOnlySpan<byte> expectedNc, ReadOnlySpan<byte> proof, out byte[] np)
    {
        np = Array.Empty<byte>();
        if (key.Length != KeySize || expectedNc.Length != NonceSize || proof.Length < ProofSize) return false;
        var phoneNonce = proof.Slice(NonceSize, NonceSize);
        Span<byte> mac = stackalloc byte[MacSize];
        Mac(key, ProofLabel, expectedNc, phoneNonce, mac);
        bool nonceOk = CryptographicOperations.FixedTimeEquals(proof[..NonceSize], expectedNc);
        bool macOk = CryptographicOperations.FixedTimeEquals(proof.Slice(2 * NonceSize, MacSize), mac);
        if (!(nonceOk & macOk)) return false;
        np = phoneNonce.ToArray();
        return true;
    }

    /// <summary>PC side: writes Np ‖ MAC (<see cref="ConfirmSize"/> bytes).</summary>
    public static void WriteConfirm(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nc, ReadOnlySpan<byte> np, Span<byte> dst)
    {
        CheckNonces(nc, np);
        if (dst.Length < ConfirmSize) throw new ArgumentException("buffer too small", nameof(dst));
        np.CopyTo(dst);
        Mac(key, ConfirmLabel, nc, np, dst.Slice(NonceSize, MacSize));
    }

    /// <summary>Phone side check (used by tests to keep both implementations equal).</summary>
    public static bool VerifyConfirm(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nc, ReadOnlySpan<byte> np, ReadOnlySpan<byte> confirm)
    {
        if (key.Length != KeySize || nc.Length != NonceSize || np.Length != NonceSize || confirm.Length < ConfirmSize) return false;
        Span<byte> mac = stackalloc byte[MacSize];
        Mac(key, ConfirmLabel, nc, np, mac);
        return CryptographicOperations.FixedTimeEquals(confirm[..NonceSize], np)
             & CryptographicOperations.FixedTimeEquals(confirm.Slice(NonceSize, MacSize), mac);
    }

    /// <summary>Per-session keys, one per direction, so a packet can never be reflected back to its sender.</summary>
    public static SessionKeys DeriveSession(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nc, ReadOnlySpan<byte> np)
    {
        CheckNonces(nc, np);
        var p2c = new byte[KeySize];
        var c2p = new byte[KeySize];
        Full(key, PhoneToPcLabel, nc, np, p2c);
        Full(key, PcToPhoneLabel, nc, np, c2p);
        return new SessionKeys(p2c, c2p);
    }

    private static void CheckNonces(ReadOnlySpan<byte> nc, ReadOnlySpan<byte> np)
    {
        if (nc.Length != NonceSize || np.Length != NonceSize) throw new ArgumentException("bad nonce");
    }

    private static void Mac(ReadOnlySpan<byte> key, byte[] label, ReadOnlySpan<byte> nc, ReadOnlySpan<byte> np, Span<byte> dst16)
    {
        Span<byte> full = stackalloc byte[32];
        Full(key, label, nc, np, full);
        full[..MacSize].CopyTo(dst16);
    }

    private static void Full(ReadOnlySpan<byte> key, byte[] label, ReadOnlySpan<byte> nc, ReadOnlySpan<byte> np, Span<byte> dst32)
    {
        Span<byte> msg = stackalloc byte[label.Length + 2 * NonceSize];
        label.CopyTo(msg);
        nc.CopyTo(msg[label.Length..]);
        np.CopyTo(msg[(label.Length + NonceSize)..]);
        HMACSHA256.HashData(key, msg, dst32);
    }
}

/// <summary>Session keys after a successful pairing handshake.</summary>
public sealed record SessionKeys(byte[] PhoneToPc, byte[] PcToPhone);

/// <summary>
/// Per-packet authentication inside a paired session: a 16-byte tag, the first half of HMAC-SHA256(direction key,
/// datagram), appended to the datagram. The tag covers the 20-byte header (type, sequence, timestamp, flags) and the
/// payload. Cost: one HMAC over at most ~1 kB per packet (about 2 µs on a phone CPU, ~0.1% of a 5 ms packet period) and
/// 16 bytes on the wire; HMAC-SHA256 is used rather than Poly1305 because it is available on every Android version and
/// in .NET without native dependencies. A 128-bit tag leaves forgery at 2^-128 per attempt.
/// </summary>
public static class PacketAuth
{
    public const int TagSize = 16;

    /// <summary>Appends the tag after <paramref name="length"/> bytes of <paramref name="buf"/>; returns the new length.</summary>
    public static int Sign(ReadOnlySpan<byte> key, Span<byte> buf, int length)
    {
        if (buf.Length < length + TagSize) throw new ArgumentException("no room for the tag", nameof(buf));
        Span<byte> full = stackalloc byte[32];
        HMACSHA256.HashData(key, buf[..length], full);
        full[..TagSize].CopyTo(buf.Slice(length, TagSize));
        return length + TagSize;
    }

    public static byte[] Signed(ReadOnlySpan<byte> key, ReadOnlySpan<byte> packet)
    {
        var b = new byte[packet.Length + TagSize];
        packet.CopyTo(b);
        Sign(key, b, packet.Length);
        return b;
    }

    /// <summary>Constant-time check; on success the datagram without its tag is <c>data[..^TagSize]</c>.</summary>
    public static bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
    {
        if (data.Length < Protocol.HeaderSize + TagSize) return false;
        int body = data.Length - TagSize;
        Span<byte> full = stackalloc byte[32];
        HMACSHA256.HashData(key, data[..body], full);
        return CryptographicOperations.FixedTimeEquals(full[..TagSize], data[body..]);
    }
}
