using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
namespace RLInputLab;

/// <summary>Guided two-step calibration (rest → big circles) with live gate polygon and a clear result.</summary>
internal sealed class CalibrationPage : Grid
{
    readonly Session session;
    readonly CalibrationSession cal = new();
    readonly StickView lv = new(), rv = new();
    readonly TextBlock stepTitle = Ui.Label("", 16, true), stepDesc = Ui.Label("", 13, false, Ui.Muted), result = Ui.Label("", 13), warn = Ui.Label("", 13, false, Ui.Warn);
    readonly ProgressBar progress = new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 8) };
    readonly Button start, apply, reset, undoBtn;
    readonly CheckBox applyDead;
    readonly Stopwatch clock = Stopwatch.StartNew();

    public CalibrationPage(Session s)
    {
        session = s;
        start = Ui.Btn(Loc.T("cal.start"), (_, _) => { if (!session.Bridge.Snapshot.Connected) return; cal.Start(clock.Elapsed.TotalSeconds); warn.Text = ""; result.Text = ""; Update(); }, true);
        apply = Ui.Btn(Loc.T("btn.apply"), (_, _) => Apply(), true); apply.Visibility = System.Windows.Visibility.Collapsed;
        reset = Ui.Btn(Loc.T("cal.reset"), (_, _) => ResetCal());
        undoBtn = Ui.Btn(Loc.T("btn.undo"), (_, _) => { if (session.UndoLast()) { result.Text = Loc.T("cal.undone"); undoBtn!.Visibility = System.Windows.Visibility.Collapsed; } });
        undoBtn.Visibility = System.Windows.Visibility.Collapsed;
        applyDead = new CheckBox { Content = Loc.T("cal.applydead"), IsChecked = true, Margin = new Thickness(0, 8, 0, 8), Visibility = System.Windows.Visibility.Collapsed };

        var views = new Grid();
        views.ColumnDefinitions.Add(new ColumnDefinition()); views.ColumnDefinitions.Add(new ColumnDefinition());
        SetColumn(rv, 1); views.Children.Add(lv); views.Children.Add(rv);

        var page = Ui.Stack(Ui.Title("cal.title"), Ui.Sub(Loc.T("cal.intro")), new Border { Height = 12 },
            Ui.Card(Ui.Stack(stepTitle, stepDesc, progress, views)),
            Ui.Card(Ui.Stack(result, warn, applyDead, Ui.Row(start, apply, reset, undoBtn))));
        Children.Add(Ui.Scroll(page));
        Update();
    }

    void Update()
    {
        switch (cal.Phase)
        {
            case CalPhase.Idle: stepTitle.Text = Loc.T("cal.title"); stepDesc.Text = Loc.T("cal.intro"); progress.Value = 0; break;
            case CalPhase.Center: stepTitle.Text = Loc.T("cal.step1"); stepDesc.Text = Loc.T("cal.step1.desc"); break;
            case CalPhase.Range: stepTitle.Text = Loc.T("cal.step2"); stepDesc.Text = Loc.T("cal.step2.desc"); break;
            case CalPhase.Done: stepTitle.Text = "✔ " + Loc.T("cal.done"); stepDesc.Text = ""; progress.Value = 1; break;
        }
        bool running = cal.Phase is CalPhase.Center or CalPhase.Range;
        start.IsEnabled = !running; apply.Visibility = applyDead.Visibility = cal.Phase == CalPhase.Done ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        if (cal.Phase == CalPhase.Done) ShowResult();
    }

    void ShowResult()
    {
        string Line(string name, StickCalResult? r) => r == null ? "" :
            $"{name}: {Loc.T("cal.center")} X {r.X.Center * 100:+0.0;-0.0;0.0} % / Y {r.Y.Center * 100:+0.0;-0.0;0.0} %   ·   {Loc.T("cal.noise")} {r.Noise * 100:0.0} %   ·   {Loc.T("cal.recdead")} {r.RecommendedDead * 100:0.#} %";
        result.Text = Line(Loc.T("tune.left"), cal.Left) + "\n" + Line(Loc.T("tune.right"), cal.Right);
        var msgs = new List<string>();
        if (cal.Left is { CenterStable: false } || cal.Right is { CenterStable: false }) msgs.Add(Loc.T("cal.unstable"));
        if (cal.Left is { RangeOk: false } || cal.Right is { RangeOk: false }) msgs.Add(Loc.T("cal.rangebad"));
        warn.Text = string.Join("\n", msgs);
    }

    void Apply()
    {
        var p = CalibrationSession.Apply(session.Bridge.Settings, cal.Left, cal.Right, applyDead.IsChecked == true);
        session.UpdateProfile(p, "calibration", undoable: true);     // an edit of the working profile: it is marked as modified, not silently saved as if it were loaded
        result.Text = "✔ " + Loc.T("cal.applied"); warn.Text = ""; cal.Cancel(); Update(); undoBtn.Visibility = System.Windows.Visibility.Visible;
    }

    void ResetCal()
    {
        var p = session.Bridge.Settings;
        bool has = p.Left.X != null || p.Left.Y != null || p.Right.X != null || p.Right.Y != null;
        if (has && !Ui.Confirm(Loc.T("cal.reset.confirm"))) return;
        p = p with { Left = p.Left with { X = null, Y = null }, Right = p.Right with { X = null, Y = null } };
        session.UpdateProfile(p, "calibration", undoable: true); result.Text = "✔ " + Loc.T("cal.reset.done"); undoBtn.Visibility = System.Windows.Visibility.Visible;
    }

    public void Tick(Snapshot s)
    {
        var before = cal.Phase;
        if (cal.Phase is CalPhase.Center or CalPhase.Range)
        {
            if (!s.Connected) { cal.Cancel(); Update(); return; }
            cal.Feed(clock.Elapsed.TotalSeconds, s.Raw.L, s.Raw.R); progress.Value = cal.Progress;
            if (cal.Phase != before) Update();
        }
        bool showGate = cal.Phase is CalPhase.Range or CalPhase.Done;
        lv.Set(s.Raw.L, s.Raw.L, 0, showGate ? cal.GateLeft : null, false);
        rv.Set(s.Raw.R, s.Raw.R, 0, showGate ? cal.GateRight : null, false);
    }
}
