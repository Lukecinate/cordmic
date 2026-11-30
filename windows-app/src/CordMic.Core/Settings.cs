using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CordMic.Core;

public sealed class AppSettings
{
    /// <summary>Settings schema. 2 = 0.7.0 (automatic update downloads on by default, install on quit).
    /// 3 = 1.1.0 (podcast voice chain, on by default).</summary>
    public const int CurrentSchema = 4;
    public int Version { get; set; } = CurrentSchema;
    public int Port { get; set; } = Protocol.DefaultPort;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public JitterPreset Jitter { get; set; } = JitterPreset.Normal;
    /// <summary>MMDevice ID of the chosen render endpoint; null = auto (best virtual cable).</summary>
    public string? OutputDeviceId { get; set; }
    public string? OutputDeviceName { get; set; }
    public bool FirstRunDone { get; set; }
    /// <summary>Output channels sent to WASAPI (VB-Cable default is stereo).</summary>
    public int OutputChannels { get; set; } = 2;
    /// <summary>Nominal WASAPI buffer hint in ms. The renderer uses the device period; this remains for older settings files.</summary>
    public int OutputLatencyMs { get; set; } = 10;
    /// <summary>Phone noise suppression on/off. Kept so older settings files still load. Prefer <see cref="NoiseMode"/>.</summary>
    public bool NoiseCancellation { get; set; } = true;
    /// <summary>Off / Light / Strong. Missing from older files, so those default to Light when NC is on.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public NoiseMode NoiseMode { get; set; } = NoiseMode.Light;
    /// <summary>High-pass, low-shelf cut and a slight presence lift. Default on.</summary>
    public bool VoiceClarity { get; set; } = true;
    /// <summary>1.1.0: podcast voice chain (AGC, dynamic EQ, compressor, limiter, dereverb, dialog isolation) in front of
    /// noise reduction, on the phone or in Studio. Default on; files from older versions are migrated to on.</summary>
    public bool PodcastVoiceChain { get; set; } = true;
    /// <summary>Automatic makeup gain toward −18 dBFS, with a noise gate so silence is not boosted.</summary>
    public bool AutoVolume { get; set; } = true;
    /// <summary>0.6.0: PC Studio noise reduction preset. Off keeps the 0.5.7 phone-side processing.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CordMic.Core.Dsp.StudioPreset StudioPreset { get; set; } = CordMic.Core.Dsp.StudioPreset.Off;
    /// <summary>0.6.0: Studio auto-volume gain at the end of the last session (next session's start gain), dB.</summary>
    public double StudioAgcGainDb { get; set; } = CordMic.Core.Dsp.AgcB3.DefaultStartGainDb;
    /// <summary>Ask the phone to prefer the user-facing microphone. Default on; unsupported phones no-op.</summary>
    public bool FrontFocus { get; set; } = true;
    /// <summary>Use the AudioRecord path so front focus can actually be applied (AAudio has no direction API).</summary>
    public bool FrontFocusAudioRecord { get; set; }
    /// <summary>
    /// Check GitHub Releases on launch and about every six hours, and download and verify a newer version in the
    /// background. 0.7.0: on by default (older files are migrated, see <see cref="MigrateSchema"/>). It never installs
    /// without the user: they click Update now, the notification, or quit with <see cref="InstallOnQuit"/> on.
    /// </summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>0.7.0: install a downloaded, verified update when the user exits CordMic from the tray. Off by default.</summary>
    public bool InstallOnQuit { get; set; }
    /// <summary>UTC ticks of the last completed update check (0 = never). Used to honour the six-hour spacing.</summary>
    public long LastUpdateCheckUtcTicks { get; set; }
    /// <summary>Phone mic gain in dB, −24 to +24. Default 0. 1.1.1 is manual: the chain never auto-raises it.</summary>
    public double MicGainDb { get; set; } = 0;
    /// <summary>How CordMic feeds Windows audio (added in 0.4.2; older files default to LowLatency).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public OutputMode OutputMode { get; set; } = OutputMode.Auto;
    /// <summary>UI language: "auto" (follow Windows), "en" or "id".</summary>
    public string Language { get; set; } = L.Auto;
    /// <summary>
    /// Optional pairing code: 10 Crockford Base32 characters since protocol version 2 (0.6.1–1.1.1 used 6 digits).
    /// Null or empty (the default) means a phone on the USB tethering link is accepted without a code.
    /// </summary>
    public string? PairingCode { get; set; }
    /// <summary>Set by <see cref="Load(string)"/> when a 6-digit code was replaced by a new 10-character one (not saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PairingCodeReplaced { get; set; }
    /// <summary>0.8.0: 16-byte salt (32 hex chars) used to hash a phone's install id. Generated on first use.</summary>
    public string? PhoneSeedSalt { get; set; }
    /// <summary>0.8.0: learned jitter target and drift, at most 32 phones, LRU. Keys never contain raw identifiers.</summary>
    public List<PhoneLinkSeed> PhoneSeeds { get; set; } = new();

