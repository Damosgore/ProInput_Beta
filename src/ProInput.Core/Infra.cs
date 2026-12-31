using System.Collections.Concurrent;
namespace ProInput;

public static class AppPaths
{
    /// <summary>Name of the data folder under %LOCALAPPDATA%. It keeps the program's first name on purpose: renaming it would lose every user's settings, profiles and logs.</summary>
    public const string DataFolderName = "RLInputLab";
    /// <summary>Single-instance mutex. Same name as in earlier versions so an old and a new copy can never run together during an update.</summary>
    public const string SingleInstanceName = "RLInputLab.SingleInstance";
    public const string Version = "0.17.0";
    public static string Root { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolderName);
    public static string Profiles => Path.Combine(Root, "profiles");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Reports => Path.Combine(Root, "reports");
    public static string CurrentFile => Path.Combine(Root, "current.json");
    /// <summary>Named stick calibrations, one per pad, apart from the profiles.</summary>
    public static string CalibrationsFile => Path.Combine(Root, "calibrations.json");
    /// <summary>Results of the stick health test.</summary>
    public static string HealthFile => Path.Combine(Root, "health.json");
    /// <summary>Names of the pads and latest results of the resolution test.</summary>
    public static string TestsFile => Path.Combine(Root, "tests.json");
    /// <summary>Profiles with unsaved changes, set aside while another one is in use.</summary>
    public static string AsideFile => Path.Combine(Root, "aside.json");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string HidHideOwnedFile => Path.Combine(Root, "hidhide-owned.json");
    public static string JournalFile => Path.Combine(Root, "session-journal.json");
    public static string HidHideBackups => Path.Combine(Root, "hidhide-backups");
    public static void EnsureAll()
    {
        foreach (var d in new[] { Root, Profiles, Logs, Reports, HidHideBackups }) Directory.CreateDirectory(d);
    }
}

public sealed record PadSignature(ushort Vid, ushort Pid, string Name, string? Serial = null)
{
    public string VidPid => $"{Vid:X4}:{Pid:X4}";
    /// <summary>Higher is a better match. 0 = unrelated.</summary>
    public int Score(PadSignature other)
    {
        int s = 0;
        if (Vid != 0 && Vid == other.Vid && Pid == other.Pid) s += 10;
        if (!string.IsNullOrEmpty(Serial) && Serial == other.Serial) s += 5;
        if (!string.IsNullOrEmpty(Name) && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase)) s += 3;
        return s;
    }
}

/// <summary>Writes a file so that a crash or power loss leaves either the old content or the new one, never half of it.</summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var bytes = new System.Text.UTF8Encoding(false).GetBytes(text);
            fs.Write(bytes, 0, bytes.Length); fs.Flush(true);
        }
        File.Move(tmp, path, true);
    }
}

/// <summary>Written (atomically) before each critical step of an activation and removed once everything is back in order. When it is still there at
/// the next start, or when ProInput Recovery opens, the previous session did not finish cleanly or its clean-up was incomplete.</summary>
public sealed record SessionJournal(string Phase, DateTime StartedUtc, int ProcessId, List<string> Pending)
{
    public const string Activating = "activating", Active = "active", Stopping = "stopping", Incomplete = "incomplete";
    public static SessionJournal? Load(string? path = null)
    {
        path ??= AppPaths.JournalFile;
        try { return File.Exists(path) ? Json.Deserialize<SessionJournal>(File.ReadAllText(path)) : null; } catch { return null; }
    }
    public void Save(string? path = null) { try { AtomicFile.WriteAllText(path ?? AppPaths.JournalFile, Json.Serialize(this)); } catch (Exception e) { Log.Warn("Journal write failed: " + e.Message); } }
    public static void Clear(string? path = null) { try { var f = path ?? AppPaths.JournalFile; if (File.Exists(f)) File.Delete(f); } catch (Exception e) { Log.Handled("Clearing the session journal", e); } }
}

/// <summary>Marks a flat AppSettings property kept for compatibility: it reads and writes a field of one of the groups, and is never written to the file
/// (only read, so a settings file from version 5 or older, where everything was flat, still loads).</summary>
[AttributeUsage(AttributeTargets.Property)] public sealed class LegacyFlatAttribute : Attribute { }

/// <summary>Start-up, window and first-run state.</summary>
public sealed record GeneralSettings
{
    public string Language { get; init; } = "";          // "" = follow system
    public bool AdvancedMode { get; init; } = false;
    public bool StartWithWindows { get; init; } = false;
    public bool StartupAsked { get; init; } = false;
    public bool CloseToTray { get; init; } = true;
    public bool TrayHintShown { get; init; } = false;
    public bool FirstRunDone { get; init; } = false;
    public bool AcceptedDriverNotice { get; init; } = false;
    /// <summary>The installation assistant was started and not finished: it opens again at the right step.</summary>
    public bool SetupPending { get; init; } = false;
    /// <summary>When Windows had started at the moment an installer asked for a restart (null = none asked for).</summary>
    public DateTime? RestartAskedAtBoot { get; init; }
}

