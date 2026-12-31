using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace ProInput;

/// <summary>Nobody touches the pad for ten seconds: the noise of its four axes, on the same scale.</summary>
internal sealed class NoiseTest : PadTest
{
    readonly NoiseCapture capture = new(); readonly NoiseView view; int lost; NoiseResult? result; readonly HeldCard held = new();

    public NoiseTest(Session s) : this(s, new NoiseView()) { }
    NoiseTest(Session s, NoiseView v) : base(s, "tst.noise", v) { view = v; Before(held); }

    // as in the resolution test: the figures can be compared
    protected override int Hz => 8000;
    protected override void Prepare() { lost = Session.Bridge.Feed.Lost; result = null; capture.Start(); view.Track(capture); Head(Loc.T("tst.noise.title")); Sheet.Tiles(); Sheet.Note(""); }
    protected override void Feed(double t, Vec l, Vec r) { capture.Feed(t, l, r); }
    protected override bool Advance(Snapshot s, double t)
    {
        view.Track(capture); double left = Math.Ceiling(NoiseCapture.Seconds - capture.Elapsed);
        Say(Loc.T("tst.noise.left", left.ToString("0")), (capture.Moved ? "▲ " + Loc.T("tst.noise.moved") + "\n" : "") + Loc.T("tst.noise.how"), capture.Elapsed / NoiseCapture.Seconds); return !capture.Running;
    }
    protected override bool Finish() => capture.Result() is { } r && Show(r, Session.Bridge.Feed.Lost != lost);

    protected override void Watch(Snapshot s) { if (held.Visibility == Visibility.Visible) held.Show(s.Raw.L, s.Raw.R); }

    static string Axis(int axis) => Loc.T("tst.noise.axis." + axis);
    internal bool Show(NoiseResult r, bool late)
    {
        result = r; held.Visibility = UpdateView.If(r.AnyHidden || r.AnyHeld); var loud = r.Loudest(); Head(Loc.T("tst.noise.title")); view.Show(capture, loud?.Axis ?? -1);
        (string, string, string) Tile(NoiseAxis a, int i)
        {
            var under = new List<string>(); if (a.Real > 0) { under.Add(Loc.T("tst.noise.u.real", a.Real.ToString("#,0"))); if (r.Group > 1) under.Add(Loc.T("tst.noise.u.even", a.Even.ToString("#,0"))); }
            if (a.Held) under.Add(Loc.T("tst.noise.u.held", (Math.Abs(a.Center) * 100).ToString("0"))); if (a.Hidden) return (Axis(i), Loc.T("tst.noise.hidden"), Loc.T("tst.noise.u.hidden"));
            under.Add(Loc.T("tst.noise.u.reach", Percent(a.Reach, "0.00"))); if (a.Share > 0) under.Add(Loc.T("tst.noise.u.tone", (Math.Round(a.Tone / 5) * 5).ToString("0"), Percent(a.Share, "0"))); return (Axis(i), a.Each > 0 ? Percent(a.Each, "0.000") : Loc.T("tst.line.none.m"), string.Join('\n', under));
        }
        Sheet.Tiles([.. r.Axes.Select(Tile)]);
        Sheet.Note((late ? "▲ " + Loc.T("tst.poll.late") + "\n" : "") + (loud is { } o ? "▲ " + Loc.T("tst.noise.loud", Axis(o.Axis), o.Times.ToString("0.0")) + "\n" : "") + (r.AnyHidden ? "▲ " + Loc.T("tst.noise.zone") + "\n" : r.Axes.All(a => a.Each == 0) ? "▲ " + Loc.T("tst.noise.frozen") + "\n" : "") + (r.Axes.Any(a => a.Share > 0) ? Loc.T("tst.noise.tone") + "\n" : "") + (r.AnyHeld ? Loc.T("tst.noise.held") + "\n" : "") + Loc.T("tst.noise.note")); return true;
    }
}

/// <summary>How to measure a pad whose dead zone cannot be turned off: a rubber band holds the sticks a little away from the centre. Shows where each axis is, to place it.</summary>
internal sealed class HeldCard : Border
{
    readonly TextBlock[] axes = [.. Enumerable.Range(0, 4).Select(_ => Ui.Label("", 13, true))];