    /// <summary>
    /// G-M1 is not decided. When false (default), Auto stays on USB tethering even if
    /// <see cref="UsbConnectionMode"/> is Auto. Local testers may set this, or create
    /// %ProgramData%\CordMic\enable-experimental-usb.
    /// </summary>
    public bool EnableExperimentalUsbRoutes { get; set; }

    /// <summary>Separate opt-in for route 1b (USB MIDI). Default false until G-M1 enables it.</summary>
    public bool EnableExperimentalMidiRoute { get; set; }

    /// <summary>Kill switch: no USB engine work beyond the 0.7.2 read-only probe.</summary>
    public bool UsbEngineOff { get; set; }

    /// <summary>auto (default), usb, or tether. See <see cref="Usb.UsbConnectionModeName"/>.</summary>
    public string UsbConnectionMode { get; set; } = Usb.UsbConnectionModeName.Auto;

    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static AppSettings Load(string path) => Load(path, out _);

    /// <summary>
    /// Loads settings. A file that cannot be parsed is kept as <c>settings.json.bad-&lt;timestamp&gt;</c> (never
    /// overwritten) and the last good copy (<c>settings.json.bak</c>, written by <see cref="Save"/>) is used instead,
    /// else defaults. <paramref name="problem"/> describes what happened, for the log.
    /// </summary>
    public static AppSettings Load(string path, out string? problem)
    {
        problem = null;
        if (!File.Exists(path))
        {
            if (TryParse(path + ".bak", out var fromBak, out _))
            {
                problem = "settings.json missing; restored the backup copy";
                return fromBak!;
            }
            return new AppSettings();
        }
        if (TryParse(path, out var s, out var why)) return s!;
        string kept = KeepBadCopy(path);
        if (TryParse(path + ".bak", out var bak, out _))
        {
            problem = $"settings.json could not be read ({why}); kept it as {Path.GetFileName(kept)} and restored the backup copy";
            return bak!;
        }
        problem = $"settings.json could not be read ({why}); kept it as {Path.GetFileName(kept)} and started with defaults";
        return new AppSettings();
    }

    private static bool TryParse(string path, out AppSettings? s, out string? why)
    {
        s = null; why = null;
        try
        {
            if (!File.Exists(path)) { why = "missing"; return false; }
            var text = File.ReadAllText(path);
            s = JsonSerializer.Deserialize<AppSettings>(text, Opts);
            if (s is null) { why = "empty"; return false; }
            // Audit L7: a file without "Version" predates the schema field; treat it as schema 1 so it is migrated.
            using (var doc = JsonDocument.Parse(text))
                if (doc.RootElement.ValueKind == JsonValueKind.Object && !doc.RootElement.TryGetProperty(nameof(Version), out _)) s.Version = 1;
            s.NormalizeAudio();
            s.NormalizePhoneSeeds();
            s.NormalizeUsb();
            // Protocol v2: a 6-digit code from 0.6.1–1.1.1 is replaced by a new 10-character code, so pairing stays on
            // (the phone needs the new code once). Anything else that is not a valid code switches pairing off.
            if (Pairing.IsLegacyCode(s.PairingCode)) { s.PairingCode = Pairing.NewCode(); s.PairingCodeReplaced = true; }
            else if (!string.IsNullOrEmpty(s.PairingCode) && !Pairing.IsValidCode(s.PairingCode)) s.PairingCode = null;
            return true;
        }
        catch (Exception e) { why = e.GetType().Name; s = null; return false; }
    }

