using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
namespace RLInputLab;

/// <summary>Visibility check from a game's point of view, auto-fix, HidHide undo, support report, engine self-test, log.</summary>
internal sealed class DiagPage : Grid
{
    readonly Session session;
    readonly TextBlock verdict = Ui.Label("", 14, true), detail = Ui.Label("", 12, false, Ui.Muted), status = Ui.Label("", 12, false, Ui.Ok);
    readonly TextBox log = new() { IsReadOnly = true, Height = 220, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly Button check, fix;
    ProbeResult? lastProbe; VisibilityVerdict? lastVerdict;

    public DiagPage(Session s)
    {
        session = s;
        check = Ui.Btn(Loc.T("diag.check"), async (_, _) => await Check(), true);
        fix = Ui.Btn(Loc.T("diag.fix"), async (_, _) => await Fix()); fix.Visibility = System.Windows.Visibility.Collapsed;
        var restore = Ui.Btn(Loc.T("diag.restore"), async (_, _) => await Restore());
        var report = Ui.Btn(Loc.T("diag.report"), async (_, _) => await Report());
        var recovery = Ui.Btn(Loc.T("diag.recovery"), (_, _) => { try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--recovery") { UseShellExecute = true }); } catch (Exception e) { status.Text = e.Message; } });
        var self = Ui.Btn(Loc.T("diag.selftest"), (_, _) => SelfTest());
        var uninstall = Ui.Btn(Loc.T("diag.uninstall"), (_, _) => { if (!Components.LaunchHidMaestroUninstall()) status.Text = Loc.T("comp.nofile"); });

        var page = Ui.Stack(Ui.Title("diag.title"), new Border { Height = 10 },
            Ui.Card(Ui.Stack(Ui.Label(Loc.T("diag.check.desc"), 13, false, Ui.Muted), new Border { Height = 8 }, Ui.Row(check, fix), verdict, detail)),
            Ui.Card(Ui.Stack(Ui.Row(restore, report), new Border { Height = 4 }, Ui.Row(self, uninstall, recovery), status)),
            Ui.Card(Ui.Stack(Ui.H2("diag.log"), log)));
        Children.Add(Ui.Scroll(page));
        log.Text = string.Join(Environment.NewLine, Log.Recent());
        Log.Line += OnLog;
        Unloaded += (_, _) => Log.Line -= OnLog;
    }

    void OnLog(string line) => Dispatcher.BeginInvoke(() => { log.AppendText(line + Environment.NewLine); log.ScrollToEnd(); });

    void Show(VisibilityVerdict v, ProbeResult p)
    {
        lastProbe = p; lastVerdict = v;
        (verdict.Text, verdict.Foreground) = v switch
        {
            VisibilityVerdict.Ok => ("✔ " + Loc.T("diag.ok"), Ui.Ok),
            VisibilityVerdict.StillVisible => ("✖ " + Loc.T("diag.still"), Ui.Err),
            VisibilityVerdict.Unknown => ("• " + Loc.T("diag.unknown"), Ui.Warn),
            _ => ("• " + Loc.T("diag.virtmissing"), Ui.Warn),
        };
        detail.Text = Loc.T("diag.xinput", p.XInput.Count) + "\n" + Loc.T("diag.joys", string.Join(" | ", p.Joysticks.Select(j => j.ToString())));
        fix.Visibility = v == VisibilityVerdict.StillVisible && session.HidHide != null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    async Task Run(Func<Task> body)
    {
        check.IsEnabled = fix.IsEnabled = false; status.Text = "";
        try { await body(); }
        catch (Exception e) { Log.Error("Diag", e); status.Foreground = Ui.Err; status.Text = e.Message; }
        finally { check.IsEnabled = fix.IsEnabled = true; }
    }

    Task Check() => Run(async () =>
    {
        try { var (v, p) = await session.CheckDetailedAsync(); Show(v, p); }
        catch (Exception e)
        {   // the probe failed: say so, never a success
            Log.Warn("Visibility check failed: " + e.Message);
            verdict.Text = "• " + Loc.T("diag.unknown"); verdict.Foreground = Ui.Warn; detail.Text = e.Message; fix.Visibility = System.Windows.Visibility.Collapsed;
            lastVerdict = VisibilityVerdict.Unknown; lastProbe = null;
        }
    });

    Task Fix() => Run(async () =>
    {
        var progress = new Progress<string>(k => status.Text = Loc.T(k));
        await session.FixAsync(progress);
        status.Foreground = Ui.Ok; status.Text = Loc.T("diag.fixdone");
        var (v, p) = await session.CheckDetailedAsync(); Show(v, p);
    });

    Task Restore() => Run(async () =>
    {
        bool did = await session.RestoreHidHideAsync(reopen: true);
        status.Foreground = Ui.Ok; status.Text = Loc.T(did ? "diag.restored" : "diag.nothing");
    });

    static string EngineStats(Bridge b)
    {
        var st = b.Stalls; var c = b.StallCauses; var cc = b.StallCallCauses; var up = Stats.Summarize(b.UpdateUs.SnapshotLast(8192)); var f = b.ReadFaults; var g = GcGuard.SinceEnter();
        return $"Loop stalls > 3 ms: {st.Count} (max {st.MaxUs / 1000:0.0} ms) — command {c.Command}, GC {c.Gc}, SDL update {cc.SdlUpdate}, submit {cc.Submit}, rumble {cc.Rumble}, other {c.Other}\n" +
               $"SDL device update per call (µs): median {up.Median:0}, p99 {up.P99:0}, max {up.Max:0}\n" +
               $"Failed XInput reads: {f.Failures}  output neutralised: {f.Neutralizations} time(s)\n" +
               $"GC since the virtual pad became active: gen0 {g.Gen0}, gen1 {g.Gen1}, gen2 {g.Gen2}, pauses {g.PauseMs:0.0} ms\n" +
               $"Input thread allocations: {b.AllocBytesPerSec:N0} B/s";
    }

    Task Report() => Run(async () =>
    {
        string hh = session.HidHide == null ? "not installed" : await SafeAsync(async () => await session.HidHide.VersionAsync() + "\n" + FormatState(await session.HidHide.ReadStateAsync()) + "\nRebootPending: " + HidHideService.RebootPending);
        var b = session.Bridge; var snap = b.Snapshot;
        string loop = await LoopDiagnostics.BuildAsync(b.NativeThreadId, snap, b.PreferredCoreInfo);      // one second of sampling: CPU of the loop thread, power plan, busiest processes
        List<(string, string)> Sections(bool withProfile)
        {
            var list = new List<(string, string)>
            {
            ("App", $"ProInput {AppPaths.Version}\nOS {System.Runtime.InteropServices.RuntimeInformation.OSDescription}\nRuntime {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}\nSDL3 {SdlVersion()}\nElevated {Admin.IsElevated()}\nLanguage {Loc.Instance.Language}"),
                ("Pad", $"Current {b.Current}\nState {snap.State}  Virtual {snap.Virtual}  Error '{snap.Error}'\nDevices:\n" + string.Join("\n", b.Devices.Select(d => "  " + d + "  " + d.Path))),
                ("Engine", EngineStats(b) + "\nSession journal: " + (SessionJournal.Load() is { } j ? $"{j.Phase}, pending [{string.Join(", ", j.Pending)}]" : "none")),
                ("Loop and system", loop),
                ("Settings", Json.Serialize(session.Settings)),
                ("HidHide", hh + "\nOwned changes file: " + HidHideService.HasOwnedChanges),
                ("PnP nodes", string.IsNullOrEmpty(HidHideService.LastPnpDump) ? "(not scanned yet)" : HidHideService.LastPnpDump),
                ("HIDMaestro", $"Driver installed: {Components.IsHidMaestroDriverInstalled()}  Version {Components.HidMaestroVersion()}"),
                ("Visibility", lastProbe == null ? "not run" : $"{lastVerdict}\nXInput {lastProbe.XInput.Count}\n" + string.Join("\n", lastProbe.Joysticks.Select(j => j.ToString()))),
                ("Log", string.Join("\n", Log.Recent())),
            };
            if (withProfile) list.Insert(list.FindIndex(x => x.Item1 == "Settings") + 1, ("Profile", Json.Serialize(b.Settings)));
            return list;
        }
        // Nothing is written or sent before the person has seen the report: anonymised by default, a detailed version and the profile only on request.
        var win = new ReportPreviewWindow((detailed, profile) => DiagnosticReport.Build(Sections(profile), detailed)) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true && win.SavedPath != null)
        {
            status.Foreground = Ui.Ok; status.Text = Loc.T("diag.reportdone", win.SavedPath);
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + win.SavedPath + "\""); } catch { }
        }
    });

    static string SdlVersion()
    {
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(AppContext.BaseDirectory, "SDL3.dll")).FileVersion ?? "?"; }
        catch { return "?"; }
    }

    static string FormatState(HidHideState st) => $"Cloak {st.CloakOn}, Inverse {st.InvOn}\nApps:\n  " + string.Join("\n  ", st.Apps) + "\nHidden devices:\n  " + string.Join("\n  ", st.HiddenDevices);

    static async Task<string> SafeAsync(Func<Task<string>> f) { try { return await f(); } catch (Exception e) { return "error: " + e.Message; } }

    void SelfTest()
    {
        var errs = new List<string>();
        void Expect(bool ok, string what) { if (!ok) errs.Add(what); }
        var native = Profile.Default.Left;
        var o = Engine.Apply(new Vec(0.5, -0.25), native);
        Expect(Math.Abs(o.X - 0.5) < 1e-9 && Math.Abs(o.Y + 0.25) < 1e-9, "native passthrough");
        var q = Engine.Apply(new Vec(0.3, 0.0), native with { Bits = 8 });
        Expect(q.Y == 0, "exact zero");
        Expect(Math.Abs(Engine.Apply(new Vec(1, 0), native with { Bits = 6 }).X - 1) < 1e-9, "full scale at 6 bits");
        var d = Engine.Apply(new Vec(0.05, 0.05), native with { Dead = 0.2 });
        Expect(d.X == 0 && d.Y == 0, "dead zone");
        status.Foreground = errs.Count == 0 ? Ui.Ok : Ui.Err;
        status.Text = errs.Count == 0 ? Loc.T("diag.selftest.ok") : string.Join(", ", errs);
    }
}
