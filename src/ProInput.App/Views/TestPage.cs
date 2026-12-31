using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace ProInput;

/// <summary>What a pad is worth: polling rate, circularity, resolution and linearity, noise, all on what the pad says before any setting; and, apart, the time ProInput itself takes.</summary>
internal sealed class TestPage : Grid
{
    readonly ChipSelector tabs = new([Loc.T("tst.tab.poll"), Loc.T("tst.tab.circle"), Loc.T("tst.tab.line"), Loc.T("tst.tab.noise"), Loc.T("tst.tab.app")], 5);
    readonly PadTest[] tests; readonly MeasurePage own; readonly Border body = new(); readonly TextBlock nopad = Ui.Label(Loc.T("tst.nopad"), 13, true, Ui.Warn);
    readonly TextBox name = new() { MaxLength = 40, MinWidth = 240, Padding = new Thickness(6, 5, 6, 5), Background = Ui.Panel2, Foreground = Ui.Text, BorderBrush = Ui.Line, CaretBrush = Ui.Text }; readonly FlowRow naming; string? key; readonly Session session;

    public TestPage(Session s)
    {
        session = s; TestDesk.Load(); var label = Ui.Label(Loc.T("tst.name"), 13); label.Margin = new Thickness(0, 0, 10, 0); label.VerticalAlignment = VerticalAlignment.Center; naming = Ui.Row(label, name); naming.Margin = new Thickness(0, 0, 0, 8); System.Windows.Automation.AutomationProperties.SetName(name, Loc.T("tst.name")); name.ToolTip = Loc.T("tst.name.hint");
        tests = [new PollingTest(s), new CircleTest(s), new LinearTest(s), new NoiseTest(s)]; own = new MeasurePage(s);
        var head = Ui.Stack(Ui.Title("nav.measure"), Ui.Sub(Loc.T("tst.intro")), new Border { Height = 8 }, Ui.Mark(tabs, "test.tabs"), naming, nopad); nopad.Margin = new Thickness(0, 0, 0, 8);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); RowDefinitions.Add(new RowDefinition()); SetRow(body, 1); Children.Add(head); Children.Add(body);
        tabs.Picked += Open; IsVisibleChanged += (_, _) => { if (!IsVisible) foreach (var t in tests) t.Cancel(); }; Open(0);
        name.TextChanged += (_, _) => { if (filling) return; TestDesk.Rename(session, name.Text); foreach (var t in tests) t.Rename(); }; name.LostKeyboardFocus += (_, _) => TestDesk.Save(); Fill();
    }
    bool filling;
    void Fill() { key = TestDesk.Key(session); filling = true; name.Text = TestDesk.Name(session); filling = false; }

    internal void Open(int i) { foreach (var t in tests) t.Cancel(); tabs.Select(i); body.Child = i < tests.Length ? tests[i] : own; naming.Visibility = UpdateView.If(i < tests.Length); }

    public void Tick(Snapshot s)
    {
        if (key != TestDesk.Key(session)) Fill(); nopad.Visibility = UpdateView.If(!s.Connected && tabs.Selected < tests.Length); if (tabs.Selected < tests.Length) tests[tabs.Selected].Tick(s); else own.Tick(s);
    }
}