    private static string KeepBadCopy(string path)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        for (int i = 0; i < 100; i++)
        {
            string dst = path + ".bad-" + stamp + (i == 0 ? "" : "-" + i);
            if (File.Exists(dst)) continue;
            try { File.Copy(path, dst, overwrite: false); return dst; }
            catch (IOException) when (File.Exists(dst)) { }
            catch (Exception) { break; }
        }
        return path;
    }

    /// <summary>
    /// Upgrades a file written by an older CordMic. Nothing is dropped: every saved value is kept, only defaults that
    /// changed are applied. Schema 1 → 2 (0.7.0): automatic update downloads are turned on, unless
    /// <paramref name="autoUpdateTurnedOffSince061"/> reports that the user switched them off in 0.6.1 or later
    /// (0.6.x saved the same <c>false</c> for "never touched" and "turned off", so only the log can tell).
    /// Returns a note for the log, or null when the file was current.
    /// </summary>
    public string? MigrateSchema(Func<bool>? autoUpdateTurnedOffSince061 = null)
    {
        if (Version >= CurrentSchema) return null;
        int from = Version;
        var notes = new List<string>();
        if (from < 2)
        {
            if (!AutoUpdate && autoUpdateTurnedOffSince061?.Invoke() == true)
                notes.Add("automatic update downloads stay off (turned off in 0.6.1 or later)");
            else
            {
                notes.Add(AutoUpdate ? "automatic update downloads stay on" : "automatic update downloads turned on (0.7.0 default)");
                AutoUpdate = true;
            }
        }
        if (from < 3)
        {
            // Schema 2 -> 3 (1.1.0): the podcast voice chain is new and on by default for existing users too.
            PodcastVoiceChain = true;
            notes.Add("podcast voice chain on (1.1.0 default)");
        }
        if (from < 4)
        {
            // Schema 3 -> 4 (1.1.1): mic gain is manual, default 0 dB, and may go negative. Existing users are reset to 0.
            MicGainDb = 0;
            notes.Add("mic gain set to 0 dB (1.1.1 manual, no auto-boost)");
        }
        string note = string.Join("; ", notes);
        Version = CurrentSchema;
        return $"settings schema {from} -> {CurrentSchema}: {note}";
    }

    /// <summary>Reconcile the older <see cref="NoiseCancellation"/> bool with <see cref="NoiseMode"/>.</summary>
    public void NormalizeAudio()
    {
        if (!NoiseCancellation) NoiseMode = NoiseMode.Off;
        else if (NoiseMode == NoiseMode.Off) NoiseMode = NoiseMode.Light;
        NoiseCancellation = NoiseMode != NoiseMode.Off;
        if (!Enum.IsDefined(StudioPreset)) StudioPreset = CordMic.Core.Dsp.StudioPreset.Off;
        if (double.IsNaN(StudioAgcGainDb) || double.IsInfinity(StudioAgcGainDb)) StudioAgcGainDb = CordMic.Core.Dsp.AgcB3.DefaultStartGainDb;
        StudioAgcGainDb = CordMic.Core.Dsp.AgcB3.ClampSaved(StudioAgcGainDb); // 0.6.2: persisted start gain ≤ +15 dB
        MicGainDb = VoiceChain.SnapGain(MicGainDb);
    }

    /// <summary>Drop bad seed entries, clamp values, keep at most 32. Raw identifier-looking keys are rejected.</summary>
    public void NormalizePhoneSeeds()
    {
        PhoneSeeds ??= new List<PhoneLinkSeed>();
        var kept = new List<PhoneLinkSeed>();
        foreach (var s in PhoneSeeds)
        {
            if (s is null || string.IsNullOrWhiteSpace(s.Key)) continue;
            if (s.Key.Length > 80) continue;
            // Keys are "model:hash" or "model-only:model". Reject anything that looks like a raw UUID.
            if (s.Key.Count(c => c == '-') >= 4) continue;
            s.TargetMs = PhoneLinkHistory.ClampTargetMs(s.TargetMs);
            s.DriftPpm = PhoneLinkHistory.ClampPpm(s.DriftPpm);
            s.Confidence = PhoneLinkHistory.ClampConfidence(s.Confidence);
            kept.Add(s);
        }
        if (kept.Count > PhoneLinkHistory.MaxPhones)
            kept = kept.OrderByDescending(x => x.LastUsedUtcTicks).Take(PhoneLinkHistory.MaxPhones).ToList();
        PhoneSeeds = kept;
        if (PhoneSeedSalt is { Length: > 0 } && (PhoneSeedSalt.Length != 32 || PhoneSeedSalt.Any(c => !char.IsAsciiHexDigit(c))))
            PhoneSeedSalt = null;
    }


    /// <summary>Clamp USB mode names; leave experimental flags as stored (default false).</summary>
    public void NormalizeUsb()
    {
        UsbConnectionMode = Usb.UsbConnectionModeName.Normalize(UsbConnectionMode);
    }

    public void ResetAudioDefaults()
    {
        NoiseCancellation = true;
        NoiseMode = NoiseMode.Light;
        VoiceClarity = true;
        PodcastVoiceChain = true;
        AutoVolume = true;
        FrontFocus = true;
        FrontFocusAudioRecord = false;
        MicGainDb = VoiceChain.DefaultGainDb;
        StudioPreset = CordMic.Core.Dsp.StudioPreset.Off;
        StudioAgcGainDb = CordMic.Core.Dsp.AgcB3.DefaultStartGainDb;
    }

    /// <summary>
    /// Durable save: a uniquely named temp file is written and flushed to disk, then swapped in with
    /// <see cref="File.Replace(string, string, string?)"/>, which keeps the previous file as <c>settings.json.bak</c>.
    /// </summary>
    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $"{Path.GetFileName(path)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(JsonSerializer.SerializeToUtf8Bytes(this, Opts));
                fs.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, path);
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception) { }
            throw;
        }
    }
}

