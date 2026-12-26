using System.Text.Json.Serialization;
namespace ProInput;

/// <summary>The two optional filters of one stick of one pad (advanced mode, off by default). They act on the raw position, before every other setting, and are kept with the pad's calibration:
/// what they hide depends on the pad, not on the way of playing.</summary>
/// <param name="Steady">Tremble filter on.</param>
/// <param name="Threshold">The output stays put while the stick moves less than this.</param>
/// <param name="Snap">Rebound filter on.</param>
/// <param name="Peak">Measured rebound: the farthest the stick went to the other side after being let go (0 = never measured).</param>
/// <param name="PeakMs">Measured rebound: how long it lasted.</param>
public sealed record StickFilter(bool Steady = false, double Threshold = 0, bool Snap = false, double Peak = 0, double PeakMs = 0)
{
    public const double MostThreshold = .05, Factor = 2, Negligible = .0003;      // 1.5 left a rare trembling on a G7 Pro 8K, and 0.07 % was already visible there
    [JsonIgnore] public bool Valid => Threshold is >= 0 and <= MostThreshold && Peak is >= 0 and <= 1 && PeakMs is >= 0 and <= 1000;
    [JsonIgnore] public bool On => Steady && Threshold > 0 || Snap && Peak > 0;
    /// <summary>What comes back on the other side is blocked up to this distance: the measured rebound with a little room, since two releases are never the same.</summary>
    [JsonIgnore] public double SnapLimit => Math.Min(.5, Peak * 1.2 + .01);
    [JsonIgnore] public double SnapSeconds => Math.Clamp(PeakMs * 1.5, 10, 150) / 1000;

    /// <summary>Threshold for a measured trembling, in steps of 0.05 %.</summary>
    public static double Recommended(double noise) => noise < Negligible ? 0 : Math.Min(MostThreshold, Math.Ceiling(noise * Factor * 2000 - 1e-9) / 2000);
}

/// <summary>The filters at work on one stick, on the input thread. Neither delays a movement: a reading either goes through at once or is replaced by a position already sent.</summary>
public sealed class StickFilterRun
{
    /// <summary>The stick counts as still after this long within the threshold.</summary>
    const double StillSeconds = .03;
    /// <summary>A release: from at least this far, back through the centre in less than this time.</summary>
    public const double Far = .5, ReleaseSeconds = .06;

    bool any, held; Vec sent, anchor, sum; double since; int n;
    double farAt = double.NegativeInfinity, until; Vec dir; bool blocking;

    public void Reset() { any = held = blocking = false; farAt = double.NegativeInfinity; }
    /// <summary>The rebound is being blocked: the caller asks again even if the stick does not move, so that the block ends on time.</summary>
    public bool Busy => blocking;

    /// <param name="t">Seconds.</param><param name="c">Centre of the stick.</param>
    public Vec Feed(double t, Vec v, StickFilter f, Vec c)
    {
        if (f.Snap && f.Peak > 0) v = Rebound(t, v, f, c); else blocking = false;
        return f.Steady && f.Threshold > 0 ? Still(t, v, f.Threshold) : v;
    }

    Vec Rebound(double t, Vec v, StickFilter f, Vec c)
    {
        double x = v.X - c.X, y = v.Y - c.Y, r = Math.Sqrt(x * x + y * y);
        if (r > Far) { farAt = t; dir = new(x / r, y / r); blocking = false; return v; }
        if (blocking)
        {   // beyond the measured rebound it is the thumb: goes through at once
            if (t < until && r <= f.SnapLimit) return c;
            blocking = false; farAt = double.NegativeInfinity; return v;
        }
        if (t - farAt > ReleaseSeconds || x * dir.X + y * dir.Y > 0) return v;
        if (r > f.SnapLimit) { farAt = double.NegativeInfinity; return v; }
        blocking = true; until = t + f.SnapSeconds; return c;
    }