/// <summary>One test: its explanation, its choices, a start button, what to do now, and the sheet of the result.</summary>
internal abstract class PadTest : ScrollViewer
{
    protected readonly Session Session; readonly Action stopped; readonly Button start, cancel, save; readonly TextBlock step = Ui.HideEmpty(Ui.Label("", 15, true, Ui.Accent)), hint = Ui.HideEmpty(Ui.Label("", 13)); readonly ProgressBar progress = new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 8) };
    readonly StackPanel choices = new(), extra = new(), about; protected readonly TestSheet Sheet; protected bool Running { get; private set; } bool has;

    protected PadTest(Session s, string key, UIElement graphs)
    {
        Session = s; stopped = () => { Running = false; Say("", ""); Layout(); }; VerticalScrollBarVisibility = ScrollBarVisibility.Auto; Padding = new Thickness(0, 0, 8, 0); Sheet = new TestSheet(graphs);
        start = Ui.Btn(Loc.T("tst.start"), (_, _) => Begin(), true); cancel = Ui.Btn(Loc.T("btn.cancel"), (_, _) => Cancel()); save = Ui.Btn(Loc.T("tst.save"), (_, _) => Sheet.Save());
        // while it runs: only what to do now, so that the graph below fits on the screen
        var now = new DockPanel(); cancel.VerticalAlignment = VerticalAlignment.Center; cancel.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(cancel, Dock.Right); now.Children.Add(cancel); now.Children.Add(Ui.Stack(step, hint));
        about = Ui.Stack(Ui.H2(key + ".title"), Ui.Label(Loc.T(key + ".text"), 13, false, Ui.Muted), new Border { Height = 8 }, choices, Ui.Mark(Ui.Row(start), "test.start"));
        Content = Ui.Stack(Ui.Card(Ui.Stack(about, now, progress)), Sheet, Ui.Mark(Ui.Row(save), "test.save"), new Border { Height = 12 }, extra); Layout();
    }

    /// <summary>Choices made before the test, and those that only change how the result is shown.</summary>
    protected void Before(params UIElement[] e) { foreach (var x in e) choices.Children.Add(x); }
    protected void After(params UIElement[] e) { foreach (var x in e) extra.Children.Add(x); }

    protected abstract int Hz { get; }
    protected abstract void Prepare();
    protected abstract void Feed(double t, Vec l, Vec r);
    /// <summary>After each batch of readings: draws; true = the test is over.</summary>
    protected abstract bool Advance(Snapshot s, double t);
    /// <summary>Fills the sheet; false = nothing usable was measured.</summary>
    protected abstract bool Finish();

    void Begin() { if (!Session.Bridge.Snapshot.Connected) { Ui.Info(Loc.T("cal.asym.nopad")); return; } Session.Bridge.Feed.Begin(stopped, Hz); Running = true; has = false; Prepare(); Layout(); }
    public void Cancel() { if (!Running) return; Session.Bridge.Feed.End(stopped); stopped(); }

    /// <summary>Also while no test runs, for what shows the sticks as they are now.</summary>
    protected virtual void Watch(Snapshot s) { }

    public void Tick(Snapshot s)
    {
        Watch(s); if (!Running) return; if (!s.Connected) { Cancel(); return; }
        Session.Bridge.Feed.Drain((t, l, r) => { if (Running) Feed(t, l, r); }); if (!Advance(s, StickFeed.Now)) return;
        Session.Bridge.Feed.End(stopped); Running = false; Say("", ""); Done(Finish());
    }
    protected void Done(bool good) { has = good; if (!good) Say(Loc.T("tst.failed"), ""); Layout(); if (good) Reveal(); }

    protected void Say(string what, string how, double done = 0) { step.Text = what; hint.Text = how; progress.Value = done; }
    /// <summary>The pad has another name: on the result too.</summary>
    public void Rename() => Sheet.Rename(TestDesk.Name(Session));
    protected static string Percent(double share, string format = "0.0") => (share * 100).ToString(format) + " %";
    protected void Head(string what) => Sheet.Head(what, TestDesk.Name(Session), DateTime.Now);
    void Layout()
    {
        cancel.Visibility = progress.Visibility = UpdateView.If(Running); about.Visibility = UpdateView.If(!Running); start.Content = Loc.T(has ? "tst.again" : "tst.start"); Sheet.Visibility = UpdateView.If(Running || has); extra.Visibility = UpdateView.If(has); save.IsEnabled = has;
        Sheet.Live(Running); if (Running) ScrollToTop();
    }
    /// <summary>The result at the top of the page.</summary>
    void Reveal() { UpdateLayout(); if (Content is Visual v && Sheet.IsVisible) ScrollToVerticalOffset(Sheet.TransformToAncestor(v).Transform(new Point()).Y); }
    protected static ChipSelector Sides() { var c = new ChipSelector([Loc.T("tune.left"), Loc.T("tune.right")], 2); c.Select(0); return c; }
}

internal sealed class PollingTest : PadTest
{
    const double Seconds = 5; readonly PollingCapture capture = new(); readonly PollingView view; double first, reads; int lost; readonly Button apply = Ui.Btn("", (_, _) => { }); readonly TextBlock rate = Ui.Label("", 13); int suggested;

