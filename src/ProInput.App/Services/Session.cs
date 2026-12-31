namespace ProInput;

internal sealed record ActivateResult(VisibilityVerdict? Verdict, int Hidden, List<string> Warnings);

/// <summary>High-level flows used by the UI: activate (hide real pad → open → create virtual pad → verify), deactivate, verify, fix.</summary>
internal sealed partial class Session : IDisposable
{
    public Bridge Bridge { get; }
    public AppSettings Settings { get; set; }
    public ProfileStore Store { get; } = new(AppPaths.Profiles);
    readonly ProfileTracker tracker = new();
    /// <summary>Name of the working profile (the saved or built-in profile it started from).</summary>
    public string ActiveName => tracker.Name;
    public bool Busy { get; private set; }
    /// <summary>The working profile differs from the saved one of that name.</summary>
    public bool Dirty => tracker.Dirty;
    /// <summary>Grows with every change of the working profile; pages compare it to know their fields are out of date.</summary>
    public int Revision => tracker.Revision;
    public HidHideService? HidHide { get; private set; }
    public event Action? Changed;
    /// <summary>The working profile changed; the argument says where from ("tuning", "calibration", "load", "undo"…). Pages other than the origin re-read it.</summary>
    public event Action<string>? ProfileChanged;
    /// <summary>An edit was refused because the combination of values is not supported (the previous profile stays active).</summary>
    public event Action<string>? ProfileRejected;
    /// <summary>Writing the working profile to disk failed (argument = reason) or works again (null).</summary>
    public event Action<string?>? SaveFailed;
    public string? SaveError { get; private set; }
    public event Action? ModeChanged;

    PadSignature? hiddenSig;
    /// <summary>The identity actually hidden when it differs from the one SDL reports (see PadIdentity); used by the visibility check.</summary>
    PadSignature? hideIdentity;

    public Session(AppSettings s)
    {
        Settings = s;
        Bridge = new Bridge(s.SourceMode) { DriverBoost = s.DriverBoost, InputPriority = s.InputPriority, PerfModeLevel = s.PerfMode, ButtonsImmediate = s.ButtonsImmediate, VirtualPad = VirtualPads.Parse(s.VirtualPad), Extras = s.Extras, PreferredCore = s.PreferredCore, SdlPumpThread = s.SdlPumpThread };
        Bridge.Faulted += OnBridgeFaulted;
        Bridge.Shortcuts = new ShortcutMap(s.Switch); RefreshComponents();
        LoadCalibrations();      // before the working profile: the first time, it reads what earlier versions stored in it
        if (ProfileStore.LoadCurrent(AppPaths.CurrentFile) is { } cur)
        {   // restart exactly as the app was closed; "modified" is measured against the saved profile of that name when it can be found
            tracker.Restore(cur.Profile, cur.Name, cur.Dirty, ResolveSaved(cur.Name));
            Bridge.Settings = cur.Profile;
        }
        else { ApplyProfile(Profile.Default, Loc.T("preset.native")); undo = null; }
        Overlay = new OverlayServer(Bridge); ApplyOverlay(); ApplyRemap();
        LoadAside(); watch = new GameWatch(s.Switch.Game, s.Switch.Usual);
    }


    public void SaveSettings(Func<AppSettings, AppSettings> f)
    {
        Settings = f(Settings); Settings.Save(); Bridge.ForwardRumble = Settings.ForwardRumble; Bridge.DriverBoost = Settings.DriverBoost; Bridge.InputPriority = Settings.InputPriority;
        Bridge.PerfModeLevel = Settings.PerfMode; Bridge.ButtonsImmediate = Settings.ButtonsImmediate;
        Bridge.Extras = Settings.Extras; Bridge.PreferredCore = Settings.PreferredCore; Bridge.SdlPumpThread = Settings.SdlPumpThread; Bridge.VirtualPad = VirtualPads.Parse(Settings.VirtualPad);
        Bridge.Shortcuts = new ShortcutMap(Settings.Switch); ApplyOverlay(); ApplyRemap();
    }