    public HeldCard()
    {
        Visibility = Visibility.Collapsed; var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) }; foreach (var a in axes) { a.Margin = new Thickness(0, 2, 8, 2); grid.Children.Add(a); }
        Child = Ui.Stack(Ui.Label(Loc.T("tst.held.title"), 14, true), Ui.Label(Loc.T("tst.held.text", HeldStick.From * 100, HeldStick.To * 100), 13, false, Ui.Muted), grid);
        Background = Ui.Panel2; CornerRadius = new CornerRadius(8); Padding = new Thickness(12); Margin = new Thickness(0, 0, 0, 10);
    }

    public void Show(Vec l, Vec r)
    {
        double[] v = [l.X, l.Y, r.X, r.Y];
        for (int i = 0; i < 4; i++) { bool good = HeldStick.Good(v[i]); axes[i].Text = (good ? "✔ " : "○ ") + Loc.T("tst.noise.axis." + i) + " : " + (Math.Abs(v[i]) * 100).ToString("0.0") + " %"; axes[i].Foreground = good ? Ui.Ok : Ui.Muted; }
    }
}

/// <summary>One lane for each axis, all on the same scale: the thicker the trace, the more noise. The scale grows only for a noisy pad, so that the pictures of most pads can be laid side by side.</summary>
internal sealed class NoiseView : TestGraph
{
    const double Lane = 58, Top = 26, Foot = 24, Names = 128, Least = .003; NoiseCapture? from; int loud = -1;

    public void Track(NoiseCapture c) { from = c; loud = -1; InvalidateVisual(); }
    public void Show(NoiseCapture c, int loudest) { from = c; loud = loudest; InvalidateVisual(); }

    protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 700 : a.Width, Top + 4 * Lane + Foot);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, right = w - 16, left = Names, wide = right - left; if (wide < 80) return; dc.DrawRoundedRectangle(Ui.Bg, null, new Rect(0, 0, w, ActualHeight), 8, 8); var grid = Line(Ui.Line, 1); int n = from?.Filled ?? 0; double most = Least;
        if (from != null) for (int i = 0; i < 4; i++) { double c = from.Center(i); for (int k = 0; k < n; k++) { var (low, high) = from.Trace[i][k]; most = Math.Max(most, Math.Max(high - c, c - low)); } }
        double scale = Round(most); Write(dc, Loc.T("tst.noise.scale", (scale * 100).ToString("0.00##")), 11.5, Ui.Muted, right, 6, 1);
        for (int s = 0; s <= 10; s += 2) { double x = left + wide * s / 10; dc.DrawLine(grid, new(x, Top), new(x, Top + 4 * Lane)); Write(dc, s + " s", 11, Ui.Muted, x, Top + 4 * Lane + 5, s == 10 ? 1 : .5); }
        for (int i = 0; i < 4; i++)
        {
            double y = Top + (i + .5) * Lane, half = Lane / 2 - 5; bool strong = i == loud; var ink = strong ? Over : Ui.Accent; if (i > 0) dc.DrawLine(grid, new(12, y - Lane / 2), new(right, y - Lane / 2));
            dc.DrawLine(grid, new(left, y), new(right, y)); Write(dc, Loc.T("tst.noise.axis." + i), 12, strong ? ink : Ui.Text, 12, y, 0, .5, strong); if (from == null || n < 2) continue;
            // at least one pixel thick: a pad without noise draws a thin line
            double c = from.Center(i); Point At(int k, double v, double off) => new(left + wide * (k + .5) / NoiseCapture.Columns, y - Math.Clamp((v - c) / scale, -1, 1) * half + off);
            var edge = new Point[2 * n]; for (int k = 0; k < n; k++) { edge[k] = At(k, from.Trace[i][k].High, -.6); edge[2 * n - 1 - k] = At(k, from.Trace[i][k].Low, .6); }
            dc.DrawGeometry(ink, null, Path(edge, true));
        }
    }
}