    public PollingTest(Session s) : this(s, new PollingView()) { }
    PollingTest(Session s, PollingView v) : base(s, "tst.poll", v)
    {
        view = v; After(Ui.Card(Ui.Stack(rate, Ui.Row(apply))));
        apply.Click += (_, _) => { if (Session.UpdateProfile(Session.Bridge.Settings with { ReadHz = suggested }, "tuning")) Rate(); };
    }

    // twice the fastest pad, to miss none of its reports; apart from the profile, and only during the test
    protected override int Hz => 16000;
    protected override void Prepare() { capture.Reset(); first = 0; reads = 0; lost = Session.Bridge.Feed.Lost; Head(Loc.T("tst.poll.title")); Say(Loc.T("tst.poll.move"), Loc.T("tst.poll.how")); view.Show([], null); }
    protected override void Feed(double t, Vec l, Vec r) { capture.Feed(t, l, r); if (first == 0 && capture.Count >= 20) { capture.Reset(); first = t; } }      // the first movements start the clock
    protected override bool Advance(Snapshot s, double t)
    {
        if (first == 0) return false; reads = Math.Max(reads, s.Reads); view.Show(capture.Gaps, null); Say(Loc.T("tst.poll.left", Math.Max(0, Math.Ceiling(Seconds - (t - first))).ToString("0")), Loc.T("tst.poll.how"), (t - first) / Seconds); return t - first >= Seconds;
    }
    protected override bool Finish() => capture.Result() is { } r && Show(r, reads, Session.Bridge.Feed.Lost != lost);

    internal bool Show(PollingResult r, double readsPerSecond, bool late)
    {
        Head(Loc.T("tst.poll.title")); view.Show(r.Gaps, r); string Ms(double v) => v.ToString(v < 10 ? "0.000" : "0.0") + " ms";
        Sheet.Tiles((Loc.T("tst.poll.t.rate"), $"{r.MeanHz:0} Hz", Loc.T("tst.poll.u.rate", r.MedianHz.ToString("0"))), (Loc.T("tst.poll.t.mean"), Ms(r.Mean), Loc.T("tst.poll.u.mean", Ms(r.Median))), (Loc.T("tst.poll.t.min"), Ms(r.Min), ""), (Loc.T("tst.poll.t.max"), Ms(r.Max), Loc.T("tst.poll.u.p99", Ms(r.P99))),
            (Loc.T("tst.poll.t.steady"), Percent(r.Steady), Loc.T("tst.poll.u.steady", r.Deviation.ToString("0.000"))), (Loc.T("tst.poll.t.double"), Percent(r.Doubled), Loc.T("tst.poll.u.double")));
        Sheet.Note((late ? "▲ " + Loc.T("tst.poll.late") + "\n" : "") + Loc.T("tst.poll.note", r.Count, readsPerSecond.ToString("0"), readsPerSecond > 0 ? (1000 / readsPerSecond).ToString("0.00") : "?")); measured = r.MedianHz; Rate(); return true;
    }
    double measured;
    void Rate()
    {
        int now = Session.Bridge.Settings.ReadHz; suggested = ReadRate.Recommend(measured) ?? now; bool same = suggested == now;
        rate.Text = Loc.T(same ? "tst.poll.rate.ok" : "tst.poll.rate.other", now, suggested); apply.Content = Loc.T("rate.apply", suggested); apply.Visibility = UpdateView.If(!same);
    }
}

internal sealed class CircleTest : PadTest
{
    readonly ChipSelector side = Sides(), mode, middle, zoom; readonly CircleView raw, own; readonly FrameworkElement ownBox; readonly TextBlock rawName, ownName; CircleCapture pad = new(true), fixedUp = new(true); Vec now; Stick? stick; Outcome? last;
    /// <summary>What was measured, kept so that the way it is shown can change without turning the stick again.</summary>
    internal sealed record Outcome(bool Ring, int Side, Vec[] Pad, Vec PadRest, double Repeat, Vec[]? Fixed, Vec FixedRest);

