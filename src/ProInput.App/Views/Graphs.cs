using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ProInput;

/// <summary>A square drawing surface that grows with the window: 190 px at the default window size (its minimum), up to 440 px when maximised.</summary>
internal abstract class ResponsiveSquare : FrameworkElement
{
    public const double MinSize = 190, MaxSize = 440;
    protected ResponsiveSquare() { HorizontalAlignment = HorizontalAlignment.Center; Margin = new Thickness(0, 4, 0, 4); }
    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) || available.Width < 1 ? MinSize : available.Width;
        double s = Math.Clamp(w * .55, MinSize, MaxSize);
        return new Size(s, s);
    }
}

internal static class Zones
{
    // set by the palette (Ui.UsePalette) before anything is drawn
    public static Color Dead, Axis, Max, Anti, DeadLine, MaxLine; public static Color[] Traces = [];
    public static readonly Color Low = C(Palette.Low), High = C(Palette.High), Outside = C("#01020C");
    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    public static void Use(Palette p)
    {
        Dead = C(p.Dead); Axis = C(p.Axis); Max = C(p.Max); Anti = C(p.Anti); DeadLine = C(p.DeadLine); MaxLine = C(p.MaxLine); Traces = [.. p.Traces.Select(C)];
    }
    public static Color Lerp(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    public static FrameworkElement Swatch(Color c) => new Border { Width = 11, Height = 11, Background = new SolidColorBrush(c), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
}

/// <summary>Draws one stick. With a Stick set, the background is a map of what the pipeline does at every position (dead zone shape, perfect-axis zones,
/// full tilt, output strength) computed at the screen's resolution on a background thread, with crisp vector outlines for the dead zone, anti dead zone
/// and outer dead zone on top. Without one (calibration), it draws the classic gate outline.</summary>
internal sealed class StickView : ResponsiveSquare
{
    const int NMax = 640;
    Vec raw, output; double dead; double[]? gate; bool showOut = true, firstDraw = true;
    Stick? stick; WriteableBitmap? bmp; int bmpN;
    uint[]? px;                  // owned by the worker; the UI only reads px while the worker waits for it
    readonly object sync = new(); Stick? pending; int pendingN; bool running;

    public StickView() { RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear); }

    public void Set(Vec r, Vec o, double deadZone, double[]? measuredGate = null, bool showOutput = true)
    {
        if (measuredGate == null && gate == null && raw == r && output == o && dead == deadZone && showOut == showOutput && !firstDraw) return;
        firstDraw = false; raw = r; output = o; dead = deadZone; gate = measuredGate; showOut = showOutput; InvalidateVisual();
    }

    /// <summary>Dashed reference outline (the perfect circle a measured ring is compared with), null = none.</summary>
    public double[]? Reference { get => reference; set { if (ReferenceEquals(reference, value)) return; reference = value; InvalidateVisual(); } }
    double[]? reference;

    /// <summary>Earlier outlines, line only, under the one being measured.</summary>
    public IReadOnlyList<double[]>? Traces { get => traces; set { if (ReferenceEquals(traces, value) && traceCount == (value?.Count ?? 0)) return; traces = value; traceCount = value?.Count ?? 0; InvalidateVisual(); } }
    IReadOnlyList<double[]>? traces; int traceCount;

    /// <summary>The directions of the push and return step (0 = right, counter-clockwise), drawn as zones on the edge: grey = to do, yellow = touched, bring the stick back along the line, accent = done.</summary>
    public PushMark[]? Marks { get => marks; set { if (marks == null && value == null || marks != null && value != null && marks.AsSpan().SequenceEqual(value)) return; marks = value; InvalidateVisual(); } }
    PushMark[]? marks;
    /// <summary>Rest positions of the stick, drawn enlarged around the middle of the view with their centre and the circle that holds them; null = none.</summary>
    public (Vec[] Points, Vec Center, double Radius)? Cloud { get => cloud; set { if (cloud == null && value == null) return; cloud = value; InvalidateVisual(); } }
    (Vec[] Points, Vec Center, double Radius)? cloud;

    void DrawCloud(DrawingContext dc, Point c, double rad, Typeface tf, double dpi)
    {
        if (cloud is not { } k || k.Points.Length == 0) return;
        double off = Math.Sqrt(k.Center.X * k.Center.X + k.Center.Y * k.Center.Y), zoom = .6 / Math.Max(.01, Math.Max(k.Radius, off));
        Point Z(double x, double y) => new(c.X + (x - k.Center.X) * zoom * rad, c.Y - (y - k.Center.Y) * zoom * rad);
        dc.DrawEllipse(Ui.AccentTint(40), new Pen(Ui.Accent, 1.5), c, k.Radius * zoom * rad, k.Radius * zoom * rad);
        foreach (var v in k.Points) dc.DrawEllipse(Ui.Raw, null, Z(v.X, v.Y), 3.5, 3.5);
        var mid = new Pen(Ui.Accent, 2); dc.DrawLine(mid, new Point(c.X - 7, c.Y), new Point(c.X + 7, c.Y)); dc.DrawLine(mid, new Point(c.X, c.Y - 7), new Point(c.X, c.Y + 7));
        var zero = Z(0, 0); var old = new Pen(Ui.Warn, 1.5); dc.DrawLine(old, new Point(zero.X - 5, zero.Y - 5), new Point(zero.X + 5, zero.Y + 5)); dc.DrawLine(old, new Point(zero.X - 5, zero.Y + 5), new Point(zero.X + 5, zero.Y - 5));
        var ft = new FormattedText(Loc.T("cal.ret.zoom", zoom.ToString("0")), System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 11, Ui.Muted, dpi);
        dc.DrawText(ft, new Point(c.X - rad + 6, c.Y + rad - ft.Height - 4));
    }

    /// <summary>Sets the settings the map is drawn from. The map is recomputed at full resolution in the background, always for the latest settings,
    /// so dragging a slider never falls back to a coarse picture.</summary>
    public void SetStick(Stick? s)
    {
        var n = s?.WithoutCalibration();
        if (n == stick && (n == null || bmp != null || running)) return;
        stick = n;
        if (n == null) { bmp = null; InvalidateVisual(); return; }
        InvalidateVisual();            // outlines (vectors) follow immediately
        Request();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); if (stick != null) Request(); }