/// <summary>The physical pad: which one, how it is read.</summary>
public sealed record PadSettings
{
    public PadSignature? LastPad { get; init; }
    public string LastProfile { get; init; } = "preset:native";
    public bool AutoConnect { get; init; } = true;
    public string SourceMode { get; init; } = "auto";
    public string HidUsbfPath { get; init; } = "";
}

/// <summary>Hiding the physical pad from games (HidHide).</summary>
public sealed record HidingSettings
{
    public bool HideSource { get; init; } = true;
    /// <summary>Keep the pad hidden between launches (the XInput case that needs a reboot to hide).</summary>
    public bool PersistentHide { get; init; } = false;
    public bool RestoreOnExit { get; init; } = true;
}

/// <summary>The pad games see: its type, rumble forwarding, and where the extra buttons go (-1 = default, 0..14 = a usual button, see ExtraButtons).</summary>
public sealed record VirtualPadSettings
{
    public string Type { get; init; } = "xbox360";
    public bool ForwardRumble { get; init; } = true;
    public int LeftBack { get; init; } = -1;
    public int RightBack { get; init; } = -1;
    public int LeftFn { get; init; } = -1;
    public int RightFn { get; init; } = -1;
    public int Touchpad { get; init; } = -1;
}

/// <summary>Everything that trades CPU, latency or risk for rate.</summary>
public sealed record PerformanceSettings
{
    /// <summary>0 maximum, 1 high, 2 normal.</summary>
    public int InputPriority { get; init; } = 2;
    public int PerfMode { get; init; } = 0;
    public bool ButtonsImmediate { get; init; } = false;
    public bool LowLatencyPower { get; init; } = false;
    public bool DriverBoost { get; init; } = false;
    public bool PreferredCore { get; init; } = false;
    public bool SdlPumpThread { get; init; } = false;
}

public sealed record DiagnosticsSettings
{
    public bool AutoReport { get; init; } = false;
}

/// <summary>How the interface looks, and which guided tours were shown.</summary>
public sealed record DisplaySettings
{
    /// <summary>Percent, one of TextSizes.</summary>
    public int TextSize { get; init; } = 100;
    /// <summary>One of Palettes.</summary>
    public string Palette { get; init; } = "standard";
    /// <summary>Pages whose tour was shown, separated by commas (see Tours).</summary>
    public string ToursSeen { get; init; } = "";
}

public sealed record UpdateSettings
{
    /// <summary>Ask GitHub now and then whether a new version was published.</summary>
    public bool Check { get; init; } = true;
    /// <summary>Last version announced near the clock, so it is said once only.</summary>
    public string Announced { get; init; } = "";
    /// <summary>Version that ran last time: a difference means the program has just been updated.</summary>
    public string LastRun { get; init; } = "";
}

/// <summary>Application settings, saved by theme since version 6 (General, Pad, Hiding, Virtual, Performance, Diagnostics). The flat properties below
/// (marked LegacyFlat) are shortcuts to the group fields: code can keep writing <c>s with { HideSource = false }</c>, and files from version 5 or older,
/// which were flat, load through them.</summary>
public sealed record AppSettings
{
    public int SettingsVersion { get; init; } = 0;
    public GeneralSettings General { get; init; } = new();
    public PadSettings Pad { get; init; } = new();
    public HidingSettings Hiding { get; init; } = new();
    public VirtualPadSettings Virtual { get; init; } = new();
    public PerformanceSettings Performance { get; init; } = new();
    public DiagnosticsSettings Diagnostics { get; init; } = new();
    public DisplaySettings Display { get; init; } = new();
    public UpdateSettings Updates { get; init; } = new();
    public SwitchSettings Switch { get; init; } = new();
    public OverlaySettings Overlay { get; init; } = new();
    public RemapSettings Remap { get; init; } = new();