    public CircleTest(Session s) : this(s, new CircleView(), new CircleView(), Ui.Label(Loc.T("tst.circle.pad"), 13, true), Ui.Label(Loc.T("tst.circle.own"), 13, true), new Grid()) { }
    CircleTest(Session s, CircleView a, CircleView b, TextBlock an, TextBlock bn, Grid g) : base(s, "tst.circle", g)
    {
        (raw, own, rawName, ownName) = (a, b, an, bn); foreach (var n in new[] { an, bn }) { n.TextAlignment = TextAlignment.Center; n.Margin = new Thickness(0, 0, 0, 6); }
        var left = Ui.Stack(an, a); ownBox = Ui.Stack(bn, b); left.Margin = ownBox.Margin = new Thickness(4, 0, 4, 0); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(ownBox, 1); g.Children.Add(left); g.Children.Add(ownBox); box = g;
        mode = new ChipSelector([Loc.T("tst.circle.ring"), Loc.T("tst.circle.edge")], 2); mode.Select(0); middle = new ChipSelector([Loc.T("tst.circle.rest"), Loc.T("tst.circle.fit")], 2); middle.Select(0); zoom = new ChipSelector([Loc.T("tst.circle.real"), "×2", "×5"], 3); zoom.Select(0);
        var what = Ui.Label("", 12, false, Ui.Muted); void Explain() => what.Text = Loc.T(mode.Selected == 0 ? "tst.circle.ring.hint" : "tst.circle.edge.hint"); mode.Picked += _ => Explain(); Explain();
        Before(side, mode, what, new Border { Height = 8 }); middleBox = Ui.Stack(Ui.Label(Loc.T("tst.circle.center"), 12, false, Ui.Muted), middle, Ui.Label(Loc.T("tst.circle.center.hint"), 12, false, Ui.Muted), new Border { Height = 8 });
        After(Ui.Card(Ui.Stack(middleBox, Ui.Label(Loc.T("tst.circle.zoom"), 12, false, Ui.Muted), zoom))); middle.Picked += _ => Draw(); zoom.Picked += _ => Draw();
    }
    readonly StackPanel middleBox; readonly Grid box;

    protected override int Hz => 4000;
    static Vec Fix(Vec v, Stick s) => StickShape.Correct(s.CalX.Apply(v.X), s.CalY.Apply(v.Y), s.Asym, s.Rim);
    /// <summary>The calibration ProInput applies to this stick, null when there is none: nothing to compare.</summary>
    static Stick? Corrected(Session s, int side) { var p = s.Bridge.Calibration.ApplyTo(s.Bridge.Settings); var k = side == 0 ? p.Left : p.Right; foreach (var v in new Vec[] { new(.5, .02), new(-.4, .31), new(.02, -.52), new(.7, .7), new(0, 0) }) { var f = Fix(v, k); if (Math.Abs(f.X - v.X) + Math.Abs(f.Y - v.Y) > 1e-4) return k; } return null; }

    protected override void Prepare()
    {
        bool ring = mode.Selected == 0; pad = new(ring); fixedUp = new(ring); pad.Start(); fixedUp.Start(); stick = Corrected(Session, side.Selected); last = null; Head(Title(ring, side.Selected)); Sheet.Tiles(); Sheet.Note(""); Columns(stick != null);
    }
    static string Title(bool ring, int side) => Loc.T(ring ? "tst.circle.name.ring" : "tst.circle.name.edge") + " — " + Loc.T(side == 0 ? "tune.left" : "tune.right");
    void Columns(bool two) { ownBox.Visibility = UpdateView.If(two); box.ColumnDefinitions[1].Width = two ? new GridLength(1, GridUnitType.Star) : new GridLength(0); rawName.Visibility = UpdateView.If(two); }

    protected override void Feed(double t, Vec l, Vec r) { now = side.Selected == 0 ? l : r; pad.Feed(t, now); if (stick != null) fixedUp.Feed(t, Fix(now, stick)); }
    protected override bool Advance(Snapshot s, double t)
    {
        raw.Track(pad.Live, pad.Center, now); if (stick != null) own.Track(fixedUp.Live, fixedUp.Center, Fix(now, stick));
        if (pad.Phase == CirclePhase.Rest) Say(Loc.T("tst.circle.release"), Loc.T("tst.circle.release.how")); else Say(Loc.T("cal.laps.count", pad.TurnsDone.ToString("0.0"), CircleCapture.Turns), Loc.T(pad.Ring ? "tst.circle.turn.ring" : "tst.circle.turn.edge"), pad.TurnsDone / CircleCapture.Turns);
        return pad.Phase == CirclePhase.Done && (stick == null || fixedUp.Phase == CirclePhase.Done);
    }
    protected override bool Finish() => Show(new(pad.Ring, side.Selected, pad.Outline(), pad.Center, pad.Repeat(), stick == null ? null : fixedUp.Outline(), fixedUp.Center));