    int FinalN()
    {
        double side = Math.Max(0, Math.Min(ActualWidth, ActualHeight) - 32);
        return (int)Math.Clamp(Math.Round(side * VisualTreeHelper.GetDpi(this).PixelsPerDip), 192, NMax);
    }

    void Request()
    {
        if (stick == null) return;
        bool start;
        lock (sync) { pending = stick; pendingN = FinalN(); start = !running; running = true; }
        if (start) _ = Task.Run(Work);
    }

    async Task Work()
    {
        try
        {
            while (true)
            {
                Stick s; int n;
                lock (sync) { if (pending == null) { running = false; return; } s = pending; n = pendingN; pending = null; }
                px ??= new uint[NMax * NMax];
                Colorize(n, s);
                await Dispatcher.InvokeAsync(() => Present(n));         // the worker waits here, so px is never written while the UI reads it
            }
        }
        catch (Exception e) { lock (sync) running = false; Log.Warn("Stick map: " + e.Message); }
    }

    /// <summary>Renders the map with 3×3 supersampling per pixel (parallel), so zone edges, axis lines and full-tilt borders are anti-aliased.</summary>
    void Colorize(int n, Stick st)
    {
        st = st with { Bits = 0 };      // zones are drawn from the smooth response, so low stick resolutions do not make the picture blocky
        var buf = px!; const int SS = 3; double h = 1.0 / n + 1e-9;
        System.Threading.Tasks.Parallel.For(0, n, j =>
        {
            for (int i = 0; i < n; i++)
            {
                int sr = 0, sg = 0, sb = 0;
                for (int v = 0; v < SS; v++)
                    for (int u = 0; u < SS; u++)
                    {
                        double x = -1 + 2 * (i + (u + .5) / SS) / n, y = 1 - 2 * (j + (v + .5) / SS) / n;
                        var z = ZoneMap.Sample(st, x, y, h, out double r);
                        var c = z switch
                        {
                            ZoneMap.Dead => Zones.Dead, ZoneMap.Axis => Zones.Axis, ZoneMap.Max => Zones.Max,
                            _ => Zones.Lerp(Zones.Low, Zones.High, Math.Min(1, r)),
                        };
                        if (x * x + y * y > 1) c = Zones.Lerp(c, Zones.Outside, .65);
                        sr += c.R; sg += c.G; sb += c.B;
                    }
                int d = SS * SS;
                buf[j * n + i] = 0xFF000000u | (uint)(sr / d << 16) | (uint)(sg / d << 8) | (uint)(sb / d);
            }
        });
    }