    // ---- flat shortcuts (never written to the file) ----
    [LegacyFlat] public string Language { get => General.Language; init => General = General with { Language = value }; }
    [LegacyFlat] public bool AdvancedMode { get => General.AdvancedMode; init => General = General with { AdvancedMode = value }; }
    [LegacyFlat] public bool StartWithWindows { get => General.StartWithWindows; init => General = General with { StartWithWindows = value }; }
    [LegacyFlat] public bool StartupAsked { get => General.StartupAsked; init => General = General with { StartupAsked = value }; }
    [LegacyFlat] public bool CloseToTray { get => General.CloseToTray; init => General = General with { CloseToTray = value }; }
    [LegacyFlat] public bool TrayHintShown { get => General.TrayHintShown; init => General = General with { TrayHintShown = value }; }
    [LegacyFlat] public bool FirstRunDone { get => General.FirstRunDone; init => General = General with { FirstRunDone = value }; }
    [LegacyFlat] public bool AcceptedDriverNotice { get => General.AcceptedDriverNotice; init => General = General with { AcceptedDriverNotice = value }; }
    [LegacyFlat] public PadSignature? LastPad { get => Pad.LastPad; init => Pad = Pad with { LastPad = value }; }
    [LegacyFlat] public string LastProfile { get => Pad.LastProfile; init => Pad = Pad with { LastProfile = value }; }
    [LegacyFlat] public bool AutoConnect { get => Pad.AutoConnect; init => Pad = Pad with { AutoConnect = value }; }
    [LegacyFlat] public string SourceMode { get => Pad.SourceMode; init => Pad = Pad with { SourceMode = value }; }
    [LegacyFlat] public string HidUsbfPath { get => Pad.HidUsbfPath; init => Pad = Pad with { HidUsbfPath = value }; }
    [LegacyFlat] public bool HideSource { get => Hiding.HideSource; init => Hiding = Hiding with { HideSource = value }; }
    [LegacyFlat] public bool PersistentHide { get => Hiding.PersistentHide; init => Hiding = Hiding with { PersistentHide = value }; }
    [LegacyFlat] public bool RestoreOnExit { get => Hiding.RestoreOnExit; init => Hiding = Hiding with { RestoreOnExit = value }; }
    [LegacyFlat] public string VirtualPad { get => Virtual.Type; init => Virtual = Virtual with { Type = value }; }
    [LegacyFlat] public bool ForwardRumble { get => Virtual.ForwardRumble; init => Virtual = Virtual with { ForwardRumble = value }; }
    [LegacyFlat] public int ExtraLeftBack { get => Virtual.LeftBack; init => Virtual = Virtual with { LeftBack = value }; }
    [LegacyFlat] public int ExtraRightBack { get => Virtual.RightBack; init => Virtual = Virtual with { RightBack = value }; }
    [LegacyFlat] public int ExtraLeftFn { get => Virtual.LeftFn; init => Virtual = Virtual with { LeftFn = value }; }
    [LegacyFlat] public int ExtraRightFn { get => Virtual.RightFn; init => Virtual = Virtual with { RightFn = value }; }
    [LegacyFlat] public int ExtraTouchpad { get => Virtual.Touchpad; init => Virtual = Virtual with { Touchpad = value }; }
    [LegacyFlat] public int InputPriority { get => Performance.InputPriority; init => Performance = Performance with { InputPriority = value }; }
    [LegacyFlat] public int PerfMode { get => Performance.PerfMode; init => Performance = Performance with { PerfMode = value }; }
    [LegacyFlat] public bool ButtonsImmediate { get => Performance.ButtonsImmediate; init => Performance = Performance with { ButtonsImmediate = value }; }
    [LegacyFlat] public bool LowLatencyPower { get => Performance.LowLatencyPower; init => Performance = Performance with { LowLatencyPower = value }; }
    [LegacyFlat] public bool DriverBoost { get => Performance.DriverBoost; init => Performance = Performance with { DriverBoost = value }; }
    [LegacyFlat] public bool PreferredCore { get => Performance.PreferredCore; init => Performance = Performance with { PreferredCore = value }; }
    [LegacyFlat] public bool SdlPumpThread { get => Performance.SdlPumpThread; init => Performance = Performance with { SdlPumpThread = value }; }
    [LegacyFlat] public bool AutoReport { get => Diagnostics.AutoReport; init => Diagnostics = Diagnostics with { AutoReport = value }; }
    [System.Text.Json.Serialization.JsonIgnore] public ExtraButtons Extras => new(ExtraLeftBack, ExtraRightBack, ExtraLeftFn, ExtraRightFn, ExtraTouchpad);