    internal bool Show(Outcome o) { last = o; return Draw(); }
    bool Draw()
    {
        if (last is not { } o) return false; bool fit = o.Ring && middle.Selected == 1; double times = zoom.Selected switch { 1 => 2, 2 => 5, _ => 1 }; double? one = o.Ring ? null : 1; middleBox.Visibility = UpdateView.If(o.Ring);
        if (CircleResult.From(o.Pad, o.PadRest, fit, one) is not { } a) return false; var b = o.Fixed == null ? null : CircleResult.From(o.Fixed, o.FixedRest, fit, one); Head(Title(o.Ring, o.Side)); Columns(b != null); double far = 1.02 + times * Math.Max(a.Out, b?.Out ?? 0); raw.Show(a, times, far); if (b != null) own.Show(b, times, far);
        string Two(Func<CircleResult, double> f, string format = "0.0") => b == null ? Percent(f(a), format) : Percent(f(a), format) + " → " + Percent(f(b), format); string under = b == null ? "" : Loc.T("tst.circle.arrow");
        var tiles = new List<(string, string, string)> { (Loc.T("tst.circle.t.mean"), Two(r => r.Mean), under), (Loc.T("tst.circle.t.rms"), Two(r => r.Rms), Loc.T("tst.circle.u.rms")), (Loc.T("tst.circle.t.out"), Two(r => r.Out), under), (Loc.T("tst.circle.t.in"), Two(r => r.In), under) };
        if (o.Ring) { tiles.Add((Loc.T("tst.circle.t.offset"), Two(r => r.Offset), Loc.T("tst.circle.u.offset"))); tiles.Add((Loc.T("tst.circle.t.repeat"), Percent(o.Repeat), Loc.T("tst.circle.u.repeat"))); }
        Sheet.Tiles([.. tiles]); Sheet.Note(Loc.T(o.Ring ? fit ? "tst.circle.note.fit" : "tst.circle.note.ring" : "tst.circle.note.edge") + (b == null ? "\n" + Loc.T("tst.circle.note.nofix") : "")); return true;
    }
}

internal sealed class LinearTest : PadTest
{
    readonly ChipSelector side = Sides(), way; readonly LinearView view; readonly StepsView steps; readonly TextBlock coarse; readonly LinearCapture capture = new(); readonly Button drop = Ui.Btn(Loc.T("tst.mid.drop"), (_, _) => { }), clear = Ui.Btn(Loc.T("tst.mid.clear"), (_, _) => { });
    LinearResult? result;

