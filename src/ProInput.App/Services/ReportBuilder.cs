using System.IO;
namespace ProInput;

/// <summary>Collects the sections of the diagnostic report. Used by the Diagnostics page (preview, then save) and by the automatic report (AutoReporter).
/// Reading HidHide's state and sampling the loop for one second happen here, once; the returned function builds the list with or without the profile.</summary>
internal static class ReportBuilder
{
    public static async Task<Func<bool, List<(string, string)>>> CollectAsync(Session session, string visibility)
    {
        string hh = session.HidHide == null ? "not installed" : await SafeAsync(async () => await session.HidHide.VersionAsync() + "\n" + FormatState(await session.HidHide.ReadStateAsync()) + "\nRebootPending: " + HidHideService.RebootPending);
        var b = session.Bridge; var snap = b.Snapshot;
        // the pad's Plug-and-Play nodes with their state (started, stopped, problem code): scanned now when no hide has done it in this run
        if ((b.Current?.Signature ?? session.Settings.LastPad) is { Vid: > 0 } ps)
            await SafeAsync(async () => { await HidHideService.PnpNodesAsync(ps.Vid, ps.Pid); return ""; });
        string loop = await LoopDiagnostics.BuildAsync(b.NativeThreadId, snap, b.PreferredCoreInfo);      // one second of sampling: CPU of the loop thread, power plan, busiest processes
        List<(string, string)> Sections(bool withProfile)
        {
            var list = new List<(string, string)>
            {
            ("App", $"ProInput {AppPaths.Version}\nOS {System.Runtime.InteropServices.RuntimeInformation.OSDescription}\nRuntime {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}\nSDL3 {SdlVersion()}\nElevated {Admin.IsElevated()}\nLanguage {Loc.Instance.Language}"),
                ("Pad", $"Current {b.Current}\nState {snap.State}  Virtual {snap.Virtual}  Error '{snap.Error}'\nDevices:\n" + string.Join("\n", b.Devices.Select(d => "  " + d + "  " + d.Path))),
                ("Engine", EngineStats(b) + "\nSession journal: " + (SessionJournal.Load() is { } j ? $"{j.Phase}, pending [{string.Join(", ", j.Pending)}]" : "none")),
                ("Loop and system", loop),
                ("Calibration", CalibrationText(session)),
                ("Settings", session.Settings.ToJson()),
                ("HidHide", hh + "\nOwned changes file: " + HidHideService.HasOwnedChanges),
                ("PnP nodes", string.IsNullOrEmpty(HidHideService.LastPnpDump) ? "(not scanned yet)" : HidHideService.LastPnpDump),
                ("Virtual pads present", DevNode.VirtualPads() is { Count: > 0 } vp ? string.Join("\n", vp) + $"\nleft behind: {b.Ghosts().Count}" + (Bridge.OtherOwner == "" ? "" : "\nother program using the driver: " + Bridge.OtherOwner) : "none"),
                ("Remapping", session.Settings.Remap is { Enabled: true } rm ? string.Join(", ", rm.List.Where(e => e != null).Select(e => $"{e.Button} > {e.Kind} {e.Code}")) : "off"),
                ("Overlay for OBS", session.Settings.Overlay is { Enabled: true } ov ? $"on, {ov.Skin}, port {session.Overlay.Port}, pages connected: {session.Overlay.Pages} {session.Overlay.Error}" : "off"),
                ("Other apps allowed to see the real pad", session.AllowedApps.Count == 0 ? "none (or not activated yet)" : string.Join("\n", session.AllowedApps)),
                ("Restarts refused by Windows", HidHideService.LastVetoes.Count == 0 ? "none" : string.Join("\n", HidHideService.LastVetoes)),
                ("HIDMaestro", $"Driver installed: {Components.IsHidMaestroDriverInstalled()}  Version {Components.HidMaestroVersion()}"),
                ("Visibility", visibility),
                ("Log", string.Join("\n", Log.Recent())),
            };
            if (withProfile) list.Insert(list.FindIndex(x => x.Item1 == "Settings") + 1, ("Profile", Json.Serialize(b.Settings)));
            return list;
        }
        return Sections;
    }

    static string CalibrationText(Session s)
    {
        var a = s.ActiveCalibration;
        return $"Active: {a.Entry?.Name ?? "none"} ({a.Reason})   Pad key: {s.CalPad?.Key ?? "none"}   Automatic: {s.Calibrations.Auto}   Saved: {s.Calibrations.Entries.Count}"
            + (a.Entry == null ? "" : "\n" + Json.Serialize(a.Entry.Cal));
    }

    public static string EngineStats(Bridge b)
    {
        var st = b.Stalls; var c = b.StallCauses; var cc = b.StallCallCauses; var up = Stats.Summarize(b.UpdateUs.SnapshotLast(8192)); var f = b.ReadFaults; var g = GcGuard.SinceEnter();
        return $"Loop stalls > 3 ms: {st.Count} (max {st.MaxUs / 1000:0.0} ms) — command {c.Command}, GC {c.Gc}, SDL update {cc.SdlUpdate}, submit {cc.Submit}, rumble {cc.Rumble}, other {c.Other}\n" +
               $"SDL device update per call (µs): median {up.Median:0}, p99 {up.P99:0}, max {up.Max:0}\n" +
               $"Failed XInput reads: {f.Failures}  output neutralised: {f.Neutralizations} time(s)\n" +
               $"GC since the virtual pad became active: gen0 {g.Gen0}, gen1 {g.Gen1}, gen2 {g.Gen2}, pauses {g.PauseMs:0.0} ms\n" +
               $"Input thread allocations: {b.AllocBytesPerSec:N0} B/s";
    }

    public static string SdlVersion()
    {
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(AppContext.BaseDirectory, "SDL3.dll")).FileVersion ?? "?"; }
        catch { return "?"; }
    }

    public static string FormatState(HidHideState st) => $"Cloak {st.CloakOn}, Inverse {st.InvOn}\nApps:\n  " + string.Join("\n  ", st.Apps) + "\nHidden devices:\n  " + string.Join("\n  ", st.HiddenDevices);

    static async Task<string> SafeAsync(Func<Task<string>> f) { try { return await f(); } catch (Exception e) { return "error: " + e.Message; } }
}