    /// <summary>Writing options: the flat shortcuts are left out, only the groups go to the file.</summary>
    static readonly System.Text.Json.JsonSerializerOptions WriteOptions = new(Json.Options)
    {
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                ti => { foreach (var prop in ti.Properties) if (prop.AttributeProvider?.IsDefined(typeof(LegacyFlatAttribute), false) == true) prop.ShouldSerialize = (_, _) => false; }
            }
        }
    };
    /// <summary>The settings as they are written to the file (groups only).</summary>
    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this with { SettingsVersion = CurrentVersion }, WriteOptions);

    public static AppSettings Load(string? path = null)
    {
        path ??= AppPaths.SettingsFile;
        try { if (File.Exists(path)) { var s = Migrate(Json.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new()); return s with { Remap = s.Remap ?? new() }; } } catch (Exception e) { Log.Handled("Reading the settings (defaults used)", e); }
        return new AppSettings() with { SettingsVersion = CurrentVersion };
    }

    /// <summary>0.6.4 and earlier forced the CPU-awake power tuning on for everyone; it is now opt-in, so old files are reset once.</summary>
    public const int CurrentVersion = 6;      // 6: settings saved by theme (groups); older flat files load through the LegacyFlat shortcuts

    /// <summary>v3: the CPU-awake power tuning became opt-in (0.6.4 and earlier forced it on). v4: the input loop priority default is now Normal
    /// (0.8.2 shipped with Maximum and nobody had chosen it on purpose yet).</summary>
    public static AppSettings Migrate(AppSettings s)
    {
        if (s.SettingsVersion >= CurrentVersion) return s;
        if (s.SettingsVersion < 3) s = s with { LowLatencyPower = false, DriverBoost = false };
        if (s.SettingsVersion < 4 && s.InputPriority == 0) s = s with { InputPriority = 2 };
        if (s.SettingsVersion < 5 && (s.FirstRunDone || s.AcceptedDriverNotice || s.LastPad != null)) s = s with { AdvancedMode = true };   // v5: simple/advanced modes. Someone who already uses the app keeps every control
        return s with { SettingsVersion = CurrentVersion };
    }

    public void Save(string? path = null)
    {
        path ??= AppPaths.SettingsFile;
        try
        {
            AtomicFile.WriteAllText(path, ToJson());
        }
        catch { /* settings are non-critical */ }
    }
}

/// <summary>Thread-safe file logger with size-based rotation. Never logs individual inputs.</summary>
public static class Log
{
    static readonly object gate = new();
    static string? file;
    const long MaxBytes = 1_000_000; const int MaxPending = 5000, Keep = 3;
    static long dropped;
    static readonly ConcurrentQueue<string> recent = new();
    public static event Action<string>? Line;

    public static void Init(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir); file = Path.Combine(dir, "rlinputlab.log");
            var fi = new FileInfo(file); if (fi.Exists && fi.Length > MaxBytes) { for (int i = Keep - 1; i >= 1; i--) if (File.Exists($"{file}.{i}")) File.Move($"{file}.{i}", $"{file}.{i + 1}", true); File.Move(file, file + ".1", true); }
        }
        catch { file = null; }
    }

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> once = new();
    /// <summary>Logs a warning the first time <paramref name="key"/> is seen only: for errors that could repeat in a callback or a timer.</summary>
    public static void WarnOnce(string key, string msg) { if (once.TryAdd(key, 0)) Warn(msg + " (further occurrences not logged)"); }
    /// <summary>For a failure that is handled (the program carries on) but worth seeing in the diagnostic report.</summary>
    public static void Handled(string what, Exception e) => Warn($"{what} failed: {e.GetType().Name}: {e.Message}");
    public static void Error(string msg, Exception? ex = null) => Write("ERR ", ex == null ? msg : msg + " :: " + ex);

    static readonly ConcurrentQueue<string> pending = new();
    static readonly AutoResetEvent wake = new(false);
    static Thread? writer;

    static void Write(string level, string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {msg}";
        recent.Enqueue(line); while (recent.Count > 300) recent.TryDequeue(out _);
        try { Line?.Invoke(line); } catch { }
        if (file == null) return;
        if (pending.Count >= MaxPending) { Interlocked.Increment(ref dropped); return; }      // bounded queue: a stuck disk never grows memory
        pending.Enqueue(line);      // written by a dedicated thread: callers (the input loop) never wait for the disk
        if (writer == null)
            lock (gate)
                if (writer == null) { writer = new Thread(WriterLoop) { IsBackground = true, Name = "log writer" }; writer.Start(); }
        wake.Set();
    }

    static void WriterLoop()
    {
        while (true)
        {
            wake.WaitOne(500);
            Drain();
        }
    }

    static void Drain()
    {
        lock (gate)
        {
            if (file == null || pending.IsEmpty) return;
            var sb = new System.Text.StringBuilder();
            while (pending.TryDequeue(out var l)) sb.AppendLine(l);
            long lost = Interlocked.Exchange(ref dropped, 0);
            if (lost > 0) sb.AppendLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} WARN {lost} log line(s) were dropped (queue full)");
            try
            {
                var fi = new FileInfo(file);
                if (fi.Exists && fi.Length > MaxBytes) { for (int i = Keep - 1; i >= 1; i--) if (File.Exists($"{file}.{i}")) File.Move($"{file}.{i}", $"{file}.{i + 1}", true); File.Move(file, file + ".1", true); }   // rotation while running
                File.AppendAllText(file, sb.ToString());
            }
            catch { }
        }
    }

    /// <summary>Writes everything queued so far (call at exit).</summary>
    public static void Flush() { try { Drain(); } catch { } }

    public static string[] Recent() => recent.ToArray();
}
