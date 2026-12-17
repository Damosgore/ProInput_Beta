namespace RLInputLab;

internal sealed record ActivateResult(VisibilityVerdict? Verdict, int Hidden, List<string> Warnings);

/// <summary>High-level flows used by the UI: activate (hide real pad → open → create virtual pad → verify), deactivate, verify, fix.</summary>
internal sealed class Session : IDisposable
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
        RefreshComponents();
        if (ProfileStore.LoadCurrent(AppPaths.CurrentFile) is { } cur)
        {   // restart exactly as the app was closed; "modified" is measured against the saved profile of that name when it can be found
            tracker.Restore(cur.Profile, cur.Name, cur.Dirty, ResolveSaved(cur.Name));
            Bridge.Settings = cur.Profile;
        }
        else { ApplyProfile(Profile.Default, Loc.T("preset.native")); undo = null; }
    }

    bool needSave;
    /// <summary>Writes the working profile if it changed (called about once a second and on exit). A failed write keeps the change pending and is reported.</summary>
    public void FlushCurrent()
    {
        if (!needSave) return;
        var err = ProfileStore.SaveCurrent(AppPaths.CurrentFile, ActiveName, Bridge.Settings, Dirty);
        if (err == null) { needSave = false; if (SaveError != null) { SaveError = null; SaveFailed?.Invoke(null); } }
        else if (err != SaveError) { SaveError = err; Log.Warn("Working profile not saved: " + err); SaveFailed?.Invoke(err); }
    }

    Profile? ResolveSaved(string name)
    {
        try
        {
            foreach (var p in Presets.All) if (string.Equals(Loc.T(p.NameKey), name, StringComparison.Ordinal)) return p.Profile;
            return Store.Load(name)?.Settings;
        }
        catch { return null; }
    }

    public void RefreshComponents()
    {
        var cli = HidHideService.FindCli();
        HidHide = cli == null ? null : new HidHideService(cli);
    }

    ProfileSnapshot? undo; string undoLabel = "";
    public bool CanUndo => undo != null;
    public string UndoLabel => undoLabel;

    void Publish(string origin, bool flushNow)
    {
        Bridge.Settings = tracker.Current; needSave = true;
        if (flushNow) FlushCurrent();
        ProfileChanged?.Invoke(origin); Changed?.Invoke();
    }

    /// <summary>Loads a saved or built-in profile: it replaces the working profile and becomes the reference for "modified". The previous state can be undone once.</summary>
    public void ApplyProfile(Profile p, string name)
    {
        if (!p.Valid) throw new ArgumentException("Invalid profile");
        undo = tracker.Snapshot(); undoLabel = "load";
        tracker.Load(p, name); Publish("load", true);
    }

    /// <summary>Edits the working profile (a slider, the calibration…). The profile is marked as modified only if it now differs from the saved one.
    /// <paramref name="origin"/> lets the page that made the edit skip re-reading it. A combination outside the supported range is refused, and the user is told.</summary>
    public bool UpdateProfile(Profile p, string origin = "tuning", bool undoable = false)
    {
        if (!p.Valid)
        {
            Log.Warn("Profile edit rejected: the combination of values is outside the supported range");
            ProfileRejected?.Invoke(origin); return false;
        }
        if (undoable) { undo = tracker.Snapshot(); undoLabel = origin; }
        if (!tracker.Edit(p, origin)) return false;
        Publish(origin, false); return true;
    }

    /// <summary>Goes back to the state before the last load or calibration change.</summary>
    public bool UndoLast()
    {
        if (undo == null) return false;
        tracker.Revert(undo); undo = null; Publish("undo", true); return true;
    }

    /// <summary>The working profile was saved under this name (saving does not change it, it only makes it the reference).</summary>
    public void MarkSaved(string name) { tracker.MarkSaved(name); needSave = true; FlushCurrent(); Changed?.Invoke(); }

    public void NotifyModeChanged() => ModeChanged?.Invoke();

    public void SaveSettings(Func<AppSettings, AppSettings> f)
    {
        Settings = f(Settings); Settings.Save(); Bridge.ForwardRumble = Settings.ForwardRumble; Bridge.DriverBoost = Settings.DriverBoost; Bridge.InputPriority = Settings.InputPriority;
        Bridge.PerfModeLevel = Settings.PerfMode; Bridge.ButtonsImmediate = Settings.ButtonsImmediate;
        Bridge.Extras = Settings.Extras; Bridge.PreferredCore = Settings.PreferredCore; Bridge.SdlPumpThread = Settings.SdlPumpThread; Bridge.VirtualPad = VirtualPads.Parse(Settings.VirtualPad);
    }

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

    // ---- durable journal ----------------------------------------------------------------------------------------------------------------------
    DateTime journalStart;
    static List<string> Pending() => [.. HidHideService.HasOwnedChanges ? new[] { "hidhide" } : [], .. PowerTuning.IsApplied ? new[] { "power" } : []];
    void Mark(string phase, IEnumerable<string>? pending = null)
    {
        if (phase == SessionJournal.Activating) journalStart = DateTime.UtcNow;
        new SessionJournal(phase, journalStart == default ? DateTime.UtcNow : journalStart, Environment.ProcessId, [.. pending ?? Pending()]).Save();
    }

    /// <summary>Runs clean-up steps one by one; a failing step never stops the next ones, and every failure is reported.</summary>
    sealed class Cleanup
    {
        public readonly List<string> Failures = [];
        public async Task Step(string name, Func<Task> f)
        {
            try { await f(); }
            catch (Exception e) { Log.Warn($"Clean-up step '{name}' failed: {e.Message}"); Failures.Add(name + ": " + e.Message); }
        }
    }

    /// <summary>Clears the journal when everything is back in order; otherwise keeps it (phase "incomplete") with the unresolved items, and returns false.</summary>
    bool Settle(Cleanup c)
    {
        if (c.Failures.Count == 0) { SessionJournal.Clear(); return true; }
        new SessionJournal(SessionJournal.Incomplete, journalStart == default ? DateTime.UtcNow : journalStart, Environment.ProcessId, [.. c.Failures]).Save();
        return false;
    }

    async Task StopPowerAsync(Cleanup c)
    {
        await c.Step("power", async () => { await PowerTuning.RestoreAsync(); if (PowerTuning.IsApplied) throw new InvalidOperationException("the saved power settings could not be restored yet"); });
    }

    /// <summary>Hides the real pad (if HidHide is available), re-opens it, then starts the virtual pad. If anything fails, everything this attempt changed
    /// is put back (each step independently) and the original error is reported, with what could not be undone, if anything.</summary>
    public Task<ActivateResult> ActivateAsync(Device source, IProgress<string>? progress = null) => Exclusive(() => ActivateCoreAsync(source, progress));

    async Task<ActivateResult> ActivateCoreAsync(Device source, IProgress<string>? progress)
    {
        var warnings = new List<string>(); int hidden = 0; VisibilityVerdict? verdict = null;
        bool hadOwnedBefore = HidHideService.HasOwnedChanges; var sig = source.Signature;
        LastVerdict = null; Mark(SessionJournal.Activating);
        try
        {
            if (!await Bridge.Open(source.Id)) throw new InvalidOperationException(Bridge.Snapshot.Error);

            if (Settings.HideSource)
            {
                if (HidHide == null) warnings.Add("msg.hidehide_missing");
                else
                {
                    try { hidden = await HideAsync(sig, HideLevel.Enhanced, warnings, progress); }
                    catch (InvalidOperationException) when (HidHideService.RebootPending)
                    {   // Windows could not rebuild the pad's device stack without a reboot. The hide stays configured; it takes effect after a restart.
                        SaveSettings(x => x with { PersistentHide = true });
                        warnings.Add("msg.pad_reboot");
                        Log.Warn("Pad did not come back after hiding; reboot needed");
                        if (!await Bridge.OpenBest(sig, 8000))
                        {   // nothing is running: the list stays for the reboot, but the cloak must not keep the pad away from games meanwhile
                            try { await ReleasePadCoreAsync(); } catch (Exception e) { Log.Warn("Cloak off after a pad that did not come back: " + e.Message); }
                            SessionJournal.Clear();
                            return new(null, 0, warnings);
                        }
                    }
                }
            }
            Mark(SessionJournal.Activating);

            progress?.Report("state.starting");
            await Bridge.StartVirtual();
            if (Settings.LowLatencyPower) await PowerTuning.ApplyAsync();
            if (HidHideService.RebootPending) warnings.Add("msg.reboot_needed");

            if (Settings.HideSource && HidHide != null && hidden > 0)
            {
                await Task.Delay(1200);
                verdict = await CheckAsync();
                if (verdict == VisibilityVerdict.StillVisible)
                {   // escalate once: also hide the USB parent container (documented XInput workaround)
                    progress?.Report("diag.fixing");
                    await Bridge.StopVirtual();
                    hidden = await HideAsync(sig, HideLevel.Enhanced, warnings, progress);
                    SaveSettings(x => x with { PersistentHide = true });
                    await Bridge.StartVirtual();
                    await Task.Delay(1200);
                    verdict = await CheckAsync();
                    if (verdict == VisibilityVerdict.StillVisible && HidHideService.RebootPending) warnings.Add("msg.persist_reboot");
                }
            }
            if (hidden > 0 && !Settings.PersistentHide) SaveSettings(x => x with { PersistentHide = true });
            Settings.Save();
            Mark(SessionJournal.Active);
            return new(verdict, hidden, warnings);
        }
        catch (Exception ex)
        {
            Log.Error("Activation failed, rolling back", ex);
            var c = new Cleanup();
            await c.Step("virtual pad", async () => { if (Bridge.Snapshot.Virtual) await Bridge.StopVirtual(); });
            await StopPowerAsync(c);
            await c.Step("hidhide", async () =>
            {
                if (HidHide == null || !HidHideService.HasOwnedChanges) return;
                // changes that did not exist before this attempt are undone completely; an earlier persistent hide only has its cloak lifted
                var r = hadOwnedBefore ? await ReleasePadCoreAsync() : await RestoreHidHideCoreAsync(reopen: true);
                if (!r.Complete) throw new InvalidOperationException(string.Join(", ", r.Notes));
            });
            await c.Step("source pad", async () => { if (Bridge.Current == null && !await Bridge.OpenBest(sig, 6000)) throw new InvalidOperationException(Loc.T("msg.padlost")); });
            if (Settle(c)) throw;
            throw new InvalidOperationException(ex.Message + "\n\n" + Loc.T("msg.rollback.incomplete", string.Join("\n", c.Failures)), ex);
        }
    }

    async Task<int> HideAsync(PadSignature sig, HideLevel level, List<string> warnings, IProgress<string>? progress)
    {
        var hh = HidHide!;
        var plan = await hh.PlanAsync(sig, level);
        PadSignature target = sig;
        if (plan.IsEmpty && PadIdentity.IsGenericXInput(sig))
        {   // SDL only gave the generic XInput identity: ask XInput for the slot's real VID/PID and hide that
            int slot = Bridge.XSlotOf(Bridge.Current);
            if (XInputNative.TryGetIds(slot, out ushort vid, out ushort pid) && PadIdentity.FromXInput(sig, vid, pid) is { } real)
            {
                Log.Info($"Pad reported as the generic {sig.Vid:X4}:{sig.Pid:X4}; XInput slot {slot} is {real.Vid:X4}:{real.Pid:X4}: hiding that one");
                target = real; plan = await hh.PlanAsync(real, level);
            }
            else Log.Warn($"Pad reported as the generic {sig.Vid:X4}:{sig.Pid:X4} and XInput slot {slot} gave no usable identity ({vid:X4}:{pid:X4})");
        }
        if (plan.IsEmpty) { warnings.Add(PadIdentity.IsGenericXInput(sig) ? "msg.hide_generic" : "msg.hide_none"); return 0; }
        hideIdentity = PadIdentity.IsGenericXInput(sig) && target != sig ? target : null;
        var before = await hh.ReadStateAsync();
        bool anyNew = plan.Entries.Any(e => !before.IsHidden(e.Path));   // turning the cloak back on needs no device restart
        await hh.ApplyAsync(plan, AppExe);
        hiddenSig = sig;
        // Only nodes whose hide is NEW need a stack rebuild. Restarting an already-hidden XInput node can make Windows ask for a reboot and drop the pad.
        var added = plan.Entries.Where(e => !before.IsHidden(e.Path)).Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targets = plan.RestartTargets.Where(t => added.Contains(t) && !(t.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) && !t.Contains("&MI_", StringComparison.OrdinalIgnoreCase) && !t.Contains("&IG_", StringComparison.OrdinalIgnoreCase))).ToList();
        if (anyNew)
        {   // the filter only attaches when the device stack is rebuilt
            progress?.Report("msg.restart_dev");
            await Bridge.Close();
            if (targets.Count > 0) await HidHideService.RestartDevicesAsync(targets);
            if (!await Bridge.OpenBest(sig, 6000))
            {   // Windows would not rebuild the pad on its own (XInput pads): ask for ONE replug and carry on automatically
                progress?.Report("msg.replug");
                bool back = false;
                for (int i = 0; i < 60 && !back; i++) back = await Bridge.OpenBest(sig, 2000);
                if (!back) throw new InvalidOperationException(Loc.T("msg.padlost"));
            }
        }
        return plan.Entries.Count;
    }

