namespace ProInput;

/// <summary>Session, activation: the durable journal, activate (hide → open → virtual pad → verify), hiding, switching the virtual pad type, deactivate.</summary>
internal sealed partial class Session
{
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
                    try
                    {
                        hidden = await HideAsync(sig, HideLevel.Enhanced, warnings, progress);
                        // applications HidHide lets see the real pad: each one gets two pads (games allowed for DS4Windows, Steam with Steam Input…)
                        AllowedApps = HidHideModel.OtherAllowedApps(await HidHide.ReadStateAsync());
                        if (AllowedApps.Count > 0) { warnings.Add("msg.allowlist_apps"); Log.Warn("HidHide lets these applications see the real pad: " + string.Join(", ", AllowedApps)); }
                    }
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
                if (verdict == VisibilityVerdict.Leftover && Bridge.OtherOwner == "" && Bridge.Ghosts().Count > 0) { await RemoveGhostsAsync(progress); verdict = await CheckAsync(); }      // left behind since ProInput started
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
        try { await hh.UnhideSoftwareNodesAsync(); } catch (Exception e) { Log.Handled("Removing virtual-pad entries from the hide list", e); }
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
        var targets = plan.RestartTargets.Where(added.Contains).ToList();      // already limited to HID collections and pad interfaces (DeviceRestart)
        if (anyNew)
        {   // the filter only attaches when the device stack is rebuilt
            progress?.Report("msg.restart_dev");
            if (targets.Count > 0) await Bridge.CloseAll(); else await Bridge.Close();
            if (targets.Count > 0 && !await HidHideService.RestartDevicesAsync(targets) && HidHideService.LastVetoes.Count > 0 && !warnings.Contains("msg.restart_vetoed"))
                warnings.Add("msg.restart_vetoed");     // Windows kept the pad running (in use): nothing is lost, one replug finishes the hide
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
        Mark(SessionJournal.Stopping); LastVerdict = null; ReleaseNotice = null;
        var c = new Cleanup();
        await c.Step("virtual pad", async () => { if (Bridge.Snapshot.Virtual) await Bridge.StopVirtual(); });
        await StopPowerAsync(c);
        var padNodes = PadNodeIds();
        await c.Step("hidhide", async () => { var r = await ReleasePadCoreAsync(); if (!r.Complete) throw new InvalidOperationException(string.Join(", ", r.Notes)); });
        await CheckPadNodesAsync(padNodes);
        if (!Settle(c)) throw new InvalidOperationException(Loc.T("msg.cleanup.incomplete", string.Join("\n", c.Failures)));
    }
}
