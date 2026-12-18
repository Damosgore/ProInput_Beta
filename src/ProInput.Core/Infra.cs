using System.Collections.Concurrent;
namespace ProInput;

public static class AppPaths
{
    /// <summary>Name of the data folder under %LOCALAPPDATA%. It keeps the program's first name on purpose: renaming it would lose every user's settings, profiles and logs.</summary>
    public const string DataFolderName = "RLInputLab";
    /// <summary>Single-instance mutex. Same name as in earlier versions so an old and a new copy can never run together during an update.</summary>
    public const string SingleInstanceName = "RLInputLab.SingleInstance";
    public const string Version = "0.11.1";
    public static string Root { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolderName);
    public static string Profiles => Path.Combine(Root, "profiles");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Reports => Path.Combine(Root, "reports");
    public static string CurrentFile => Path.Combine(Root, "current.json");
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

public sealed record AppSettings
{
    public string Language { get; init; } = "";          // "" = follow system
    public bool HideSource { get; init; } = true;
    public bool ForwardRumble { get; init; } = true;
    public bool RestoreOnExit { get; init; } = true;
    /// <summary>Plug and play: start the virtual pad by itself when the last used pad is present (needs the first manual activation).</summary>
    public bool AutoConnect { get; init; } = true;
    /// <summary>Launch with Windows (a scheduled task, so no UAC prompt at every logon).</summary>
    public bool StartWithWindows { get; init; } = false;
    /// <summary>The "start with Windows?" question has been asked once.</summary>
    public bool StartupAsked { get; init; } = false;
    /// <summary>The window's close button hides the app in the notification area instead of quitting.</summary>
    public bool CloseToTray { get; init; } = true;
    public bool TrayHintShown { get; init; } = false;
    public string LastProfile { get; init; } = "preset:native";
    public PadSignature? LastPad { get; init; }
    public bool AcceptedDriverNotice { get; init; } = false;
    public bool FirstRunDone { get; init; } = false;
    /// <summary>Set once the USB-level hide was needed (XInput pads): the hide stays active between runs so Windows only needs ONE reboot.</summary>
    public bool PersistentHide { get; init; } = false;
    /// <summary>How SDL reads the source pad: auto | hid (no Windows.Gaming.Input / RawInput) | raw (RawInput). Applied at launch.</summary>
    /// <summary>Keep the CPU awake (no deep idle / parking) while the virtual pad is active on AC power. Restored automatically.</summary>
    public bool LowLatencyPower { get; init; } = false;
    /// <summary>Raises the priority class of the virtual pad's driver host while active (restored on stop). Off by default.</summary>
    public bool DriverBoost { get; init; } = false;
    /// <summary>Ask Windows to prefer one core for the input loop (a hint, never a lock). Off by default.</summary>
    public bool PreferredCore { get; init; } = false;
    /// <summary>Save a diagnostic report by itself when the input loop stalls repeatedly (see StallWatch). Off by default.</summary>
    public bool AutoReport { get; init; } = false;
    /// <summary>Expert: update and read an HID source (DualSense, D-input pads) in a separate thread while a virtual pad runs. Off by default (see Bridge.SdlPumpThread).</summary>
    public bool SdlPumpThread { get; init; } = false;
    /// <summary>Which pad the games see: xbox360 (default) | ds4 | dualsense (see VirtualPads). Applied the next time the virtual pad is started.</summary>
    public string VirtualPad { get; init; } = "xbox360";
    /// <summary>Where the DualSense Edge paddles / Fn keys and the touchpad click go: -1 = default, 0..14 = one of the usual buttons (see ExtraButtons).</summary>
    public int ExtraLeftBack { get; init; } = -1;
    public int ExtraRightBack { get; init; } = -1;
    public int ExtraLeftFn { get; init; } = -1;
    public int ExtraRightFn { get; init; } = -1;
    public int ExtraTouchpad { get; init; } = -1;
    [System.Text.Json.Serialization.JsonIgnore] public ExtraButtons Extras => new(ExtraLeftBack, ExtraRightBack, ExtraLeftFn, ExtraRightFn, ExtraTouchpad);
    /// <summary>Priority of the input loop: 0 = maximum (time critical), 1 = high, 2 = normal (same as a game; the loop never takes a core from it).</summary>
    public int InputPriority { get; init; } = 2;
    /// <summary>How the input loop waits between two reads: 0 balanced (default), 1 performance, 2 expert (see LoopMode).</summary>
    public int PerfMode { get; init; } = 0;
    /// <summary>With a fixed output rate, button presses and releases are sent at once instead of waiting for the next slot (sticks and triggers keep the rate).</summary>
    public bool ButtonsImmediate { get; init; } = false;
    /// <summary>Settings schema version, used to migrate old defaults once.</summary>
    public int SettingsVersion { get; init; } = 0;
    /// <summary>Advanced mode shows the outer dead zone, per-axis gains, custom curves and the whole Performance section. Existing users keep everything visible.</summary>
    public bool AdvancedMode { get; init; } = false;
    public string SourceMode { get; init; } = "auto";
    /// <summary>Folder where the user unpacked HIDUSBF (not bundled: it has no redistribution licence).</summary>
    public string HidUsbfPath { get; init; } = "";

    public static AppSettings Load(string? path = null)
    {
        path ??= AppPaths.SettingsFile;
        try { if (File.Exists(path)) return Migrate(Json.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new()); } catch (Exception e) { Log.Handled("Reading the settings (defaults used)", e); }
        return new AppSettings() with { SettingsVersion = CurrentVersion };
    }

    /// <summary>0.6.4 and earlier forced the CPU-awake power tuning on for everyone; it is now opt-in, so old files are reset once.</summary>
    public const int CurrentVersion = 5;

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
            AtomicFile.WriteAllText(path, Json.Serialize(this with { SettingsVersion = CurrentVersion }));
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
