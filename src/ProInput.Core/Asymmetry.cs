using System.Text.Json.Serialization;
namespace ProInput;

/// <summary>Correction of a stick's asymmetry (experimental).
/// A spacer of even thickness around the stem (an O-ring) stops the stick at the same physical tilt in every direction, so a perfect sensor draws a circle.
/// The radius really read is described by its mean R and four smooth harmonics: rho(a) = R · (1 + Σ Ak·cos(k·a) + Bk·sin(k·a)), k = 1..4
/// (1 = one side longer than the opposite one, 2 = ellipse, 3 and 4 = triangular / squarish leftovers). Higher ones would only copy measurement noise.
/// Everything is expressed after the centre / range calibration of the same stick.</summary>
public sealed record StickAsym(double R, double A1 = 0, double B1 = 0, double A2 = 0, double B2 = 0, double A3 = 0, double B3 = 0, double A4 = 0, double B4 = 0, bool On = true)
{
    public const double MinRadius = .35, MaxRadius = .93;

    /// <summary>Relative length of the travel read along the unit direction (c, s): 1 = the mean. Multiple angles come from recurrences, no trigonometry in the input loop.</summary>
    public double Factor(double c, double s)
    {
        double c2 = c * c - s * s, s2 = 2 * c * s, c3 = c2 * c - s2 * s, s3 = s2 * c + c2 * s, c4 = c2 * c2 - s2 * s2, s4 = 2 * c2 * s2;
        return 1 + A1 * c + B1 * s + A2 * c2 + B2 * s2 + A3 * c3 + B3 * s3 + A4 * c4 + B4 * s4;
    }
    public double FactorAt(double angle) => Factor(Math.Cos(angle), Math.Sin(angle));

    /// <summary>Brings the measured ring back to a circle. The direction never changes. Below the ring the radius is scaled so that the ring lands on R; from the ring to
    /// the rim the correction fades out linearly, so full tilt stays full tilt and the travel has no step. Continuous and always increasing with the radius.</summary>
    public Vec Correct(double x, double y)
    {
        double r = Math.Sqrt(x * x + y * y);
        if (!On || r < 1e-9 || r >= 1) return new(x, y);
        double f = Factor(x / r, y / r), rho = R * f;
        double k = r <= rho ? 1 / f : (R + (r - rho) * (1 - R) / (1 - rho)) / r;
        return new(x * k, y * k);
    }

    /// <summary>Smallest and largest relative radius, over 1° steps.</summary>
    public (double Min, double Max) Extremes()
    {
        double mn = double.MaxValue, mx = double.MinValue;
        for (int i = 0; i < 360; i++) { double f = FactorAt(i * Math.PI / 180); mn = Math.Min(mn, f); mx = Math.Max(mx, f); }
        return (mn, mx);
    }

    /// <summary>Longest minus shortest direction, relative to the mean radius (0.05 = 5 %).</summary>
    [JsonIgnore] public double Asymmetry { get { var (mn, mx) = Extremes(); return mx - mn; } }
    /// <summary>How far the traced ring sits from the rest centre, relative to its radius.</summary>
    [JsonIgnore] public double Offset => Math.Sqrt(A1 * A1 + B1 * B1);

    [JsonIgnore] public bool Valid
    {
        get
        {
            foreach (double v in (ReadOnlySpan<double>)[R, A1, B1, A2, B2, A3, B3, A4, B4]) if (!double.IsFinite(v)) return false;
            if (R < MinRadius || R > MaxRadius) return false;
            var (mn, mx) = Extremes();
            return mn >= .7 && mx <= 1.3 && R * mx <= .97;      // room left before the rim: the slope beyond the ring stays bounded
        }
    }

    /// <summary>The same physical ring seen through another centre / range calibration of the stick. Without this a new centre leaves the correction aimed at the old
    /// one: a shift of 1 % then deforms the ring by about 2.5 %, more than most sticks' own asymmetry. Null when the result makes no sense.</summary>
    public StickAsym? Rebase(AxisCal oldX, AxisCal oldY, AxisCal newX, AxisCal newY)
    {
        if (oldX == newX && oldY == newY) return this;
        static double Raw(AxisCal c, double v) => c.Center + v * (v >= 0 ? c.Max - c.Center : c.Center - c.Min);
        var pts = new List<(double, double)>(180);
        for (int i = 0; i < 180; i++)
        {
            double a = i * Math.PI / 90, r = R * FactorAt(a);
            double x = newX.Apply(Raw(oldX, r * Math.Cos(a))), y = newY.Apply(Raw(oldY, r * Math.Sin(a)));
            pts.Add((Math.Atan2(y, x), Math.Sqrt(x * x + y * y)));
        }
        var n = Fit(pts) with { On = On }; return n.Valid ? n : null;
    }

