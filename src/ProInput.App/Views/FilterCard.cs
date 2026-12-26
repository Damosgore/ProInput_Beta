using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>Calibration page, advanced mode only: the tremble filter and the rebound filter of each stick. They belong to the pad, so they are kept with its calibration.</summary>
internal sealed class FilterCard : Border
{
    readonly Session session; readonly Action changed; readonly Action stop;
    readonly TextBlock none = Ui.Label("", 13, false, Ui.Warn), snapText = Ui.Label("", 13), snapStep = Ui.Label("", 14, true, Ui.Accent);
    readonly CheckBox[] steady = new CheckBox[2], snap = new CheckBox[2]; readonly LabeledSlider[] limit = new LabeledSlider[2]; readonly TextBlock[] noise = [Ui.Label("", 12, false, Ui.Muted), Ui.Label("", 12, false, Ui.Muted)], rebound = [Ui.Label("", 12, false, Ui.Muted), Ui.Label("", 12, false, Ui.Muted)];
    readonly Button measure, cancel; readonly StackPanel body; readonly SnapCapture[] capture = [new(), new()]; bool measuring;
    // the sticks from very close: what trembles, and what the filter leaves of it. Shown while nothing else is being measured
    readonly MicroView[] micro = [new(), new()]; readonly TrembleWatch[] watch = [new(), new()]; readonly TextBlock[] figures = [Ui.Label("", 12), Ui.Label("", 12)], verdict = [Ui.Label("", 13, true), Ui.Label("", 13, true)]; readonly Button[] advised = new Button[2];
    readonly Action stopView; bool viewing;
    readonly System.Windows.Threading.DispatcherTimer later = new() { Interval = TimeSpan.FromMilliseconds(200) }; int moved = -1;

