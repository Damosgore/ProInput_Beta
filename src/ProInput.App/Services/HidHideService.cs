using System.Text;
using Microsoft.Win32;
namespace ProInput;

/// <summary>Drives HidHideCLI.exe: inventory, apply a hide plan, restore exactly what we changed. Never touches entries it does not own.</summary>
internal sealed class HidHideService
{
    static readonly Encoding Ansi = GetAnsi();
    static Encoding GetAnsi()
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage); }
        catch { return Encoding.UTF8; }
    }

    public static string? FindCli()
    {
        var candidates = new List<string>();
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                .OpenSubKey(@"SOFTWARE\Nefarius Software Solutions e.U.\Nefarius Software Solutions e.U. HidHide");
            if (k?.GetValue("Path") is string p) { candidates.Add(Path.Combine(p, "HidHideCLI.exe")); candidates.Add(Path.Combine(p, "x64", "HidHideCLI.exe")); }
        }
        catch (Exception e) { Log.Handled("Reading HidHide's install path from the registry", e); }
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Nefarius Software Solutions", "HidHide");
        candidates.Add(Path.Combine(root, "HidHideCLI.exe")); candidates.Add(Path.Combine(root, "x64", "HidHideCLI.exe"));
        foreach (var c in candidates) if (File.Exists(c)) return c;
        try { if (Directory.Exists(root)) return Directory.EnumerateFiles(root, "HidHideCLI.exe", SearchOption.AllDirectories).FirstOrDefault(); } catch (Exception e) { Log.Handled("Searching for HidHideCLI.exe", e); }
        return null;
    }

    readonly string cli;
    public HidHideService(string cliPath) { cli = cliPath; }

    // stdin is always redirected (script mode) and closed: the CLI then applies the pending changes and exits.
    async Task<string> RunAsync(string args, string? script = null)
    {
        var (code, o, e) = await Admin.RunAsync(cli, args, 30000, script ?? "", Ansi);
        if (code != 0)
        {
            string detail = $"HidHideCLI exit {code}: {e.Trim()} {o.Trim()}".Trim();
            // Access denied on the driver's control device (Win32 error 5): not elevated, driver not loaded yet, or blocked by security software.
            bool denied = code == 31 || detail.Contains("0x0005", StringComparison.OrdinalIgnoreCase) || detail.Contains("access is denied", StringComparison.OrdinalIgnoreCase)
                          || detail.Contains("accès refusé", StringComparison.OrdinalIgnoreCase) || detail.Contains("acces refuse", StringComparison.OrdinalIgnoreCase);
            throw new InvalidOperationException(denied ? Loc.T("err.hidhide.access") + "\n\n" + detail : detail);
        }
        if (!string.IsNullOrWhiteSpace(e)) Log.Warn("HidHideCLI stderr: " + e.Trim());
        return o;
    }

    public async Task<string> VersionAsync() => (await RunAsync("--version")).Trim();
    public async Task<HidHideState> ReadStateAsync() => HidHideState.Parse(await RunAsync("--cloak-state --inv-state --app-list --dev-list"));
    public async Task<IReadOnlyList<HhContainer>> InventoryAsync(bool all = false) => HidHideModel.ParseInventory(await RunAsync(all ? "--dev-all" : "--dev-gaming"));

    /// <summary>Last Plug-and-Play listing of the pad's nodes (kept for the support report).</summary>
    public static string LastPnpDump { get; private set; } = "";

    /// <summary>All present PnP nodes of this VID/PID: (instance id, class, friendly name).</summary>
    public static async Task<List<(string Id, string Class, string Name)>> PnpNodesAsync(ushort vid, ushort pid)
    {
        var list = new List<(string, string, string)>();
        if (vid == 0) return list;
        string script = $"Get-PnpDevice -PresentOnly | Where-Object {{ $_.InstanceId -like '*VID_{vid:X4}&PID_{pid:X4}*' }} | ForEach-Object {{ $_.InstanceId + '|' + $_.Class + '|' + $_.FriendlyName + '|' + $_.Status + '|' + $_.Problem }}";
        string enc = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        try
        {
            var (code, o, e) = await Admin.RunAsync("powershell.exe", $"-NoProfile -NonInteractive -EncodedCommand {enc}", 30000, null, System.Text.Encoding.UTF8);
            foreach (var line in o.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var p = line.Split('|');
                if (p.Length >= 3) list.Add((p[0], p[1], p[2]));
            }
            LastPnpDump = string.Join("\n", list.Select(x => { var st = DevNode.State(x.Item1); return $"{x.Item1}  [{x.Item2}]  {x.Item3}  ({(st.Present ? (st.Started ? "started" : "stopped") : "absent")}, {DeviceRestart.Describe(st.Problem)}{(DevNode.IsUnderSoftwareRoot(x.Item1) ? ", virtual" : "")})"; }));
            Log.Info("PnP nodes of this pad:\n" + LastPnpDump);
        }
        catch (Exception ex) { Log.Warn("PnP scan failed: " + ex.Message); }
        return list;
    }

    /// <summary>Finds the devices of this pad; falls back to the unfiltered inventory when the gaming list has no match.
    /// At Enhanced level, every other present PnP node of the same VID/PID (e.g. the XInput interface MI_00) is added too.</summary>
    public async Task<HidePlan> PlanAsync(PadSignature pad, HideLevel level)
    {
        var plan = HidHideModel.Plan(await InventoryAsync(false), pad, level);
        if (plan.IsEmpty) plan = HidHideModel.Plan(await InventoryAsync(true), pad, level);
        if (level != HideLevel.Enhanced || pad.Vid == 0) return plan;
        var entries = plan.Entries.ToList(); var restart = plan.RestartTargets.ToList();
        foreach (var (id, cls, name) in await PnpNodesAsync(pad.Vid, pad.Pid))
        {
            // never the virtual pad (a virtual PlayStation pad has the real pad's VID/PID: its HID node sits under ProInput's ROOT\ node), never audio and the like
            if (DeviceRestart.IsSoftwareNode(id) || DeviceRestart.IgnoredClass(cls) || DevNode.IsUnderSoftwareRoot(id)) continue;
            if (entries.Any(e => string.Equals(e.Path, id, StringComparison.OrdinalIgnoreCase))) continue;
            entries.Add(new(id, "PNP:" + cls, name));
            if (DeviceRestart.IsRestartable(id, cls) && !restart.Contains(id, StringComparer.OrdinalIgnoreCase)) restart.Add(id);
        }
        // the same check on the HidHide inventory's own entries (it already skips nodes whose container is a software node)
        entries.RemoveAll(e => DevNode.IsUnderSoftwareRoot(e.Path));
        restart = [.. DeviceRestart.Filter(restart).Where(t => entries.Any(e => string.Equals(e.Path, t, StringComparison.OrdinalIgnoreCase)))];
        return new HidePlan(entries, restart, plan.MatchedDevices);
    }

    public static string OwnedFile => AppPaths.HidHideOwnedFile;
    public static bool HasOwnedChanges => File.Exists(OwnedFile);

    /// <summary>Applies (or extends) the hiding. Backs up the previous state and merges ownership with any earlier apply.</summary>
    public async Task<HidHideOwned> ApplyAsync(HidePlan plan, string appPath)
    {
        var before = await ReadStateAsync();
        Directory.CreateDirectory(AppPaths.HidHideBackups);
        File.WriteAllText(Path.Combine(AppPaths.HidHideBackups, $"before-{DateTime.Now:yyyyMMdd-HHmmss}.txt"),
            $"{(before.CloakOn ? "--cloak-on" : "--cloak-off")}\r\n{(before.InvOn ? "--inv-on" : "--inv-off")}\r\n"
            + string.Join("\r\n", before.Apps.Select(a => $"--app-reg \"{a}\"")) + "\r\n" + string.Join("\r\n", before.HiddenDevices.Select(d => $"--dev-hide \"{d}\"")) + "\r\n");

        var (script, owned) = HidHideModel.BuildApply(before, appPath, plan);
        var previous = HidHideOwned.Load(OwnedFile);
        if (previous != null)
        {   // an earlier apply is still in effect: keep its "was" values, union the devices
            owned = owned with
            {
                AppWasRegistered = previous.AppWasRegistered, CloakWasOn = previous.CloakWasOn, InvWasOn = previous.InvWasOn,
                Devices = [.. previous.Devices.Concat(owned.Devices).Distinct(StringComparer.OrdinalIgnoreCase)],
                RestartTargets = [.. previous.RestartTargets.Concat(owned.RestartTargets).Distinct(StringComparer.OrdinalIgnoreCase)],
            };
        }
        owned.Save(OwnedFile);      // written BEFORE changing anything so a crash can always be undone
        var stale = HidHideModel.StaleOwnApps(before, appPath);     // older copies of ProInput left on the allow-list (the backup above keeps them)
        await RunAsync("", script);
        if (stale.Count > 0) Log.Info($"HidHide: removed {stale.Count} old ProInput entr{(stale.Count > 1 ? "ies" : "y")} from the allowed applications" + string.Concat(stale.Select(a => "\n    " + a)));
        Log.Info($"HidHide applied: {plan.Entries.Count} entries" + string.Concat(plan.Entries.Select(e => $"\n    {e.Why}: {e.Path}")));
        return owned;
    }

    /// <summary>Instantly reveals (off) or hides (on) every device in the hide list, without touching the device stack.</summary>
    public async Task SetCloakAsync(bool on)
    {
        await RunAsync(on ? "--cloak-on" : "--cloak-off");
        Log.Info("HidHide cloak " + (on ? "on" : "off"));
    }

    /// <summary>Undoes what this program added, judged from the current state (see HidHideModel.BuildRestore), then re-reads the real state to check.
    /// The ownership file is deleted only when the check passes; otherwise it stays so the restore can be retried (or done by ProInput Recovery).</summary>
    public async Task<HidHideRestoreResult> RestoreAsync()
    {
        var owned = HidHideOwned.Load(OwnedFile);
        if (owned == null) return new(true, false, []);
        var plan = HidHideModel.BuildRestore(owned, await ReadStateAsync());
        if (plan.Script.Length > 0) await RunAsync("", plan.Script);
        var problems = HidHideModel.VerifyRestore(await ReadStateAsync(), owned);
        if (problems.Count == 0) { File.Delete(OwnedFile); Log.Info("HidHide restored" + (plan.Notes.Count > 0 ? " (" + string.Join(", ", plan.Notes) + ")" : "")); }
        else Log.Warn("HidHide restore incomplete: " + string.Join("; ", problems));
        return new(problems.Count == 0, plan.Script.Length > 0, [.. plan.Notes, .. problems]);
    }

    /// <summary>Re-enumerates devices so a changed hide list takes effect without replugging.</summary>
    public static bool RebootPending { get; set; }

    /// <summary>Nodes whose last restart Windows refused, with who refused (empty when all restarted). Shown to the user and in the report.</summary>
    public static List<string> LastVetoes { get; } = [];

    /// <summary>Rebuilds the driver stack of each node so a changed hide list takes effect. Only safe nodes are touched (DeviceRestart.IsRestartable),
    /// with a removal Windows may refuse without harm (DevNode.Restart). pnputil is used only when the Configuration Manager itself fails.</summary>
    public static async Task<bool> RestartDevicesAsync(IEnumerable<string> instanceIds)
    {
        bool ok = true; var absent = new List<string>(); LastVetoes.Clear();
        foreach (var id in DeviceRestart.Filter(instanceIds))
        {
            var outcome = await Task.Run(() => { var o = DevNode.Restart(id, out var d); return (o, d); });
            switch (outcome.o)
            {
                case RestartOutcome.Absent: absent.Add(id); break;
                case RestartOutcome.Restarted: Log.Info($"Device restarted: {id}"); break;
                case RestartOutcome.Vetoed:
                    Log.Warn($"Windows refused to restart {id} ({outcome.d}); it keeps running, the hide takes effect at the next replug");
                    LastVetoes.Add($"{id} ({outcome.d})"); ok = false; break;
                default:
                    Log.Warn($"Device restart failed for {id}: {outcome.d}; trying pnputil");
                    ok &= await PnputilRestartAsync(id);
                    break;
            }
        }
        if (absent.Count > 0) Log.Info($"{absent.Count} device(s) not connected, nothing to restart (pads from earlier sessions)");
        return ok;
    }

    static async Task<bool> PnputilRestartAsync(string id)
    {
        try
        {
            var (code, o, e) = await Admin.RunAsync("pnputil.exe", $"/restart-device \"{id}\"", 30000);
            if (code == PadIdentity.NotConnectedExit) return true;
            Log.Info($"pnputil restart {id}: exit {code} {o.Trim()} {e.Trim()}");
            if (code == 3010 || code == 1641) { RebootPending = true; return false; }
            return code == 0;
        }
        catch (Exception ex) { Log.Warn("pnputil failed: " + ex.Message); return false; }
    }

    /// <summary>Nodes of a hidden pad that are stopped: repairs those ProInput can start again, returns those that need a replug (or a reboot).</summary>
    public static async Task<List<string>> RepairStoppedAsync(IEnumerable<string> ids)
    {
        var stuck = new List<string>();
        foreach (var id in ids.Where(i => !DeviceRestart.IsSoftwareNode(i)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var before = DevNode.State(id);
            // only the states a restart can leave behind; others (no driver for an unused interface, disabled by the user…) are not ProInput's doing
            if (!before.Present || !(DeviceRestart.Repairable(before.Problem) || DeviceRestart.NeedsReplug(before.Problem))) continue;
            var after = DeviceRestart.Repairable(before.Problem) ? await Task.Run(() => DevNode.Repair(id)) : before;
            Log.Warn($"Pad node stopped: {id}, {DeviceRestart.Describe(before.Problem)}" + (after.HasProblem ? $", still {DeviceRestart.Describe(after.Problem)}" : ", started again"));
            if (after.HasProblem) stuck.Add(id);
        }
        return stuck;
    }

    /// <summary>Takes out of the hide list the entries this program added for nodes that belong to a virtual pad (an older version could hide the HID node
    /// of a virtual PlayStation pad, which has the real pad's VID/PID: games then lost the virtual pad too).</summary>
    public async Task<int> UnhideSoftwareNodesAsync()
    {
        var owned = HidHideOwned.Load(OwnedFile);
        if (owned == null) return 0;
        var state = await ReadStateAsync();
        var bad = owned.Devices.Where(d => state.IsHidden(d) && (DeviceRestart.IsSoftwareNode(d) || DevNode.IsUnderSoftwareRoot(d))).ToList();
        if (bad.Count == 0) return 0;
        await RunAsync("", string.Join("\r\n", bad.Select(d => $"--dev-unhide \"{d}\"")) + "\r\n");
        (owned with { Devices = [.. owned.Devices.Except(bad, StringComparer.OrdinalIgnoreCase)], RestartTargets = [.. owned.RestartTargets.Except(bad, StringComparer.OrdinalIgnoreCase)] }).Save(OwnedFile);
        Log.Warn($"HidHide: {bad.Count} entr{(bad.Count > 1 ? "ies" : "y")} of a virtual pad removed from the hide list" + string.Concat(bad.Select(b => "\n    " + b)));
        return bad.Count;
    }
}
