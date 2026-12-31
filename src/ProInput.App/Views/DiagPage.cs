using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>Visibility check from a game's point of view, auto-fix, HidHide undo, support report, engine self-test, log.</summary>
internal sealed class DiagPage : Grid
{
    readonly Session session;
    readonly TextBlock verdict = Ui.Label("", 14, true), detail = Ui.Label("", 12, false, Ui.Muted), status = Ui.Label("", 12, false, Ui.Ok);
    readonly TextBox log = new() { IsReadOnly = true, Height = 220, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly Button check, fix; readonly HealthCard health;
    ProbeResult? lastProbe; VisibilityVerdict? lastVerdict;

    public DiagPage(Session s)
    {
        session = s; health = new HealthCard(s); Ui.Mark(health, "diag.health");
        check = Ui.Btn(Loc.T("diag.check"), async (_, _) => await Check(), true);
        fix = Ui.Btn(Loc.T("diag.fix"), async (_, _) => await Fix()); fix.Visibility = System.Windows.Visibility.Collapsed;
        var restore = Ui.Btn(Loc.T("diag.restore"), async (_, _) => await Restore());
        var report = Ui.Btn(Loc.T("diag.report"), async (_, _) => await Report());
        var recovery = Ui.Btn(Loc.T("diag.recovery"), (_, _) => { try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--recovery") { UseShellExecute = true }); } catch (Exception e) { status.Text = e.Message; } });
        var self = Ui.Btn(Loc.T("diag.selftest"), (_, _) => SelfTest());
        var uninstall = Ui.Btn(Loc.T("diag.uninstall"), (_, _) => { if (!Components.LaunchHidMaestroUninstall()) status.Text = Loc.T("comp.nofile"); });

        var page = Ui.Stack(Ui.Title("diag.title"), new Border { Height = 10 },
            Ui.Card(Ui.Stack(Ui.Label(Loc.T("diag.check.desc"), 13, false, Ui.Muted), new Border { Height = 8 }, Ui.Row(Ui.Mark(check, "diag.check"), fix), verdict, detail)),
            health,
            Ui.Card(Ui.Stack(Ui.Row(Ui.Mark(restore, "diag.restore"), Ui.Mark(report, "diag.report")), new Border { Height = 4 }, Ui.Row(self, uninstall, Ui.Mark(recovery, "diag.recovery")), status, new Border { Height = 8 },
                Ui.Check(Loc.T("diag.autoreport"), s.Settings.AutoReport, v => session.SaveSettings(x => x with { AutoReport = v }), Loc.T("diag.autoreport.hint")))),
            Ui.Card(Ui.Stack(Ui.H2("diag.log"), log)));
        Children.Add(Ui.Scroll(page));
        log.Text = string.Join(Environment.NewLine, Log.Recent());
        Log.Line += OnLog;
        Unloaded += (_, _) => Log.Line -= OnLog;
    }

    public void Tick(Snapshot s) => health.Tick(s);

    void OnLog(string line) => Dispatcher.BeginInvoke(() => { log.AppendText(line + Environment.NewLine); log.ScrollToEnd(); });

    void Show(VisibilityVerdict v, ProbeResult p)
    {
        lastProbe = p; lastVerdict = v;
        (verdict.Text, verdict.Foreground) = v switch
        {
            VisibilityVerdict.Ok => ("✔ " + Loc.T("diag.ok"), Ui.Ok),
            VisibilityVerdict.StillVisible => ("✖ " + Loc.T("diag.still"), Ui.Err),
            VisibilityVerdict.Leftover => ("▲ " + Session.LeftoverText.What, Ui.Warn),
            VisibilityVerdict.Unknown => ("• " + Loc.T("diag.unknown"), Ui.Warn),
            _ => ("• " + Loc.T("diag.virtmissing"), Ui.Warn),
        };
        detail.Text = Loc.T("diag.xinput", p.XInput.Count) + "\n" + Loc.T("diag.joys", string.Join(" | ", p.Joysticks.Select(j => j.ToString()))) + (VisibilityCheck.RawSees(p, session.Bridge.Current?.Signature ?? new PadSignature(0, 0, ""), session.Bridge.ActivePad) is { } raw ? "\n" + Loc.T(raw ? "diag.raw.seen" : "diag.raw.none") : "") + (v == VisibilityVerdict.Leftover ? "\n" + Session.LeftoverText.How : "");
        fix.Visibility = v == VisibilityVerdict.StillVisible && session.HidHide != null || v == VisibilityVerdict.Leftover ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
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
        status.Foreground = Ui.Ok; status.Text = "";
        var (v, p) = await session.CheckDetailedAsync(); Show(v, p); if (v != VisibilityVerdict.Leftover) status.Text = Loc.T("diag.fixdone");
    });

    Task Restore() => Run(async () =>
    {
        bool did = await session.RestoreHidHideAsync(reopen: true);
        status.Foreground = Ui.Ok; status.Text = Loc.T(did ? "diag.restored" : "diag.nothing");
    });

    Task Report() => Run(async () =>
    {
        string visibility = lastProbe == null ? "not run" : $"{lastVerdict}\nXInput {lastProbe.XInput.Count}\n" + string.Join("\n", lastProbe.Joysticks.Select(j => j.ToString())) + "\nRaw Input\n" + (lastProbe.Raw is { } raw ? string.Join("\n", raw.Select(x => $"{x.Count}  {x.Name}")) : "not known");
        var Sections = await ReportBuilder.CollectAsync(session, visibility);
        // Nothing is written or sent before the person has seen the report: anonymised by default, a detailed version and the profile only on request.
        var win = new ReportPreviewWindow((detailed, profile) => DiagnosticReport.Build(Sections(profile), detailed)) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true && win.SavedPath != null)
        {
            status.Foreground = Ui.Ok; status.Text = Loc.T("diag.reportdone", win.SavedPath);
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + win.SavedPath + "\""); } catch (Exception e) { Log.Handled("Opening the report folder", e); }
        }
    });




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