/// <summary>Restarts the running virtual pad as the type chosen in the settings (Xbox 360 / DualShock 4 / DualSense), without touching HidHide: the source pad
    /// stays hidden the whole time, only the virtual pad disappears for a moment. If the new type cannot start, the previous one is started again.
    /// Returns null when it switched, otherwise why it did not (nothing to switch, or the error).</summary>
    public Task<string?> SwitchVirtualPadAsync() => Exclusive(SwitchVirtualPadCoreAsync);

    async Task<string?> SwitchVirtualPadCoreAsync()
    {
        var want = VirtualPads.Parse(Settings.VirtualPad); var had = Bridge.ActivePad;
        if (!Bridge.Snapshot.Virtual) return "inactive";
        if (had.Kind == want.Kind) return "same";
        Log.Info($"Switching the virtual pad: {had.Id} -> {want.Id}");
        await Bridge.StopVirtual();
        try { Bridge.VirtualPad = want; await Bridge.StartVirtual(); LastVerdict = null; Changed?.Invoke(); return null; }
        catch (Exception e)
        {
            Log.Error("Virtual pad switch failed, starting the previous type again", e);
            try { Bridge.VirtualPad = had; await Bridge.StartVirtual(); }
            catch (Exception e2) { Log.Error("Previous virtual pad could not start either", e2); }
            finally { Bridge.VirtualPad = want; }      // the setting keeps the user's choice for the next activation
            Changed?.Invoke();
            return e.Message;
        }
    }

    public Task DeactivateAsync(bool wait = false) => Exclusive(DeactivateCoreAsync, wait);

    async Task DeactivateCoreAsync()
    {
        Mark(SessionJournal.Stopping); LastVerdict = null;
        var c = new Cleanup();
        await c.Step("virtual pad", async () => { if (Bridge.Snapshot.Virtual) await Bridge.StopVirtual(); });
        await StopPowerAsync(c);
        await c.Step("hidhide", async () => { var r = await ReleasePadCoreAsync(); if (!r.Complete) throw new InvalidOperationException(string.Join(", ", r.Notes)); });
        if (!Settle(c)) throw new InvalidOperationException(Loc.T("msg.cleanup.incomplete", string.Join("\n", c.Failures)));
    }

    /// <summary>Gives the real pad back to games. Normally just switches the HidHide cloak off (instant, no replug; the hide list stays so the next activation
    /// is instant too). The cloak is global, so when anything else is hidden (the user's own entries, DS4Windows…) it is NOT switched off: only the entries
    /// this program added are removed. The outcome is verified on the real HidHide state.</summary>
    async Task<HidHideRestoreResult> ReleasePadCoreAsync()
    {
        if (HidHide == null || !HidHideService.HasOwnedChanges) return new(true, false, []);
        var owned = HidHideOwned.Load(HidHideService.OwnedFile);
        if (owned == null) return new(true, false, []);
        bool foreign = HidHideModel.HasForeignHides(await HidHide.ReadStateAsync(), owned);
        if (Settings.PersistentHide && owned is { CloakWasOn: false } && !foreign)
        {
            try
            {
                await HidHide.SetCloakAsync(false);
                if (!(await HidHide.ReadStateAsync()).CloakOn) return new(true, true, []);
                Log.Warn("The cloak is still on after switching it off");
            }
            catch (Exception e) { Log.Warn("Cloak off failed: " + e.Message); }
        }
        if (foreign || Settings.RestoreOnExit) return await RestoreHidHideCoreAsync(reopen: true);
        return new(true, false, []);       // the user chose to keep the hide between runs
    }

    /// <summary>Gives the real pad back (see ReleasePadCoreAsync). Waits for a running operation; throws when something could not be put back.</summary>
    public async Task ReleasePadAsync()
    {
        var r = await Exclusive(ReleasePadCoreAsync, wait: true);
        if (!r.Complete) throw new InvalidOperationException(Loc.T("msg.cleanup.incomplete", string.Join(", ", r.Notes)));
    }

    /// <summary>Undoes exactly what this program changed in HidHide, judged from the state HidHide is in now (entries of other programs and changes made
    /// during the session are left alone). Returns false when there was nothing to undo.</summary>
    public async Task<bool> RestoreHidHideAsync(bool reopen)
    {
        var r = await Exclusive(() => RestoreHidHideCoreAsync(reopen));
        if (!r.Complete) throw new InvalidOperationException(Loc.T("msg.cleanup.incomplete", string.Join(", ", r.Notes)));
        return r.Changed;
    }

    async Task<HidHideRestoreResult> RestoreHidHideCoreAsync(bool reopen)
    {
        if (HidHide == null || !HidHideService.HasOwnedChanges) return new(true, false, []);
        var owned = HidHideOwned.Load(HidHideService.OwnedFile);
        var r = await HidHide.RestoreAsync(); if (r.Changed) hideIdentity = null;
        if (r.Complete) SaveSettings(x => x with { PersistentHide = false });
        if (r.Changed && owned is { RestartTargets.Count: > 0 })
        {
            var sig = hiddenSig ?? Settings.LastPad;
            if (reopen && sig != null) await Bridge.Close();
            await HidHideService.RestartDevicesAsync(owned.RestartTargets);
            if (reopen && sig != null) await Bridge.OpenBest(sig, 8000);
        }
        return r;
    }

    /// <summary>At start-up: a journal, an ownership file or a power backup left by a previous run means it did not finish cleanly. Puts everything back
    /// and says so when it could not (the journal then stays for ProInput Recovery).</summary>
    public string? RecoveryNotice { get; private set; }

    public async Task RecoverFromCrashAsync()
    {
        var j = SessionJournal.Load();
        if (j != null) Log.Warn($"Previous session did not finish cleanly: phase {j.Phase}, started {j.StartedUtc:u}, pending [{string.Join(", ", j.Pending)}]");
        var c = new Cleanup();
        if (HidHide != null && HidHideService.HasOwnedChanges)
        {
            Log.Warn("Releasing the pad left hidden by a previous session");
            await c.Step("hidhide", ReleasePadAsync);
        }
        await StopPowerAsync(c);
        if (j == null && c.Failures.Count == 0) return;
        if (!Settle(c)) RecoveryNotice = Loc.T("msg.cleanup.incomplete", string.Join("\n", c.Failures));
    }

    /// <summary>Looks at the system from a non-allowed process (what a game sees).</summary>
    public async Task<(VisibilityVerdict Verdict, ProbeResult Probe)> CheckDetailedAsync()
    {
        var probe = await VisibilityProbe.RunAsync();
        var sig = hideIdentity ?? Bridge.Current?.Signature ?? Settings.LastPad ?? new PadSignature(0, 0, "");
        var v = VisibilityCheck.Evaluate(probe, sig, Bridge.ActivePad); LastVerdict = v; LastVerdictAt = DateTime.Now;
        return (v, probe);
    }

    /// <summary>Result of the last visibility check of this session (null = none since the virtual pad started). The home page never says "verified" without it.</summary>
    public VisibilityVerdict? LastVerdict { get; private set; }
    public DateTime LastVerdictAt { get; private set; }

    async Task<VisibilityVerdict> CheckAsync()
    {
        try { return (await CheckDetailedAsync()).Verdict; }
        catch (Exception e) { Log.Warn("Visibility check failed: " + e.Message); LastVerdict = VisibilityVerdict.Unknown; LastVerdictAt = DateTime.Now; return VisibilityVerdict.Unknown; }
    }

    /// <summary>Manual "fix" button: stronger hiding, then verify.</summary>
    public Task<VisibilityVerdict> FixAsync(IProgress<string>? progress = null) => Exclusive(() => FixCoreAsync(progress));

    async Task<VisibilityVerdict> FixCoreAsync(IProgress<string>? progress)
    {
        if (HidHide == null) throw new InvalidOperationException(Loc.T("msg.hidehide_missing"));
        var sig = Bridge.Current?.Signature ?? Settings.LastPad ?? throw new InvalidOperationException(Loc.T("pad.none"));
        bool wasActive = Bridge.Snapshot.Virtual;
        try
        {
            if (wasActive) await Bridge.StopVirtual();
            await HideAsync(sig, HideLevel.Enhanced, new List<string>(), progress);
            if (wasActive) { await Bridge.StartVirtual(); await Task.Delay(1200); }
            return (await CheckDetailedAsync()).Verdict;
        }
        catch
        {   // the virtual pad was running before: put it back rather than leaving the game without a pad
            if (wasActive && !Bridge.Snapshot.Virtual) { try { if (Bridge.Current == null) await Bridge.OpenBest(sig, 6000); await Bridge.StartVirtual(); } catch (Exception e) { Log.Warn("Could not restart the virtual pad after a failed fix: " + e.Message); } }
            throw;
        }
    }

    /// <summary>True when closing the app should undo the HidHide changes.</summary>
    public bool ShouldRestoreOnExit => Settings.RestoreOnExit && !Settings.PersistentHide;


    /// <summary>Loopback latency test (see LatencyBench). Needs the virtual output to be stopped; restores the previously opened pad afterwards.</summary>
    public Task<LatencyResult> MeasureLatencyAsync(int samples, IProgress<(int Done, int Total)>? progress, CancellationToken ct = default) => Exclusive(() => MeasureLatencyCoreAsync(samples, progress, ct));

    async Task<LatencyResult> MeasureLatencyCoreAsync(int samples, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (Bridge.Snapshot.Virtual) throw new InvalidOperationException(Loc.T("lat.need_stop"));
        var previous = Bridge.Current?.Signature;
        try
        {
            if (Settings.LowLatencyPower) await PowerTuning.ApplyAsync();
            return await LatencyBench.RunAsync(Bridge, samples, progress, async () => await Bridge.StartVirtual(),
                async d => await Bridge.Open(d.Id), ct);
        }
        finally
        {
            try { await Bridge.StopVirtual(); await Bridge.Close(); } catch (Exception e) { Log.Warn("Latency cleanup: " + e.Message); }
            await PowerTuning.RestoreAsync();
            try { await Task.Delay(500); if (previous != null) await Bridge.OpenBest(previous, 8000); } catch (Exception e) { Log.Handled("Reopening the pad after the latency test", e); }
        }
    }

    public void Dispose() => Bridge.Dispose();
}