    void Present(int n)
    {
        if (bmp == null || bmpN != n) { bmp = new WriteableBitmap(n, n, 96, 96, PixelFormats.Bgra32, null); bmpN = n; }
        bmp.WritePixels(new Int32Rect(0, 0, n, n), px!, n * 4, 0);
        InvalidateVisual();
    }

    /// <summary>Vector outlines of the three zones, exact whatever the bitmap resolution.</summary>
    void DrawZones(DrawingContext dc, Stick s, Point c, double rad)
    {
        if (s.Bypass) return;
        bool square = s.Shape == Inner.Square, cross = s.Shape == Inner.Axial;
        void Shape(Pen pen, Brush? fill, double size, bool asSquare)
        {
            if (asSquare) dc.DrawRectangle(fill, pen, new Rect(c.X - size * rad, c.Y - size * rad, 2 * size * rad, 2 * size * rad));
            else dc.DrawEllipse(fill, pen, c, size * rad, size * rad);
        }
        void Cross(Pen pen, double d)
        {
            foreach (double sg in new[] { -1.0, 1.0 })
            {
                dc.DrawLine(pen, new Point(c.X + sg * d * rad, c.Y - rad), new Point(c.X + sg * d * rad, c.Y + rad));
                dc.DrawLine(pen, new Point(c.X - rad, c.Y + sg * d * rad), new Point(c.X + rad, c.Y + sg * d * rad));
            }
        }
        if (s.OuterDead > 0)       // where the output reaches full tilt
        {
            var pen = new Pen(new SolidColorBrush(Zones.MaxLine), 1.25) { DashStyle = DashStyles.Dash };
            Shape(pen, null, 1 - s.OuterDead, s.Gate == Outer.Native);
        }
        if (s.Anti > 0)            // outputs between zero and this size are never produced: the output skips over it
        {
            var pen = new Pen(new SolidColorBrush(Zones.Anti), 1.5);
            Shape(pen, new SolidColorBrush(Color.FromArgb(55, Zones.Anti.R, Zones.Anti.G, Zones.Anti.B)), s.Anti, square);
        }
        if (s.Dead > 0)
        {
            var pen = new Pen(new SolidColorBrush(Zones.DeadLine), 1.5);
            if (cross) Cross(pen, s.Dead); else Shape(pen, null, s.Dead, square);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 10 || h < 10) return;
        double rad = Math.Min(w, h) / 2 - 16; var c = new Point(w / 2, h / 2);
        var box = new Rect(c.X - rad, c.Y - rad, rad * 2, rad * 2);
        var pen = new Pen(Ui.Line, 1); var strong = new Pen(Ui.Muted, 1);
        if (bmp != null) dc.DrawImage(bmp, box); else dc.DrawRectangle(Ui.Panel2, null, box);
        dc.DrawRectangle(null, pen, box);
        dc.DrawEllipse(null, strong, c, rad, rad);
        var axis = new Pen(new SolidColorBrush(Color.FromArgb(110, 0x8D, 0x97, 0xAD)), 1);
        dc.DrawLine(axis, new Point(c.X - rad, c.Y), new Point(c.X + rad, c.Y));
        dc.DrawLine(axis, new Point(c.X, c.Y - rad), new Point(c.X, c.Y + rad));
        if (stick != null) DrawZones(dc, stick, c, rad);

        // cardinal markers: perfect left / right / up / down
        var tf = new Typeface("Segoe UI"); double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Card(string t, double dx, double dy)
        {
            var ft = new FormattedText(t, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 12, Ui.Muted, dpi);
            dc.DrawText(ft, new Point(c.X + dx * (rad + 9) - ft.Width / 2, c.Y + dy * (rad + 9) - ft.Height / 2));
        }
        Card("↑", 0, -1); Card("↓", 0, 1); Card("←", -1, 0); Card("→", 1, 0);

        if (bmp == null && dead > 0) dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(40, Zones.Dead.R, Zones.Dead.G, Zones.Dead.B)), new Pen(Ui.Err, 1) { DashStyle = DashStyles.Dash }, c, dead * rad, dead * rad);
        void Outline(double[] o, Brush? fill, Pen line)
        {
            var fig = new PathFigure { IsClosed = true, IsFilled = fill != null };
            for (int i = 0; i < o.Length; i++)
            {
                double a = (i + .5) / o.Length * 2 * Math.PI, g = Math.Min(1.1, o[i]);
                var pt = new Point(c.X + Math.Cos(a) * g * rad, c.Y - Math.Sin(a) * g * rad);
                if (i == 0) fig.StartPoint = pt; else fig.Segments.Add(new LineSegment(pt, true));
            }
            var geo = new PathGeometry(); geo.Figures.Add(fig);
            dc.DrawGeometry(fill, line, geo);
        }
        if (traces != null) for (int i = 0; i < traces.Count; i++) Outline(traces[i], null, new Pen(new SolidColorBrush(Zones.Traces[i % Zones.Traces.Length]), 2));
        if (gate != null && gate.Any(g => g > 0)) Outline(gate, Ui.AccentTint(50), new Pen(Ui.Accent, 1.5));
        if (reference != null) Outline(reference, null, new Pen(Ui.Raw, 1.5) { DashStyle = DashStyles.Dash });
        if (marks != null)
            for (int i = 0; i < marks.Length; i++)
            {
                double a = i * 2 * Math.PI / marks.Length, half = Math.PI / marks.Length * .78; Point At(double angle, double k) => new(c.X + Math.Cos(angle) * k * rad, c.Y - Math.Sin(angle) * k * rad);
                var brush = marks[i] switch { PushMark.Done => Ui.Accent, PushMark.Touched => Ui.Warn, _ => Ui.Muted };
                if (marks[i] == PushMark.Touched) dc.DrawLine(new Pen(brush, 2) { DashStyle = DashStyles.Dash }, At(a, .92), At(a, .06));
                var fig = new PathFigure { StartPoint = At(a - half, .97), IsFilled = false }; fig.Segments.Add(new ArcSegment(At(a + half, .97), new Size(.97 * rad, .97 * rad), 0, false, SweepDirection.Counterclockwise, true));
                var arc = new PathGeometry(); arc.Figures.Add(fig); dc.DrawGeometry(null, new Pen(brush, marks[i] == PushMark.Todo ? 5 : 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
            }
        if (cloud != null) { DrawCloud(dc, c, rad, tf, dpi); if (marks == null) return; }
        Point P(Vec v) => new(c.X + Math.Clamp(v.X, -1.1, 1.1) * rad, c.Y - Math.Clamp(v.Y, -1.1, 1.1) * rad);
        dc.DrawEllipse(null, new Pen(Ui.Raw, 1.5), P(raw), 6, 6);
        if (showOut) dc.DrawEllipse(Ui.Accent, null, P(output), 4.5, 4.5);
    }
}