    public LinearTest(Session s) : this(s, new LinearView(), new StepsView(), Ui.HideEmpty(Ui.Label("", 13, true, Ui.Warn))) { }
    LinearTest(Session s, LinearView v, StepsView st, TextBlock c) : base(s, "tst.line", Ui.Stack(v, c, st))
    {
        (view, steps, coarse) = (v, st, c); c.Margin = new Thickness(0, 10, 0, 8); steps.Visibility = Visibility.Collapsed; way = new ChipSelector([Loc.T("tst.way.0"), Loc.T("tst.way.1"), Loc.T("tst.way.2"), Loc.T("tst.way.3")], 4); way.Select(0); Before(side, way, new Border { Height = 4 });
        drop.Click += (_, _) => { if (last is { } one) Forget(r => ReferenceEquals(r, one)); }; clear.Click += (_, _) => { if (Ui.Confirm(Loc.T("tst.mid.clear.ask"))) Forget(r => (r.Pad, r.Stick, r.Way) == shown); }; After(Ui.Card(Ui.Stack(Ui.Label(Loc.T("tst.mid.text", TestBook.Keep), 12, false, Ui.Muted), Ui.Row(drop, clear))));
    }
    // as many different positions as possible while the stick goes through them
    protected override int Hz => 8000;
    string Title => Loc.T("tst.line.name") + " — " + Loc.T(side.Selected == 0 ? "tune.left" : "tune.right") + ", " + Loc.T("tst.way." + way.Selected).ToLower();
    protected override void Prepare() { result = null; capture.Start(way.Selected); view.Track([]); coarse.Text = ""; steps.Visibility = Visibility.Collapsed; Head(Title); Sheet.Tiles(); Sheet.Middles(""); Sheet.Note(""); }
    protected override void Feed(double t, Vec l, Vec r) { capture.Feed(t, side.Selected == 0 ? l : r); }
    protected override bool Advance(Snapshot s, double t)
    {
        view.Track(capture.Live); string bad = capture.Refused switch { PushFault.Quick => Loc.T("tst.line.fast", capture.Lasted.ToString("0.0")), PushFault.Slow => Loc.T("tst.line.slow", capture.Lasted.ToString("0.0")), PushFault.Short => Loc.T("tst.line.short"), _ => "" };
        Say(Loc.T("tst.line.trip", Math.Min(LinearCapture.Trips, capture.Done + 1), LinearCapture.Trips) + (capture.Elapsed > 0 ? $"  ·  {capture.Elapsed:0.0} s" : "  ·  " + (capture.Rested < LinearCapture.Rest ? Loc.T("tst.line.wait", capture.Rested.ToString("0.0"), LinearCapture.Rest) : Loc.T("tst.line.go"))), (bad == "" ? "" : "▲ " + bad + "\n") + Loc.T("tst.line.how", Loc.T("tst.way." + way.Selected).ToLower()), capture.Done / (double)LinearCapture.Trips); return !capture.Running;
    }
    protected override bool Finish() => capture.Result() is { } r && Show(r);

    internal bool Show(LinearResult r)
    {
        result = r;
        var run = new TestRun(TestDesk.Pad(Session), side.Selected, way.Selected, DateTime.Now, r.Shown.Linearity, r.Real, r.Even, 2 * r.AsLine, r.Sure, TestRun.Now); if (!r.Limited) { TestDesk.Book.Add(run); TestDesk.Save(); }
        Head(Title); view.Show(r.Shown); var odd = r.Coarse(); steps.Show(r.Steps); steps.Visibility = UpdateView.If(odd != null);      // the same everywhere: nothing to look at
        coarse.Text = odd is { } o ? "▲ " + Loc.T("tst.line.coarse", (o.From * 100).ToString("0"), (o.To * 100).ToString("0"), o.Times.ToString("0.0")) : ""; var all = r.Passes.Select(p => p.Linearity).ToArray(); string none = "—", least = r.Limited ? "≥ " : ""; double hole = r.Hole * r.Step;
        string single = (r.Every > 0 ? Loc.T("tst.line.u.every", (r.Every * 1000).ToString("0.00")) + "\n" : "") + Loc.T("tst.line.u.bits", r.Frozen && !r.Limited ? Math.Log2(r.Sure).ToString("0.0") + " – " + r.Bits.ToString("0.0") : Math.Log2(r.Limited ? r.Sure : r.Real).ToString("0.0")) + "\n" + (double.IsNaN(r.Moving) || r.Moving >= r.Real && r.Step >= 2 / r.Real * .99 ? "" : Loc.T("tst.line.u.moving", r.Moving.ToString("#,0")) + "\n") + (r.RealMax - r.RealMin < 1 ? "" : Loc.T("tst.line.u.range", r.RealMin.ToString("#,0"), r.RealMax.ToString("#,0")) + "\n")
            + Loc.T("tst.line.u.asline", (2 * r.AsLine).ToString("#,0"), r.AsLine.ToString("#,0")) + (r.Step <= 0 ? "" : "\n" + Loc.T("tst.line.u.sent", r.PerAxis.ToString("#,0")));
        Sheet.Tiles((Loc.T("tst.line.t.line"), r.Shown.Linearity.ToString("0.0") + " %", Loc.T("tst.line.u.line", all.Min().ToString("0.0"), all.Max().ToString("0.0"))), (Loc.T("tst.line.t.max"), Percent(r.Shown.OffMax), Loc.T("tst.line.u.max", Percent(r.Shown.Off))), (Loc.T("tst.line.t.tremor"), Percent(r.Shown.Tremor), Loc.T("tst.line.u.tremor")),
            (Loc.T("tst.line.t.bits"), least + Span(r.Sure, r.Limited ? r.Sure : r.Real), single), (Loc.T("tst.line.t.even"), least + (r.Group < 2 ? Span(r.Sure, r.Limited ? r.Sure : r.Real) : r.Even.ToString("#,0")), (r.Group < 2 ? "" : Loc.T("tst.line.u.bits", r.EvenBits.ToString("0.0")) + "\n") + (r.Group < 2 ? Loc.T("tst.line.u.alone") : Loc.T("tst.line.u.group", r.Group))),
            (Loc.T("tst.line.t.rest"), double.IsNaN(r.Rest) ? none : r.Hidden ? Loc.T("tst.noise.hidden") : r.Rest == 0 ? Loc.T("tst.line.none.m") : Percent(r.Rest, "0.000"), double.IsNaN(r.Noise) ? "" : Loc.T("tst.line.u.rest", Percent(r.Noise, "0.000"))), (Loc.T("tst.line.t.step"), least != "" ? none : (r.Frozen ? (200 / r.Real).ToString("0.000") + " – " : "") + Percent(2 / r.Sure, "0.000"), r.Step <= 0 ? "" : Loc.T("tst.line.u.step", Percent(r.Step, "0.000"))),
            (Loc.T("tst.line.t.start"), r.Step <= 0 ? none : r.Start == 0 ? Loc.T("tst.line.none") : Percent(r.Start), Loc.T("tst.line.u.start")), (Loc.T("tst.line.t.hole"), r.Step <= 0 ? none : Percent(hole, "0.00"), Loc.T("tst.line.u.hole", (r.HoleAt * 100).ToString("0"))), (Loc.T("tst.line.t.time"), r.Shown.Seconds.ToString("0.0") + " s", Loc.T("tst.line.u.time", r.Passes.Length)));
        Sheet.Note(Loc.T("tst.line.note") + (r.Hidden ? "\n▲ " + Loc.T("tst.line.hidden") : r.Frozen ? "\n▲ " + Loc.T("tst.line.frozen") : "") + (double.IsNaN(r.Rest) ? "\n▲ " + Loc.T("tst.line.norest") : "") + (r.Limited ? "\n▲ " + Loc.T("tst.line.few") : "") + "\n" + Loc.T("tst.line.credit")); last = r.Limited ? null : run; Together(run.Pad, run.Stick, run.Way); return true;
    }

