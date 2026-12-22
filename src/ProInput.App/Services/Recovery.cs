using System.Diagnostics;
using System.Text;
namespace ProInput;

internal enum RecStatus { Ok, Info, Action, Problem }
internal sealed record RecItem(RecStatus Status, string Title, string Detail);

/// <summary>ProInput Recovery: gets the physical pad back even when the main program or its window no longer starts. It never uses the Session or the
/// input engine. Inspect changes nothing; Restore undoes only what ProInput itself recorded (HidHide entries it added, its saved power settings) and
/// reports whatever it could not resolve. It never purges HidHide, resets other settings, or removes a driver or a real device (only virtual pads whose program has ended).</summary>
internal static class Recovery
{
    public static async Task<List<RecItem>> InspectAsync()
    {
        var items = new List<RecItem>();
        var j = SessionJournal.Load();
        if (j == null) items.Add(new(RecStatus.Ok, Loc.T("rec.journal"), Loc.T("rec.journal.none")));
        else items.Add(new(RecStatus.Action, Loc.T("rec.journal"), Loc.T("rec.journal.found", j.Phase, j.StartedUtc.ToLocalTime().ToString("g"), j.Pending.Count == 0 ? "-" : string.Join(", ", j.Pending))));

        var cli = HidHideService.FindCli();
        if (cli == null) items.Add(new(RecStatus.Info, "HidHide", Loc.T("rec.hh.missing")));
        else
        {
            try
            {
                var hh = new HidHideService(cli); var state = await hh.ReadStateAsync(); var owned = HidHideOwned.Load(HidHideService.OwnedFile);
                string st = Loc.T("rec.hh.state", state.CloakOn ? "on" : "off", state.HiddenDevices.Count);
                if (owned == null) items.Add(new(RecStatus.Ok, "HidHide", Loc.T("rec.hh.nothing") + "\n" + st));
                else
                {
                    var plan = HidHideModel.BuildRestore(owned, state);
                    int hidden = owned.Devices.Count(state.IsHidden); bool foreign = HidHideModel.HasForeignHides(state, owned);
                    string what = Loc.T("rec.hh.owned", owned.Devices.Count, hidden);
                    if (plan.Script.Length == 0 && plan.Notes.Count == 0) items.Add(new(RecStatus.Ok, "HidHide", what + "\n" + Loc.T("rec.hh.clean") + "\n" + st));
                    else items.Add(new(RecStatus.Action, "HidHide", what + "\n" + Loc.T("rec.hh.willdo") + (foreign ? "\n" + Loc.T("rec.hh.foreign") : "") + "\n" + st));
                }
            }
            catch (Exception e) { items.Add(new(RecStatus.Problem, "HidHide", Loc.T("rec.hh.fail", e.Message))); }
        }

        items.Add(PowerTuning.IsApplied ? new(RecStatus.Action, Loc.T("rec.power"), Loc.T("rec.power.found")) : new(RecStatus.Ok, Loc.T("rec.power"), Loc.T("rec.power.none")));
        items.Add(new(RecStatus.Info, Loc.T("rec.driver"), Loc.T(Components.IsHidMaestroDriverInstalled() ? "rec.driver.installed" : "rec.driver.none")));
        return items;
    }

