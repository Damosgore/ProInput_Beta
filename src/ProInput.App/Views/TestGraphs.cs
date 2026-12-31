using System.Globalization;
using System.Windows;
using System.Windows.Media;
namespace ProInput;

/// <summary>What the graphs of the Test tab share: beyond the reference line in one colour, short of it in another, and the wider the colour the bigger the defect.</summary>
internal abstract class TestGraph : FrameworkElement
{
    protected static readonly Typeface Face = new("Segoe UI");
    protected static SolidColorBrush Tint(Brush b, byte alpha) { var c = ((SolidColorBrush)b).Color; var t = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); t.Freeze(); return t; }
    /// <summary>Beyond the reference, and short of it.</summary>
    public static Brush Over => Ui.Warn;
    public static Brush Under { get { var b = new SolidColorBrush(Zones.Axis); b.Freeze(); return b; } }
    protected static Pen Line(Brush b, double width, bool dash = false) { var p = new Pen(b, width) { LineJoin = PenLineJoin.Round }; if (dash) p.DashStyle = new DashStyle([4, 4], 0); p.Freeze(); return p; }

    /// <summary><paramref name="ax"/>, <paramref name="ay"/>: which part of the text is at the point (0 = left or top, 1 = right or bottom).</summary>
    protected void Write(DrawingContext dc, string text, double size, Brush color, double x, double y, double ax = 0, double ay = 0, bool bold = false)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip); if (bold) t.SetFontWeight(FontWeights.SemiBold);
        dc.DrawText(t, new Point(x - t.Width * ax, y - t.Height * ay));
    }
    protected static StreamGeometry Path(IReadOnlyList<Point> p, bool closed)
    {
        var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(p[0], closed, closed); c.PolyLineTo([.. p.Skip(1)], true, true); }
        g.Freeze(); return g;
    }
    /// <summary>The surface between two outlines.</summary>
    protected static StreamGeometry Between(IReadOnlyList<Point> a, IReadOnlyList<Point> b)
    {
        var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var c = g.Open()) { c.BeginFigure(a[0], true, true); c.PolyLineTo([.. a.Skip(1)], false, false); c.BeginFigure(b[0], true, true); c.PolyLineTo([.. b.Skip(1)], false, false); }
        g.Freeze(); return g;
    }
    /// <summary>A round value for the top of a scale.</summary>
    protected static double Round(double v) { double p = Math.Pow(10, Math.Floor(Math.Log10(v))); foreach (double k in new[] { 1, 1.5, 2, 3, 4, 5, 8 }) if (v <= k * p) return k * p; return 10 * p; }
}

/// <summary>The outline of a stick against a perfect circle. Before the result: the turns under way.</summary>
internal sealed class CircleView : TestGraph
{
    CircleResult? result; double[]? live; Vec stick, center; double amplify = 1, reach = 1.02; const int Fine = 4;

    /// <param name="far">What must fit in the view, in radii of the perfect circle: the same for two outlines side by side, so that their circles have the same size.</param>
    public void Show(CircleResult r, double times, double far) { result = r; amplify = times; reach = far; live = null; InvalidateVisual(); }
    public void Track(double[] radii, Vec around, Vec now) { result = null; live = radii; center = around; stick = now; InvalidateVisual(); }