/// <summary>Plots a transfer curve (input 0..1 → output 0..1) against the identity diagonal, with an optional live marker.
/// Shows the response curve alone and, for the custom curve, five draggable points.</summary>
internal sealed class CurveGraph : ResponsiveSquare
{
    double[] samples = [0, 1];
    CurvePoints? points; int drag = -1;
    public event Action<CurvePoints>? PointsChanged;

    public CurveGraph() { ToolTip = Loc.T("tune.curve.graph"); }

    public void SetCurve(double[] values) { samples = values; InvalidateVisual(); }

    /// <summary>Shows five draggable points (null hides them).</summary>
    public void SetPoints(CurvePoints? p) { points = p; Cursor = null; InvalidateVisual(); }

    (double X0, double Y0, double Size) Geo()
    {
        const double padL = 26, padB = 20, top = 10, right = 12;
        double size = Math.Min(ActualWidth - padL - right, ActualHeight - padB - top);
        return (padL, top + size, size);
    }

    int HitHandle(Point m)
    {
        if (points is null) return -1;
        var (x0, y0, size) = Geo(); var a = points.ToArray(); int best = -1; double bd = 14 * 14;
        for (int i = 0; i < a.Length; i++)
        {
            double dx = m.X - (x0 + a[i].X * size), dy = m.Y - (y0 - a[i].Y * size), d = dx * dx + dy * dy;
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        int i = HitHandle(e.GetPosition(this)); if (i < 0) return;
        drag = i; CaptureMouse(); e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var m = e.GetPosition(this);
        if (drag < 0) { Cursor = HitHandle(m) >= 0 ? Cursors.Hand : null; return; }
        var (x0, y0, size) = Geo(); if (size < 20 || points is null) return;
        var a = points.ToArray();
        double lo = (drag == 0 ? 0 : a[drag - 1].X) + CurvePoints.MinGap, hi = (drag == 4 ? 1 : a[drag + 1].X) - CurvePoints.MinGap;
        double x = Math.Round((m.X - x0) / size * 200) / 200, y = Math.Round((y0 - m.Y) / size * 200) / 200;
        a[drag] = new CurvePoint(Math.Clamp(x, lo, hi), Math.Clamp(y, 0, 1));
        var np = CurvePoints.From(a);
        if (np == points || !np.Valid) return;
        points = np; InvalidateVisual(); PointsChanged?.Invoke(np);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (drag >= 0) { drag = -1; ReleaseMouseCapture(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 40 || h < 40) return;
        var (x0, y0, size) = Geo(); if (size < 20) return;
        Point P(double x, double y) => new(x0 + Math.Clamp(x, 0, 1) * size, y0 - Math.Clamp(y, 0, 1) * size);
        var grid = new Pen(Ui.Line, 1); var strong = new Pen(Ui.Muted, 1);
        dc.DrawRectangle(Ui.Panel2, strong, new Rect(x0, y0 - size, size, size));
        for (int i = 1; i < 4; i++) { dc.DrawLine(grid, P(i / 4.0, 0), P(i / 4.0, 1)); dc.DrawLine(grid, P(0, i / 4.0), P(1, i / 4.0)); }
        dc.DrawLine(new Pen(Ui.Muted, 1) { DashStyle = DashStyles.Dash }, P(0, 0), P(1, 1));      // linear reference

        StreamGeometry Line(double[] v)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(P(0, v[0]), false, false);
                for (int i = 1; i < v.Length; i++) ctx.LineTo(P(i / (double)(v.Length - 1), v[i]), true, true);
            }
            g.Freeze(); return g;
        }
        dc.DrawGeometry(null, new Pen(Ui.Accent, 2.2) { LineJoin = PenLineJoin.Round }, Line(samples));
        if (points != null)
            foreach (var p in points.ToArray()) dc.DrawEllipse(Ui.Bg, new Pen(Ui.Warn, 2), P(p.X, p.Y), 6, 6);

        var tf = new Typeface("Segoe UI"); double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void T(string t, Point at, TextAlignment al = TextAlignment.Left)
        {
            var ft = new FormattedText(t, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 10, Ui.Muted, dpi);
            dc.DrawText(ft, new Point(at.X - (al == TextAlignment.Right ? ft.Width : al == TextAlignment.Center ? ft.Width / 2 : 0), at.Y));
        }
        T("0", new Point(x0 - 4, y0 + 2), TextAlignment.Right); T("1", new Point(x0 + size, y0 + 2), TextAlignment.Right);
        T(Loc.T("tune.graph.in") + " →", new Point(x0 + size / 2, y0 + 2), TextAlignment.Center);
        T("1", new Point(x0 - 4, y0 - size), TextAlignment.Right);
        T(Loc.T("tune.graph.out") + " ↑", new Point(x0 + 4, y0 - size + 2));
    }
}

