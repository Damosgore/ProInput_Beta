using System.Windows;
using System.Windows.Media;
namespace ProInput;

/// <summary>What a magnified view shows. Everything is in stick units (1 = the whole travel).</summary>
/// <param name="Range">From the middle of the view to its edge.</param><param name="Zone">A circle, or a square when the dead zone works on each axis.</param>
internal sealed record MicroScene(Vec Centre, double Range, Vec Raw, Vec? Out = null, IReadOnlyList<Vec>? Trail = null, (Vec Centre, double Size, bool Square, Brush Colour)? Zone = null, IReadOnlyList<Vec>? Marks = null);

/// <summary>A small part of the travel of a stick, magnified, with its scale written on it: to see a trembling, or where the stick comes to rest.</summary>
internal sealed class MicroView : ResponsiveSquare
{
    MicroScene scene = new(default, .01, default);
    public void Show(MicroScene s) { scene = s; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 10 || h < 10) return;
        double rad = Math.Min(w, h) / 2 - 4; var c = new Point(w / 2, h / 2); var s = scene; var box = new Rect(c.X - rad, c.Y - rad, 2 * rad, 2 * rad);
        Point P(Vec v) => new(c.X + Math.Clamp((v.X - s.Centre.X) / s.Range, -.98, .98) * rad, c.Y - Math.Clamp((v.Y - s.Centre.Y) / s.Range, -.98, .98) * rad);
        dc.DrawRectangle(Ui.Panel2, new Pen(Ui.Line, 1), box); dc.PushClip(new RectangleGeometry(box));
        var grid = new Pen(Ui.Line, 1); for (int i = -1; i <= 1; i++) { double d = i * rad / 2; dc.DrawLine(grid, new Point(c.X + d, box.Top), new Point(c.X + d, box.Bottom)); dc.DrawLine(grid, new Point(box.Left, c.Y + d), new Point(box.Right, c.Y + d)); }
        if (s.Zone is { } z && z.Size > 0)
        {
            var at = new Point(c.X + (z.Centre.X - s.Centre.X) / s.Range * rad, c.Y - (z.Centre.Y - s.Centre.Y) / s.Range * rad); double r = z.Size / s.Range * rad; var pen = new Pen(z.Colour, 2); var fill = z.Colour.Clone(); fill.Opacity = .12;
            if (z.Square) dc.DrawRectangle(fill, pen, new Rect(at.X - r, at.Y - r, 2 * r, 2 * r)); else dc.DrawEllipse(fill, pen, at, r, r);
        }
        if (s.Trail is { Count: > 0 } trail)
        {
            var faint = Ui.Raw.Clone(); faint.Opacity = .35; var line = new Pen(faint, 1); for (int i = 1; i < trail.Count; i++) if (trail[i] != trail[i - 1]) dc.DrawLine(line, P(trail[i - 1]), P(trail[i]));
            foreach (var v in trail.Distinct()) dc.DrawEllipse(faint, null, P(v), 2.5, 2.5);
        }
        if (s.Marks != null) foreach (var m in s.Marks) { var p = P(m); var pen = new Pen(Ui.Accent, 2); dc.DrawLine(pen, new Point(p.X - 5, p.Y), new Point(p.X + 5, p.Y)); dc.DrawLine(pen, new Point(p.X, p.Y - 5), new Point(p.X, p.Y + 5)); }
        dc.DrawEllipse(null, new Pen(Ui.Raw, 2), P(s.Raw), 6, 6); if (s.Out is { } o) dc.DrawEllipse(Ui.Accent, null, P(o), 4.5, 4.5);
        dc.Pop();
        var ft = new FormattedText("± " + (s.Range * 100).ToString("0.##") + " %", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Ui.Muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(box.Left + 6, box.Bottom - ft.Height - 4));
    }
}
