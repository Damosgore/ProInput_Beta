namespace ProInput;

/// <summary>Session, giving the pad back and checking it: release, restore, crash recovery, visibility check and fix.</summary>
internal sealed partial class Session
{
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
            if (reopen && sig != null) await Bridge.CloseAll();
            await HidHideService.RestartDevicesAsync(owned.RestartTargets);
            if (reopen && sig != null) await Bridge.OpenBest(sig, 8000);
        }
        return r;
    }

    /// <summary>Applications other than ProInput that HidHide lets see the real pad, read at the last activation.</summary>
    public List<string> AllowedApps { get; private set; } = [];

    /// <summary>Said to the user after the pad was given back when part of it stays stopped (null when all is well).</summary>
    public string? ReleaseNotice { get; private set; }

    /// <summary>Every node ProInput hid or restarted for the pad, read before the release (the ownership file is deleted by a full restore).</summary>
    List<string> PadNodeIds()
    {
        var owned = HidHideOwned.Load(HidHideService.OwnedFile);
        return owned == null ? [] : [.. owned.Devices.Concat(owned.RestartTargets).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>After the pad was given back: starts again any of its nodes left stopped, and tells the user when a replug (or a reboot) is still needed.</summary>
    async Task CheckPadNodesAsync(List<string> ids)
    {
        if (ids.Count == 0) return;
        try
        {
            var stuck = await HidHideService.RepairStoppedAsync(ids);
            if (stuck.Count > 0) ReleaseNotice = Loc.T("msg.pad_stopped");
        }
        catch (Exception e) { Log.Handled("Checking the pad's devices after the release", e); }
    }

    /// <summary>At start-up: a journal, an ownership file or a power backup left by a previous run means it did not finish cleanly. Puts everything back
    /// and says so when it could not (the journal then stays for ProInput Recovery).</summary>
    public string? RecoveryNotice { get; private set; }

    public async Task RecoverFromCrashAsync()
    {
        var j = SessionJournal.Load();
        if (j != null) Log.Warn($"Previous session did not finish cleanly: phase {j.Phase}, started {j.StartedUtc:u}, pending [{string.Join(", ", j.Pending)}]");
        var c = new Cleanup(); var padNodes = PadNodeIds();
        if (HidHide != null && HidHideService.HasOwnedChanges)
        {
            Log.Warn("Releasing the pad left hidden by a previous session");
            await c.Step("hidhide", ReleasePadAsync);
        }
        if (j != null) await CheckPadNodesAsync(padNodes);
        await StopPowerAsync(c);
        if (j == null && c.Failures.Count == 0) return;
        if (!Settle(c)) RecoveryNotice = Loc.T("msg.cleanup.incomplete", string.Join("\n", c.Failures));
        else if (ReleaseNotice != null) RecoveryNotice = ReleaseNotice;
    }

    /// <summary>Looks at the system from a non-allowed process (what a game sees).</summary>
    public async Task<(VisibilityVerdict Verdict, ProbeResult Probe)> CheckDetailedAsync()
    {
        var probe = await VisibilityProbe.RunAsync();
        var sig = hideIdentity ?? Bridge.Current?.Signature ?? Settings.LastPad ?? new PadSignature(0, 0, "");
        var v = VisibilityCheck.Evaluate(probe, sig, Bridge.ActivePad, await Task.Run(Bridge.Ghosts)); LastVerdict = v; LastVerdictAt = DateTime.Now;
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

    /// <summary>What to say about the virtual pads that are too many, and what to do.</summary>
    public static (string What, string How) LeftoverText => Bridge.OtherOwner == "" ? (Loc.T("diag.leftover"), Loc.T("diag.leftover.how")) : (Loc.T("diag.leftover.other", Bridge.OtherOwner), Loc.T("diag.leftover.other.how"));

    /// <summary>Removes the virtual pads left behind, then puts the pad and the virtual pad back as they were.</summary>
    async Task RemoveGhostsAsync(IProgress<string>? progress)
    {
        var sig = Bridge.Current?.Signature ?? Settings.LastPad; bool wasActive = Bridge.Snapshot.Virtual; progress?.Report("diag.leftover.removing");
        int left = await Bridge.RemoveLeftoversNow(); Log.Info($"Virtual pads left behind: {left} after the cleanup");
        if (sig != null && !await Bridge.OpenBest(sig, 6000)) throw new InvalidOperationException(Loc.T("msg.padlost"));
        if (wasActive) { await Bridge.StartVirtual(); await Task.Delay(1200); }
    }

    async Task<VisibilityVerdict> FixCoreAsync(IProgress<string>? progress)
    {
        if (LastVerdict == VisibilityVerdict.Leftover || (await Task.Run(Bridge.Ghosts)).Count > 0)
        {
            await RemoveGhostsAsync(progress);
            if ((await CheckDetailedAsync()).Verdict is var now and not VisibilityVerdict.StillVisible) return now;
        }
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
}