    Vec Still(double t, Vec v, double limit)
    {
        if (!any) { any = true; Follow(t, v); return sent = v; }
        if (held) { if (CenterReturns.Dist(v, sent) <= limit) return sent; held = false; Follow(t, v); return sent = v; }
        if (CenterReturns.Dist(v, anchor) > limit) { Follow(t, v); return sent = v; }
        sum = new(sum.X + v.X, sum.Y + v.Y); n++;
        if (t - since < StillSeconds) return sent = v;
        held = true; return sent = new(sum.X / n, sum.Y / n);      // the middle of the trembling, so that it stays inside the threshold on every side
    }
    void Follow(double t, Vec v) { anchor = v; since = t; sum = v; n = 1; }
}

/// <summary>Measures the rebound of one stick: pushed right against its stop, then let go at once, a few times on each side.</summary>
public sealed class SnapCapture
{
    public const int Sides = 4, Each = 2;
    const double Start = .75, WatchSeconds = .25;
    /// <summary>A release is judged on the start of the way back, from half way to a quarter: where the stick stops, and how slowly it ends, depends on its spring, not on the thumb.</summary>
    const double Near = .25, DropSeconds = .05, LeastWatch = .08, GiveUp = .6;
    double farAt = double.NegativeInfinity, crossed, over, lastOut, peak; Vec dir, from; bool ready, watching;
    readonly double[,] peaks = new double[Sides, Each], times = new double[Sides, Each]; Vec centre; double still;

    /// <summary>Releases kept on each side (0 = right, then counter-clockwise).</summary>
    public int[] Counts { get; } = new int[Sides];
    /// <summary>The last release was not counted: the thumb went along with the stick, or the stick was pushed again at once. Refused = its side, -1 = none.</summary>
    public bool TooSlow { get; private set; }
    public bool TooSoon { get; private set; }
    public int Refused { get; private set; } = -1;
    public int Count => Counts.Sum(); public bool Complete => Counts.All(c => c >= Each);
    public double Progress => Count / (double)(Sides * Each);
    public double Peak { get { double m = 0; foreach (double p in peaks) m = Math.Max(m, p); return m; } }
    public double PeakMs { get { double m = 0; foreach (double p in times) m = Math.Max(m, p); return m * 1000; } }

    public void Begin(Vec center, double noise) { centre = center; still = Math.Max(.008, noise * 2); Array.Clear(peaks); Array.Clear(times); Array.Clear(Counts); farAt = double.NegativeInfinity; ready = watching = false; Accept(); }
    void Accept() { TooSlow = TooSoon = false; Refused = -1; }
    int Side => ((int)Math.Round(Math.Atan2(from.Y, from.X) / (Math.PI / 2)) + Sides) % Sides;

    public void Feed(double t, Vec v)
    {
        if (Complete) return;
        double x = v.X - centre.X, y = v.Y - centre.Y, r = Math.Sqrt(x * x + y * y);
        if (watching)
        {
            double back = -(x * dir.X + y * dir.Y); if (back > still) { if (peak == 0) over = t; peak = Math.Max(peak, back); lastOut = t; }
            if (t - crossed < WatchSeconds && r < StickFilterRun.Far) return;
            watching = false; int side = Side;
            if (t - crossed < LeastWatch) { TooSoon = true; Refused = side; return; }      // pushed again before the rebound could be seen
            Accept();
            if (Counts[side] < Each) { peaks[side, Counts[side]] = peak; times[side, Counts[side]] = peak > 0 ? lastOut - over : 0; Counts[side]++; }
            return;
        }
        if (r >= Start) { ready = true; from = new(x, y); }
        if (r > StickFilterRun.Far) { farAt = t; dir = new(x / r, y / r); return; }
        if (!ready || r > Near && x * dir.X + y * dir.Y > 0 && t - farAt < GiveUp) return;
        ready = false;
        if (t - farAt > DropSeconds) { TooSlow = true; TooSoon = false; Refused = Side; return; }
        watching = true; crossed = lastOut = t; peak = 0;
    }
}