    /// <summary>The keyboard, only while a key is being chosen in the Remapping tab.</summary>
    public readonly KeyCatcher Keys = new(); RemapSettings? remapFor;
    void ApplyRemap() { if (!ReferenceEquals(remapFor, Settings.Remap)) { remapFor = Settings.Remap; Bridge.Remap = remapFor.ToConfig(); } }

    /// <summary>The virtual pad was dropped because the driver failed (or the engine crashed): lift the cloak on the real pad and give the power plan back,
    /// otherwise the game would be left with no pad at all. Skipped while an activation or test is running (it handles its own errors).</summary>
    async void OnBridgeFaulted(string why)
    {
        Log.Warn("Virtual pad dropped: " + why);
        if (Busy) return;
        try { await PowerTuning.RestoreAsync(); await ReleasePadAsync(); }
        catch (Exception e) { Log.Warn("Cleanup after a driver failure: " + e.Message); }
        Changed?.Invoke();
    }

    static string AppExe => Environment.ProcessPath!;

    // ---- one operation at a time -------------------------------------------------------------------------------------------------------------
    // Activate, stop, fix, restore, benchmark and exit never overlap: a second request is refused (double click) unless it is the exit, which waits.
    readonly SemaphoreSlim gate = new(1, 1);

    async Task<T> Exclusive<T>(Func<Task<T>> body, bool wait = false)
    {
        if (wait) { if (!await gate.WaitAsync(TimeSpan.FromSeconds(20))) throw new TimeoutException(Loc.T("msg.busy")); }
        else if (!await gate.WaitAsync(0)) throw new InvalidOperationException(Loc.T("msg.busy"));
        Busy = true; Changed?.Invoke();
        try { return await body(); }
        finally { Busy = false; Changed?.Invoke(); gate.Release(); }
    }

    Task Exclusive(Func<Task> body, bool wait = false) => Exclusive<int>(async () => { await body(); return 0; }, wait);


    /// <summary>Loopback latency test (see LatencyBench). Needs the virtual output to be stopped; restores the previously opened pad afterwards.</summary>
    public Task<LatencyResult> MeasureLatencyAsync(int samples, IProgress<(int Done, int Total)>? progress, CancellationToken ct = default) => Exclusive(() => MeasureLatencyCoreAsync(samples, progress, ct));

    async Task<LatencyResult> MeasureLatencyCoreAsync(int samples, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (Bridge.Snapshot.Virtual) throw new InvalidOperationException(Loc.T("lat.need_stop"));
        var previous = Bridge.Current?.Signature;
        try
        {
            if (Settings.LowLatencyPower) await PowerTuning.ApplyAsync();
            var p = Bridge.Settings;
            string conditions = $"ProInput {AppPaths.Version}; read {p.ReadHz} Hz, output {(p.OutputHz == 0 ? "auto" : p.OutputHz + " Hz")}; loop priority {Settings.InputPriority} (0 = maximum, 2 = normal), loop mode {Settings.PerfMode} (0 = balanced, 2 = expert), preferred core {Settings.PreferredCore}, CPU kept awake {Settings.LowLatencyPower}, driver priority {Settings.DriverBoost}; " + await Task.Run(LoopDiagnostics.Machine, ct);
            return await LatencyBench.RunAsync(Bridge, samples, progress, async () => await Bridge.StartVirtual(),
                async d => await Bridge.Open(d.Id), ct) with { Conditions = conditions };
        }
        finally
        {
            try { await Bridge.StopVirtual(); await Bridge.Close(); } catch (Exception e) { Log.Warn("Latency cleanup: " + e.Message); }
            await PowerTuning.RestoreAsync();
            try { await Task.Delay(500); if (previous != null) await Bridge.OpenBest(previous, 8000); } catch (Exception e) { Log.Handled("Reopening the pad after the latency test", e); }
        }
    }

    /// <summary>The controller shown in OBS.</summary>
    public OverlayServer Overlay { get; }
    OverlaySettings? overlayFor;
    void ApplyOverlay() { if (!ReferenceEquals(overlayFor, Settings.Overlay)) { overlayFor = Settings.Overlay; Overlay.Apply(overlayFor); } }

    public void Dispose() { Overlay.Dispose(); Keys.Dispose(); Bridge.Dispose(); }
}