    public FilterCard(Session s, Action onChanged)
    {
        session = s; changed = onChanged; stop = () => { measuring = false; Refill(); }; stopView = () => viewing = false;
        IsVisibleChanged += (_, _) => { if (!IsVisible) EndView(); };
        measure = Ui.Btn(Loc.T("flt.snap.measure"), (_, _) => Begin(), true); cancel = Ui.Btn(Loc.T("btn.cancel"), (_, _) => { session.Bridge.Feed.End(stop); stop(); });
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition()); var grid2 = new Grid(); grid2.ColumnDefinitions.Add(new ColumnDefinition()); grid2.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 2; i++)
        {
            int side = i; string name = Loc.T(i == 0 ? "tune.left" : "tune.right");
            steady[i] = Ui.Check(name, false, on => Edit(side, f => f with { Steady = on, Threshold = on && f.Threshold == 0 ? Advised(side) : f.Threshold }));
            advised[i] = Ui.Btn("", (_, _) => Edit(side, f => f with { Steady = true, Threshold = Advised(side) })); figures[i].FontFamily = new System.Windows.Media.FontFamily("Consolas"); verdict[i].MinHeight = 36;
            limit[i] = new LabeledSlider(Loc.T("flt.steady.limit"), 0, .02, .002, v => (v * 100).ToString("0.00") + " %", .0005, null, StickFilter.MostThreshold);
            limit[i].Changed += () => { moved = side; later.Stop(); later.Start(); };
            snap[i] = Ui.Check(name, false, on => Edit(side, f => f with { Snap = on }));
            var a = Ui.Stack(steady[i], micro[i], figures[i], verdict[i], limit[i], noise[i], Ui.Row(advised[i])); var b = Ui.Stack(snap[i], rebound[i]); a.Margin = b.Margin = new Thickness(0, 0, i == 0 ? 16 : 0, 0);
            Grid.SetColumn(a, i); Grid.SetColumn(b, i); grid.Children.Add(a); grid2.Children.Add(b);
        }
        later.Tick += (_, _) => { later.Stop(); int side = moved; moved = -1; if (side >= 0) { double v = limit[side].Value; Edit(side, f => f with { Threshold = v, Steady = f.Steady && v > 0 }); } };
        body = Ui.Stack(Ui.Label(Loc.T("flt.steady"), 14, true), Ui.Sub(Loc.T("flt.steady.desc")), new Border { Height = 6 }, Ui.Label(Loc.T("flt.view.how"), 13), new Border { Height = 6 }, grid, new Border { Height = 14 },
            Ui.Label(Loc.T("flt.snap"), 14, true), Ui.Sub(Loc.T("flt.snap.desc")), new Border { Height = 6 }, Ui.Row(measure, cancel), snapStep, snapText, grid2);
        foreach (var t in new[] { none, snapText, snapStep, noise[0], noise[1], rebound[0], rebound[1] }) Ui.HideEmpty(t);
        var card = Ui.Card(Ui.Stack(Ui.H2("flt.title"), Ui.Sub(Loc.T("flt.intro")), none, new Border { Height = 8 }, body)); Child = card;
        session.ModeChanged += () => Dispatcher.BeginInvoke(Refill); Refill();
    }

    StickCal Cal(int side) => session.Bridge.Calibration.Side(side);
    /// <summary>What ticking the box sets: the advised threshold, one step when the pad hardly trembles, 0.2 % when it was never measured.</summary>
    double Advised(int side) => Cal(side).Tremble == null ? .002 : Math.Max(.0005, Advice(side));
    double Advice(int side) => StickFilter.Recommended(Cal(side).Tremble ?? 0);
    void Edit(int side, Func<StickFilter, StickFilter> f)
    {
        var c = session.Bridge.Calibration; var next = c.WithSide(side, c.Side(side) with { Filter = f(c.Side(side).Filter ?? new()) });
        if (session.EditCalibration(next, false) is { } err) Ui.Error(Loc.T("cal.saveerror", err)); changed(); Refill();
    }

    public void Refill()
    {
        Visibility = UpdateView.If(session.Settings.AdvancedMode); bool can = session.ActiveCalibration.Entry != null;
        none.Text = can ? "" : Loc.T("flt.nocal"); body.IsEnabled = can;
        measure.Visibility = UpdateView.If(!measuring); cancel.Visibility = snapStep.Visibility = UpdateView.If(measuring); if (!measuring) snapText.Text = "";
        for (int i = 0; i < 2; i++)
        {
            var c = Cal(i); var f = c.Filter ?? new(); string P(double v, string format = "0.0") => (v * 100).ToString(format) + " %";
            steady[i].IsChecked = f.Steady; limit[i].IsEnabled = f.Steady; if (moved != i) limit[i].SetSilently(f.Threshold);
            noise[i].Text = !can ? "" : c.Tremble is not { } n ? Loc.T("flt.steady.unknown") : n < StickFilter.Negligible ? Loc.T("flt.steady.useless", P(n, "0.00")) : Loc.T("flt.steady.noise", P(n, "0.00"), P(StickFilter.Recommended(n), "0.00"));
            double best = Advice(i); advised[i].Content = Loc.T("flt.steady.use", P(best, "0.00")); advised[i].Visibility = UpdateView.If(can && best > 0 && Math.Abs(f.Threshold - best) > 1e-9);
            // offered only when the dead zone does not already hide the rebound; still shown while it is on
            double dead = (i == 0 ? session.Bridge.Settings.Left : session.Bridge.Settings.Right).Dead; bool hiddenAlready = f.Peak > 0 && f.Peak <= dead, useful = f.Peak > .01 && !hiddenAlready;
            snap[i].Visibility = UpdateView.If(can && (useful || f.Snap)); snap[i].IsChecked = f.Snap;
            rebound[i].Text = !can ? "" : Loc.T(i == 0 ? "tune.left" : "tune.right") + " : " + (f.PeakMs == 0 && f.Peak == 0 ? Loc.T("flt.snap.unknown") : f.Peak <= .01 ? Loc.T("flt.snap.absent") : Loc.T(hiddenAlready ? "flt.snap.hidden" : "flt.snap.result", P(f.Peak), f.PeakMs.ToString("0"), P(dead)));
        }
    }

    void Begin()
    {
        if (!session.Bridge.Snapshot.Connected) { Ui.Info(Loc.T("cal.asym.nopad")); return; }
        for (int i = 0; i < 2; i++) capture[i].Begin(new(Cal(i).X?.Center ?? 0, Cal(i).Y?.Center ?? 0), Cal(i).Tremble ?? .002);
        session.Bridge.Feed.Begin(stop, 2000); measuring = true; snapStep.Text = Loc.T("flt.snap.step"); Refill();
    }

    void EndView() { if (!viewing) return; session.Bridge.Feed.End(stopView); viewing = false; }

    void View(Snapshot s)
    {
        if (!s.Connected || !IsVisible || !body.IsEnabled) { EndView(); return; }
        if (!viewing) { if (!session.Bridge.Feed.Idle) return; session.Bridge.Feed.Begin(stopView); viewing = true; foreach (var w in watch) w.Reset(); }
        double On(int i) => steady[i].IsChecked == true ? limit[i].Value : 0; double a = On(0), b = On(1), last = 0;
        session.Bridge.Feed.Drain((t, l, r) => { watch[0].Feed(t, l, a); watch[1].Feed(t, r, b); last = t; });
        for (int i = 0; i < 2; i++) { watch[i].Look(last); Draw(i, On(i)); }
    }

    /// <summary>One stick: the raw position and its trail, the filtered one, the threshold around it, and the figures.</summary>
    void Draw(int i, double threshold)
    {
        var w = watch[i]; var rest = new Vec(Cal(i).X?.Center ?? 0, Cal(i).Y?.Center ?? 0);
        micro[i].Show(new(w.Settled ? w.Centre : w.Raw, w.Settled ? w.Range : .05, w.Raw, w.Out, [.. w.Trail], threshold > 0 && w.Settled ? (w.Out, threshold, false, Ui.Muted) : null));
        static string N(double v) => (v * 100).ToString("+0.000;-0.000; 0.000").PadLeft(8) + " %"; figures[i].Text = $"X {N(w.Raw.X)} → {N(w.Out.X)}\nY {N(w.Raw.Y)} → {N(w.Out.Y)}";
        static string P(double v) => (v * 100).ToString("0.00") + " %"; bool held = CenterReturns.Dist(w.Centre, rest) > .05;
        (verdict[i].Text, verdict[i].Foreground) = !w.Settled ? (Loc.T("flt.view.moving"), Ui.Muted)
            : w.Quiet ? ("✔ " + Loc.T(w.Before == 0 ? "flt.view.none" : "flt.view.quiet", P(w.Before)), Ui.Ok)
            : (Loc.T(threshold > 0 ? "flt.view.figures" : "flt.view.off", P(w.Before), P(w.After)) + (held ? "\n" + Loc.T("flt.view.held") : ""), threshold > 0 && w.After > 0 ? Ui.Warn : Ui.Text);
    }

    public void Tick(Snapshot s)
    {
        if (!measuring) { View(s); return; }
        if (!s.Connected) { session.Bridge.Feed.End(stop); stop(); return; }
        session.Bridge.Feed.Drain((t, l, r) => { capture[0].Feed(t, l); capture[1].Feed(t, r); });
        snapText.Text = Loc.T("tune.left") + " : " + Sides(capture[0]) + "\n" + Loc.T("tune.right") + " : " + Sides(capture[1]);
        if (!capture[0].Complete || !capture[1].Complete) return;
        session.Bridge.Feed.End(stop); measuring = false; var c = session.Bridge.Calibration;
        for (int i = 0; i < 2; i++) c = c.WithSide(i, c.Side(i) with { Filter = (c.Side(i).Filter ?? new()) with { Peak = Math.Round(capture[i].Peak, 4), PeakMs = Math.Max(1, Math.Round(capture[i].PeakMs, 1)) } });
        Log.Info($"Rebound measured: left {capture[0].Peak:0.000} for {capture[0].PeakMs:0} ms, right {capture[1].Peak:0.000} for {capture[1].PeakMs:0} ms");
        if (session.EditCalibration(c, false) is { } err) Ui.Error(Loc.T("cal.saveerror", err)); changed(); Refill();
    }
    internal static string Sides(SnapCapture c) => string.Join("   ", new[] { "→", "↑", "←", "↓" }.Select((a, i) => $"{a} {c.Counts[i]}/{SnapCapture.Each}")) + (c.Refused >= 0 ? "   ▲ " + new[] { "→", "↑", "←", "↓" }[c.Refused] + " " + Loc.T(c.TooSoon ? "flt.snap.soon" : "flt.snap.slow") : c.Complete ? "   ✔" : "");
}