    protected override Size MeasureOverride(Size a) { double s = Math.Clamp(double.IsInfinity(a.Width) ? 460 : a.Width, 200, 460); return new(s, s); }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight); if (size < 50) return; var c = new Point(ActualWidth / 2, ActualHeight / 2); double half = size / 2 - 6;
        dc.DrawRoundedRectangle(Ui.Bg, null, new Rect(c.X - size / 2, c.Y - size / 2, size, size), 8, 8);
        if (result is { } r) Outcome(dc, r, c, half); else if (live != null) Progress(dc, live, c, half);
    }

    void Axes(DrawingContext dc, Point c, double half) { var p = Line(Ui.Line, 1); dc.DrawLine(p, new(c.X - half, c.Y), new(c.X + half, c.Y)); dc.DrawLine(p, new(c.X, c.Y - half), new(c.X, c.Y + half)); }

    void Progress(DrawingContext dc, double[] radii, Point c, double half)
    {
        Axes(dc, c, half); double max = Math.Max(.35, Math.Max(radii.Max(), Math.Sqrt(stick.X * stick.X + stick.Y * stick.Y))) * 1.12, k = half / max; var pen = Line(Ui.Accent, 3);
        for (int i = 0; i < radii.Length; i++)
        {
            double a = radii[i], b = radii[(i + 1) % radii.Length]; if (a <= 0 || b <= 0) continue; double t = CircleResult.Angle(i), u = CircleResult.Angle(i + 1);
            dc.DrawLine(pen, new(c.X + a * k * Math.Cos(t), c.Y - a * k * Math.Sin(t)), new(c.X + b * k * Math.Cos(u), c.Y - b * k * Math.Sin(u)));
        }
        dc.DrawEllipse(Ui.Text, null, new(c.X + (stick.X - center.X) * k, c.Y - (stick.Y - center.Y) * k), 5, 5);
    }

    void Outcome(DrawingContext dc, CircleResult r, Point c, double half)
    {
        Axes(dc, c, half); int n = r.Radii.Length * Fine; var d = new double[n];
        for (int i = 0; i < n; i++)
        {   // a smooth line through the measured directions
            double At(int j) => r.Radii[(j % r.Radii.Length + r.Radii.Length) % r.Radii.Length] - r.Perfect; int j0 = i / Fine; double t = i % Fine / (double)Fine;
            double a = At(j0 - 1), b = At(j0), e = At(j0 + 1), f = At(j0 + 2); d[i] = b + .5 * t * (e - a + t * (2 * a - 5 * b + 4 * e - f + t * (3 * (b - e) + f - a)));
        }
        double k = (half - 16) / (r.Perfect * reach);
        Point Pt(double radius, int i) { double t = 2 * Math.PI * (i / (double)Fine + .5) / r.Radii.Length; radius = Math.Max(0, radius) * k; return new(c.X + radius * Math.Cos(t), c.Y - radius * Math.Sin(t)); }
        Point[] Of(Func<double, double> f) => [.. Enumerable.Range(0, n).Select(i => Pt(r.Perfect + f(d[i] * amplify), i))];
        var circle = Of(_ => 0); dc.DrawGeometry(Tint(Over, 210), null, Between(Of(v => Math.Max(0, v)), circle)); dc.DrawGeometry(Tint(Under, 225), null, Between(circle, Of(v => Math.Min(0, v))));
        dc.DrawEllipse(null, Line(Ui.Text, 1.5), c, r.Perfect * k, r.Perfect * k); dc.DrawGeometry(null, Line(Ui.Accent, 1.6), Path(Of(v => v), true));
        dc.DrawEllipse(Ui.Text, null, c, 2.5, 2.5);
        void Spot(double value, double degrees, Brush b, double sign)
        {
            if (value < .0005) return; double t = degrees * Math.PI / 180, radius = (r.Perfect + sign * value * r.Perfect * amplify) * k, inner = Math.Min(radius, r.Perfect * k) - 26;
            dc.DrawEllipse(b, Line(Ui.Bg, 1.5), new(c.X + radius * Math.Cos(t), c.Y - radius * Math.Sin(t)), 5, 5); Write(dc, (sign * value * 100).ToString("+0.0;−0.0") + " %", 13, Ui.Text, c.X + inner * Math.Cos(t), c.Y - inner * Math.Sin(t), .5 + .3 * Math.Cos(t), .5, true);
        }
        Spot(r.Out, r.OutAt, Over, 1); Spot(r.In, r.InAt, Under, -1);
        if (amplify > 1) Write(dc, Loc.T("tst.circle.amplified", amplify.ToString("0")), 12, Ui.Muted, c.X, c.Y + r.Perfect * k * .35, .5, .5);
    }
}