    static string Span(double from, double to) => (from < to * .99 ? from.ToString("#,0") + " – " : "") + to.ToString("#,0");
    TestRun? last; (string Pad, int Stick, int Way) shown;
    /// <summary>The middle of the latest tests of this stick pushed this way.</summary>
    void Together(string pad, int stick, int direction)
    {
        shown = (pad, stick, direction); var all = TestDesk.Book.Of(pad, stick, direction); drop.IsEnabled = last != null; clear.IsEnabled = all.Length > 0; if (all.Length < 2) { Sheet.Middles(""); return; }
        (string, string, string) Tile(string label, Func<TestRun, double> f, string format) { var m = Middle.Of(all.Select(f)); return (Loc.T(label), m.Value.ToString(format), Loc.T("tst.mid.range", m.Min.ToString(format), m.Max.ToString(format))); }
        // a pad frozen at rest: the middle of what is sure and the middle of what is possible
        (string, string, string) Both(string label, Func<TestRun, double> f, bool alone) { double sure = Middle.Of(all.Select(r => r.Sure)).Value, real = Middle.Of(all.Select(f)).Value; var t = Tile(label, f, "#,0"); return !alone || sure >= real * .99 ? t : (t.Item1, Span(sure, real), Loc.T("tst.mid.sure")); }
        Sheet.Middles(Loc.T("tst.mid.title", all.Length), Both("tst.line.t.bits", r => r.Real, true), Both("tst.line.t.even", r => r.Even, all.All(r => r.Even == r.Real)), Tile("tst.mid.asline", r => r.AsLine, "#,0"), Tile("tst.mid.line", r => r.Linearity, "0.0"));
    }
    void Forget(Predicate<TestRun> which) { TestDesk.Book.Runs.RemoveAll(which); TestDesk.Save(); last = null; Together(shown.Pad, shown.Stick, shown.Way); }
}