/// <summary>Upgrade helper for the pre-0.3.0 "UsbMic" brand.</summary>
public static class LegacySettings
{
    /// <summary>Copies the old settings file to the new location only if the new one does not exist yet.
    /// Returns true when a copy happened. The old file is left untouched.</summary>
    public static bool MigrateIfNeeded(string oldPath, string newPath)
    {
        if (File.Exists(newPath) || !File.Exists(oldPath)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
        File.Copy(oldPath, newPath, overwrite: false);
        return true;
    }
}

/// <summary>
/// Thread-safe file logger with one rollover (no dependency). Since 0.6.1 <see cref="Write"/> only queues the line
/// (bounded; excess lines are counted and reported), and a background thread does the file I/O, so the audio RX
/// thread never waits on the disk (audit L4).
/// </summary>
public sealed class FileLog : IDisposable
{
    public const int MaxQueued = 4096;
    private readonly object _io = new();
    private readonly ConcurrentQueue<string> _q = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread? _writer;
    private volatile bool _stop;
    private int _queued;
    private long _dropped;
    public string FilePath { get; }
    private readonly long _max;

    /// <param name="backgroundWriter">False only in tests: lines are written by explicit <see cref="Flush"/> calls.</param>
    public FileLog(string path, long maxBytes = 2_000_000, bool backgroundWriter = true)
    {
        FilePath = path; _max = maxBytes;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!backgroundWriter) return;
        _writer = new Thread(WriterLoop) { Name = "cordmic-log", IsBackground = true, Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    /// <summary>Lines dropped because the queue was full (diagnostics and tests).</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    public void Write(string msg)
    {
        if (Interlocked.Increment(ref _queued) > MaxQueued)
        {
            Interlocked.Decrement(ref _queued);
            Interlocked.Increment(ref _dropped);
            return;
        }
        _q.Enqueue($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {msg}");
        try { _signal.Set(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Writes everything queued so far (called by the writer thread, tests and <see cref="Dispose"/>).</summary>
    public void Flush()
    {
        lock (_io)
        {
            if (_q.IsEmpty && Interlocked.Read(ref _dropped) == 0) return;
            try
            {
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > _max) File.Move(FilePath, FilePath + ".1", overwrite: true);
                using var w = new StreamWriter(FilePath, append: true);
                while (_q.TryDequeue(out var line))
                {
                    Interlocked.Decrement(ref _queued);
                    w.WriteLine(line);
                }
                long dropped = Interlocked.Exchange(ref _dropped, 0);
                if (dropped > 0) w.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} ({dropped} log lines dropped: queue full)");
            }
            catch (Exception)
            {
                // Disk full or file locked: drop what is queued rather than grow without bound.
                while (_q.TryDequeue(out _)) Interlocked.Decrement(ref _queued);
            }
        }
    }

    private void WriterLoop()
    {
        while (!_stop)
        {
            _signal.WaitOne(500);
            Flush();
        }
    }

    public void Dispose()
    {
        _stop = true;
        try { _signal.Set(); } catch (ObjectDisposedException) { }
        _writer?.Join(2000);
        Flush();
    }
}