/// <summary>Every interval of the polling test in the order it came, then how many of each length.</summary>
internal sealed class PollingView : TestGraph
{
    IReadOnlyList<double> gaps = []; double median, top = 2;
    public void Show(IReadOnlyList<double> ms, PollingResult? r)
    {
        gaps = ms; median = r?.Median ?? 0; if (r != null) top = Round(Math.Max(r.Median * 3, r.P99 * 1.3)); else if (ms.Count > 20) top = Round(Math.Max(.2, ms.Skip(ms.Count / 2).Average() * 3)); InvalidateVisual();
    }
    protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 600 : a.Width, 330);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, left = 46, right = w - 12; if (w < 120) return; dc.DrawRoundedRectangle(Ui.Bg, null, new Rect(0, 0, w, ActualHeight), 8, 8); var grid = Line(Ui.Line, 1); int cols = (int)(right - left);
        Write(dc, Loc.T("tst.poll.time"), 12, Ui.Muted, left, 6); const double t0 = 28, t1 = 170, h0 = 206, h1 = 302; double Y(double ms) => t1 - Math.Min(1, ms / top) * (t1 - t0);
        for (int i = 0; i <= 3; i++) { double v = top * i / 3; dc.DrawLine(grid, new(left, Y(v)), new(right, Y(v))); Write(dc, v.ToString(top < 1 ? "0.00" : "0.0"), 11, Ui.Muted, left - 6, Y(v), 1, .5); }
        if (gaps.Count > 1)
        {   // one column of pixels holds many intervals: from the shortest to the longest
            var pen = Line(Ui.Accent, 1.2); for (int x = 0; x < cols; x++)
            {
                int a = (int)((long)x * gaps.Count / cols), b = Math.Max(a + 1, (int)((long)(x + 1) * gaps.Count / cols)); double lo = double.MaxValue, hi = 0; for (int i = a; i < b && i < gaps.Count; i++) { lo = Math.Min(lo, gaps[i]); hi = Math.Max(hi, gaps[i]); }
                if (hi > 0) { dc.DrawLine(pen, new(left + x, Y(lo) + .6), new(left + x, Y(hi) - .6)); if (hi > top) dc.DrawEllipse(Over, null, new(left + x, t0), 2, 2); }
            }
        }
        Write(dc, Loc.T("tst.poll.histo"), 12, Ui.Muted, left, h0 - 20); dc.DrawLine(grid, new(left, h1), new(right, h1)); for (int i = 0; i <= 6; i++) Write(dc, (top * i / 6).ToString(top < 1 ? "0.00" : "0.0"), 11, Ui.Muted, left + (right - left) * i / 6, h1 + 4, i == 0 ? 0 : i == 6 ? 1 : .5);
        if (gaps.Count > 20)
        {
            const int bins = 90; var h = new int[bins]; foreach (double g in gaps) h[Math.Clamp((int)(g / top * bins), 0, bins - 1)]++; double max = h.Max(), bw = (right - left) / bins;
            for (int i = 0; i < bins; i++) if (h[i] > 0) { double y = Math.Max(1.5, h[i] / max * (h1 - h0)); dc.DrawRoundedRectangle(Ui.Accent, null, new Rect(left + i * bw + 1, h1 - y, Math.Max(1, bw - 2), y), 1, 1); }
        }
        if (median <= 0) return; var m = Line(Ui.Text, 1.4, true); dc.DrawLine(m, new(left, Y(median)), new(right, Y(median))); double mx = left + (right - left) * Math.Min(1, median / top); dc.DrawLine(m, new(mx, h0 - 4), new(mx, h1));
        Write(dc, Loc.T("tst.poll.median", median.ToString("0.000")), 12, Ui.Text, right, 6, 1, 0, true);
    }
}