/// <summary>Everything about a response curve in one block: type (power / sine / custom 5 points), its parameters and the graph.</summary>
internal sealed class CurveEditor : StackPanel
{
    readonly ChipSelector kind;
    readonly LabeledSlider power, sine, smooth;
    readonly StackPanel customPanel = new();
    readonly CurveGraph graph = new();
    CurvePoints points = CurvePoints.Default; bool loading;
    public event Action? Changed;

    public CurveEditor(string powerLabelKey)
    {
        kind = new ChipSelector([Loc.T("tune.curvekind.power"), Loc.T("tune.curvekind.sine"), Loc.T("tune.curvekind.custom")], 3);
        power = new(Loc.T(powerLabelKey), .4, 3, 1, v => v.ToString("0.00"), .05, Loc.T("tune.curve.hint"));
        sine = new(Loc.T("tune.sine"), -1, 1, 1, v => $"{v * 100:0} %", .05, Loc.T("tune.sine.hint"));
        smooth = new(Loc.T("tune.smooth"), 0, 1, .5, v => $"{v * 100:0} %", .05, Loc.T("tune.smooth.hint"));
        var reset = Ui.Btn(Loc.T("tune.points.reset"), (_, _) => { points = CurvePoints.Default; graph.SetPoints(points); Fire(); });
        reset.Margin = new Thickness(0, 2, 0, 6);
        customPanel.Children.Add(smooth);
        customPanel.Children.Add(Ui.Label(Loc.T("tune.points.hint"), 11, false, Ui.Muted));
        customPanel.Children.Add(new Border { Height = 4 });
        customPanel.Children.Add(reset);

        Children.Add(Ui.Label(Loc.T("tune.curvekind"), 13, false, Ui.Muted)); Children.Add(kind);
        Children.Add(power); Children.Add(sine); Children.Add(customPanel);
        Children.Add(Ui.Label(Loc.T("tune.curve.graph"), 12, false, Ui.Muted)); Children.Add(graph);

        kind.Picked += _ => { UpdateVisibility(); Fire(); };
        power.Changed += Fire; sine.Changed += Fire; smooth.Changed += Fire;
        graph.PointsChanged += p => { points = p; Fire(); };
        UpdateVisibility();
    }

    void Fire() { if (!loading) Changed?.Invoke(); }

    void UpdateVisibility()
    {
        var k = Kind;
        power.Visibility = k == CurveKind.Power ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        sine.Visibility = k == CurveKind.Sine ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        customPanel.Visibility = k == CurveKind.Custom ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        graph.SetPoints(k == CurveKind.Custom ? points : null);
    }

    public CurveKind Kind => (CurveKind)Math.Clamp(kind.Selected, 0, 2);
    public double Power => power.Value;
    public double Sine => sine.Value;
    public double Smooth => smooth.Value;
    public CurvePoints? Points => Kind == CurveKind.Custom ? points : null;

    public void Load(CurveKind k, double pow, double sin, CurvePoints? pts, double smo)
    {
        loading = true;
        try { kind.Select((int)k); power.SetSilently(pow); sine.SetSilently(sin); smooth.SetSilently(smo); points = pts ?? CurvePoints.Default; UpdateVisibility(); }
        finally { loading = false; }
    }

    /// <summary>Draws the response curve alone (no dead zones, no live marker).</summary>
    public void Refresh() => graph.SetCurve(ResponseCurve.Samples(Kind, Power, Sine, Points, Smooth, 201));
}