    /// <summary>Restores what ProInput recorded, each step on its own (a failing step does not stop the next).</summary>
    public static async Task<List<RecItem>> RestoreAsync()
    {
        var items = new List<RecItem>(); bool allOk = true; bool devicesRestarted = false;

        var cli = HidHideService.FindCli(); var owned = HidHideOwned.Load(HidHideService.OwnedFile);
        if (owned != null)
        {
            if (cli == null) { allOk = false; items.Add(new(RecStatus.Problem, "HidHide", Loc.T("rec.hh.missing.owned"))); }
            else
            {
                try
                {
                    var r = await new HidHideService(cli).RestoreAsync();
                    if (r.Complete)
                    {
                        items.Add(new(RecStatus.Ok, "HidHide", Loc.T("rec.hh.restored")));
                        if (r.Notes.Contains("cloak-left-on")) items.Add(new(RecStatus.Info, "HidHide", Loc.T("rec.hh.foreign")));
                        if (r.Changed && owned.RestartTargets.Count > 0) { await HidHideService.RestartDevicesAsync(owned.RestartTargets); devicesRestarted = true; }
                    }
                    else { allOk = false; items.Add(new(RecStatus.Problem, "HidHide", Loc.T("rec.hh.incomplete", string.Join("; ", r.Notes)))); }
                }
                catch (Exception e) { allOk = false; items.Add(new(RecStatus.Problem, "HidHide", e.Message)); }
            }
        }
        else items.Add(new(RecStatus.Ok, "HidHide", Loc.T("rec.hh.nothing")));

        try
        {   // nodes of the pad left stopped (by a restart Windows could not finish, for instance): start them again, or say a replug is needed
            var ids = new List<string>();
            if (owned != null) ids.AddRange(owned.Devices.Concat(owned.RestartTargets));
            if (AppSettings.Load(AppPaths.SettingsFile).LastPad is { Vid: > 0 } last) ids.AddRange((await HidHideService.PnpNodesAsync(last.Vid, last.Pid)).Select(n => n.Id));
            var stuck = await HidHideService.RepairStoppedAsync(ids);
            items.Add(stuck.Count == 0 ? new(RecStatus.Ok, Loc.T("rec.pad"), Loc.T("rec.pad.ok")) : new(RecStatus.Problem, Loc.T("rec.pad"), Loc.T("rec.pad.stuck", string.Join("\n", stuck))));
            if (stuck.Count > 0) allOk = false;
        }
        catch (Exception e) { items.Add(new(RecStatus.Info, Loc.T("rec.pad"), e.Message)); }

        if (DevNode.VirtualHidPads().Length > 0 && !Process.GetProcessesByName("ProInput").Any(p => p.Id != Environment.ProcessId))
        {   // virtual PlayStation pads still present while ProInput does not run
            int left = await Task.Run(Bridge.RemoveLeftovers);
            items.Add(left == 0 ? new(RecStatus.Ok, Loc.T("rec.ghosts"), Loc.T("rec.ghosts.ok")) : new(RecStatus.Problem, Loc.T("rec.ghosts"), Loc.T("rec.ghosts.left", left)));
            if (left > 0) allOk = false;
        }

        try
        {
            if (PowerTuning.IsApplied)
            {
                await PowerTuning.RestoreAsync();
                if (PowerTuning.IsApplied) { allOk = false; items.Add(new(RecStatus.Problem, Loc.T("rec.power"), Loc.T("rec.power.fail"))); }
                else items.Add(new(RecStatus.Ok, Loc.T("rec.power"), Loc.T("rec.power.restored")));
            }
            else items.Add(new(RecStatus.Ok, Loc.T("rec.power"), Loc.T("rec.power.none")));
        }
        catch (Exception e) { allOk = false; items.Add(new(RecStatus.Problem, Loc.T("rec.power"), e.Message)); }

        if (allOk) SessionJournal.Clear();
        else new SessionJournal(SessionJournal.Incomplete, DateTime.UtcNow, Environment.ProcessId, [.. items.Where(i => i.Status == RecStatus.Problem).Select(i => i.Title + ": " + i.Detail)]).Save();
        items.Add(allOk
            ? new(RecStatus.Ok, Loc.T("rec.result"), Loc.T(devicesRestarted ? "rec.result.ok.replug" : "rec.result.ok"))
            : new(RecStatus.Problem, Loc.T("rec.result"), Loc.T("rec.result.incomplete")));
        return items;
    }

    public static string ToReport(IEnumerable<RecItem> items)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ProInput Recovery — {AppPaths.Version} — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        foreach (var i in items) sb.AppendLine($"[{i.Status}] {i.Title}: {i.Detail.Replace("\n", " | ")}");
        return DiagnosticReport.Redact(sb.ToString());
    }
}