/// <summary>The travel of the stick over time against the straight line, as Stick Analyzer shows it.</summary>
internal sealed class LinearView : TestGraph
{
    (double T, double P)[] points = []; bool done;
    public void Show(LinearPass p) { points = p.Points; done = true; InvalidateVisual(); }
    public void Track(IReadOnlyList<(double T, double P)> run) { points = run.Count == 0 ? [] : [.. run.Where((_, i) => i % Math.Max(1, run.Count / 1500) == 0).Select(q => (q.T - run[0].T, q.P))]; done = false; InvalidateVisual(); }
    protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 600 : a.Width, 340);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth; if (w < 120) return; const double left = 50, top = 14, bottom = 306; double right = w - 14; dc.DrawRoundedRectangle(Ui.Bg, null, new Rect(0, 0, w, ActualHeight), 8, 8); var grid = Line(Ui.Line, 1);
        double span = Math.Max(done ? .1 : 3, points.Length == 0 ? 0 : points[^1].T); double X0(double t) => left + t / span * (right - left); double floor = points.Length == 0 ? 0 : Math.Min(0, points.Min(q => q.P));      // a stick may rest a little on the other side of 0
        double Y(double p) => bottom - (Math.Clamp(p, floor, 1) - floor) / (1 - floor) * (bottom - top);
        for (int i = 0; i <= 4; i++) { dc.DrawLine(grid, new(left, Y(i / 4.0)), new(right, Y(i / 4.0))); Write(dc, i * 25 + " %", 11, Ui.Muted, left - 6, Y(i / 4.0), 1, .5); }
        for (double s = 0, by = span > 8 ? 2 : span > 3 ? 1 : .5; s <= span; s += by) { dc.DrawLine(grid, new(X0(s), top), new(X0(s), bottom)); Write(dc, s.ToString("0.#") + " s", 11, Ui.Muted, X0(s), bottom + 6, .5); }
        if (points.Length < 2) return;
        var line = points.Select(q => new Point(X0(q.T), Y(q.P))).ToArray();
        if (done)
        {
            double p0 = points[0].P, rise = points[^1].P - p0; var ideal = points.Select(q => new Point(X0(q.T), Y(p0 + rise * q.T / span))).ToArray();
            Point[] Part(bool over) => [.. line.Zip(ideal, (a, b) => over ? a.Y < b.Y ? a : b : a.Y > b.Y ? a : b), .. ideal.Reverse()];
            dc.DrawGeometry(Tint(Over, 200), null, Path(Part(true), true)); dc.DrawGeometry(Tint(Under, 215), null, Path(Part(false), true)); dc.DrawLine(Line(Ui.Text, 1.5), ideal[0], ideal[^1]);
        }
        dc.DrawGeometry(null, Line(Ui.Accent, 2), Path(line, false));
    }
}

/// <summary>The size of a step in each twentieth of the travel: it says how fine the pad is there, whatever the hand does.</summary>
internal sealed class StepsView : TestGraph
{
    double[] steps = [];
    public void Show(double[] s) { steps = s; InvalidateVisual(); }
    protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 600 : a.Width, 150);
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth; if (w < 120) return; const double left = 50, top = 32, bottom = 124; double right = w - 14; dc.DrawRoundedRectangle(Ui.Bg, null, new Rect(0, 0, w, ActualHeight), 8, 8); Write(dc, Loc.T("tst.line.steps"), 12, Ui.Muted, left, 8);
        if (steps.Length == 0) return; double max = Math.Max(2, Round(steps.Max())), bw = (right - left) / steps.Length; double Y(double v) => bottom - v / max * (bottom - top);
        foreach (double v in new[] { 1, max }) { dc.DrawLine(Line(Ui.Line, 1), new(left, Y(v)), new(right, Y(v))); Write(dc, "×" + v.ToString("0.#"), 11, Ui.Muted, left - 6, Y(v), 1, .5); }
        for (int i = 0; i < steps.Length; i++) if (steps[i] > 0) dc.DrawRoundedRectangle(steps[i] > 1.5 ? Over : Ui.Accent, null, new Rect(left + i * bw + 1.5, Y(steps[i]), bw - 3, bottom - Y(steps[i])), 2, 2);
        dc.DrawLine(Line(Ui.Muted, 1), new(left, bottom), new(right, bottom)); for (int i = 0; i <= 4; i++) Write(dc, i * 25 + " %", 11, Ui.Muted, left + (right - left) * i / 4, bottom + 5, i == 0 ? 0 : i == 4 ? 1 : .5);
    }
}