    /// <summary>Several measurements of the same stick, the ring taken off and put back between them: what they share is the stick, what differs is the ring and the hand.</summary>
    public static StickAsym Average(IReadOnlyList<StickAsym> m) => new(m.Average(a => a.R), m.Average(a => a.A1), m.Average(a => a.B1), m.Average(a => a.A2), m.Average(a => a.B2),
        m.Average(a => a.A3), m.Average(a => a.B3), m.Average(a => a.A4), m.Average(a => a.B4));

    /// <summary>Largest disagreement between two of them, counted like the asymmetry itself (longest minus shortest direction of their difference).</summary>
    public static double Disagreement(IReadOnlyList<StickAsym> m)
    {
        double worst = 0;
        for (int i = 0; i < m.Count; i++) for (int j = i + 1; j < m.Count; j++)
        {
            var (a, b) = (m[i], m[j]);
            worst = Math.Max(worst, new StickAsym(1, a.A1 - b.A1, a.B1 - b.B1, a.A2 - b.A2, a.B2 - b.B2, a.A3 - b.A3, a.B3 - b.B3, a.A4 - b.A4, a.B4 - b.B4).Asymmetry);
        }
        return worst;
    }

    /// <summary>Least squares on 1, cos k·a, sin k·a (k = 1..4): 9 unknowns, normal equations with pivoting.</summary>
    public static StickAsym Fit(IReadOnlyList<(double Angle, double Radius)> pts)
    {
        const int N = 9; var m = new double[N, N + 1]; var b = new double[N];
        foreach (var (a, r) in pts)
        {
            b[0] = 1; for (int k = 1; k <= 4; k++) { b[2 * k - 1] = Math.Cos(k * a); b[2 * k] = Math.Sin(k * a); }
            for (int i = 0; i < N; i++) { for (int j = 0; j < N; j++) m[i, j] += b[i] * b[j]; m[i, N] += b[i] * r; }
        }
        for (int c = 0; c < N; c++)
        {
            int p = c; for (int i = c + 1; i < N; i++) if (Math.Abs(m[i, c]) > Math.Abs(m[p, c])) p = i;
            if (Math.Abs(m[p, c]) < 1e-9) return new StickAsym(pts.Average(q => q.Radius));
            if (p != c) for (int j = 0; j <= N; j++) (m[c, j], m[p, j]) = (m[p, j], m[c, j]);
            for (int i = 0; i < N; i++) { if (i == c) continue; double f = m[i, c] / m[c, c]; for (int j = c; j <= N; j++) m[i, j] -= f * m[c, j]; }
        }
        double V(int i) => m[i, N] / m[i, i];
        double R = V(0); if (R < 1e-6) return new StickAsym(0);
        double H(int i) => Math.Round(V(i) / R, 6);
        return new StickAsym(Math.Round(R, 6), H(1), H(2), H(3), H(4), H(5), H(6), H(7), H(8));
    }

    /// <summary>Measured outline (corrected = the circle it becomes), for the stick view: n radii at angles (i + 0.5) / n.</summary>
    public double[] Outline(int n)
    {
        var o = new double[n];
        for (int i = 0; i < n; i++) o[i] = R * FactorAt((i + .5) / n * 2 * Math.PI);
        return o;
    }
}

public enum AsymVerdict { Ok, Clipped, TooThick, TooThin, Uneven, TooLarge }

/// <summary>Result of one ring measurement. <paramref name="Repeat"/> = how much the laps differ from each other, relative to the mean radius:
/// an asymmetry of the same size is not a real finding.</summary>
public sealed record AsymResult(AsymVerdict Verdict, StickAsym Fit, double Repeat, int Points, int Rejected)
{
    public double Asymmetry => Fit.Asymmetry;
    /// <summary>The correction may be stored. An uneven trace is refused: it would copy hand movements into the stick.</summary>
    public bool Usable => Verdict == AsymVerdict.Ok && Fit.Valid;
    /// <summary>The asymmetry is not larger than what changes from one lap to the next.</summary>
    public bool Negligible => Asymmetry < Math.Max(.01, Repeat);
    /// <summary>The ring is far from the rest centre: a badly seated ring, or a rest centre that has to be calibrated again.</summary>
    public bool OffCentre => Fit.Offset > .06;
}

/// <summary>Collects a stick turned slowly against the ring. Feed it calibrated positions at any rate; it ends by itself once every direction was passed
/// <see cref="Laps"/> times. Only the outermost point of each pass counts: that is where the stem touches the ring.</summary>
public sealed class RingCapture
{
    public const int Sectors = 24, Laps = 4;
    readonly List<(double Angle, double Radius)>[] passes = [.. Enumerable.Range(0, Sectors).Select(_ => new List<(double, double)>())];
    readonly bool[] armed = new bool[Sectors];
    double peak;

    public bool Running { get; private set; }
    public double Progress { get; private set; }
    /// <summary>Outermost radius of each sector so far (0 = not visited), for the live view.</summary>
    public double[] Live { get; } = new double[Sectors];

    public void Start()
    {
        foreach (var p in passes) p.Clear();
        Array.Fill(armed, true); Array.Clear(Live); peak = 0; Progress = 0; Running = true;
    }
    public void Stop() => Running = false;

    /// <summary>Returns true when this sample completed the measurement.</summary>
    public bool Feed(Vec v)
    {
        if (!Running) return false;
        double r = Math.Sqrt(v.X * v.X + v.Y * v.Y);
        if (!double.IsFinite(r)) return false;
        if (r > peak)
        {   // points taken on the way out to the ring are not contact points: forget those that turn out to be well inside
            peak = r;
            for (int i = 0; i < Sectors; i++) if (passes[i].RemoveAll(p => p.Radius < peak * .7) > 0) { armed[i] = true; Live[i] = passes[i].Count == 0 ? 0 : passes[i].Max(p => p.Radius); }
        }
        if (r < .25 || r < peak * .7) return false;
        double a = Math.Atan2(v.Y, v.X); if (a < 0) a += 2 * Math.PI;
        int s = Math.Min(Sectors - 1, (int)(a / (2 * Math.PI) * Sectors));
        var list = passes[s];
        if (armed[s]) { list.Add((a, r)); armed[s] = false; }                        // a new pass
        else if (list.Count > 0 && r > list[^1].Radius) list[^1] = (a, r);           // still the same pass: keep its outermost point
        for (int d = -2; d <= 2; d++) armed[(s + Sectors / 2 + d) % Sectors] = true;     // the other side may count again: hesitating on the spot is not a lap
        Live[s] = Math.Max(Live[s], r);
        Progress = passes.Sum(p => Math.Min(p.Count, Laps)) / (double)(Sectors * Laps);
        if (Progress < 1) return false;
        Running = false; return true;
    }

    /// <summary>Fits the measured points. <paramref name="through"/> passes them first through a correction already in place, to check it.</summary>
    public AsymResult Result(StickAsym? through = null)
    {
        var pts = new List<(int Sector, double Angle, double Radius)>();
        for (int s = 0; s < Sectors; s++)
            foreach (var (a, r) in passes[s])
            {
                double rr = r;
                if (through is { On: true }) { var c = through.Correct(Math.Cos(a) * r, Math.Sin(a) * r); rr = Math.Sqrt(c.X * c.X + c.Y * c.Y); }
                pts.Add((s, a, rr));
            }
        if (pts.Count < Sectors) return new(AsymVerdict.Uneven, new StickAsym(0), 1, pts.Count, 0);

        // robust fit: a pass where the stem was not pushed onto the ring reads too short; such points are dropped, then the rest is fitted again
        var kept = pts; var fit = FitOf(kept);
        for (int pass = 0; pass < 4; pass++)
        {
            var res = pts.Select(p => p.Radius - fit.R * fit.FactorAt(p.Angle)).ToArray();
            var abs = res.Select(Math.Abs).Order().ToArray();
            double limit = Math.Max(.008, 3 * 1.4826 * abs[abs.Length / 2]);
            var next = pts.Where((_, i) => Math.Abs(res[i]) <= limit).ToList();
            if (next.Count < pts.Count / 2 || next.Select(p => p.Sector).Distinct().Count() < Sectors - 2) break;
            bool same = next.Count == kept.Count; kept = next; fit = FitOf(kept);
            if (same) break;
        }

        // how much the laps differ: in each direction, spread of the distance to the fitted shape; median over the directions
        var spreads = kept.GroupBy(p => p.Sector).Where(g => g.Count() > 1)
            .Select(g => { var e = g.Select(p => p.Radius / fit.R - fit.FactorAt(p.Angle)).ToArray(); return e.Max() - e.Min(); }).Order().ToArray();
        double repeat = spreads.Length == 0 ? 1 : spreads[spreads.Length / 2];
        int rejected = pts.Count - kept.Count;

        var verdict = pts.Count(p => p.Radius >= .985) >= Laps ? AsymVerdict.Clipped
            : fit.R < StickAsym.MinRadius ? AsymVerdict.TooThick
            : fit.R > StickAsym.MaxRadius ? AsymVerdict.TooThin
            : repeat > .03 || rejected > pts.Count * .35 ? AsymVerdict.Uneven
            : !fit.Valid ? AsymVerdict.TooLarge : AsymVerdict.Ok;
        return new(verdict, fit, repeat, pts.Count, rejected);
    }

    static StickAsym FitOf(List<(int Sector, double Angle, double Radius)> pts) => StickAsym.Fit([.. pts.Select(p => (p.Angle, p.Radius))]);
}
