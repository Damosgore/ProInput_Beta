using System.Text.Json.Serialization;
namespace ProInput;

/// <summary>Outer outline of a stick: how far it really reads at full tilt in each direction, after the centre / range calibration. A pad in raw mode does not draw a
/// circle there (diagonals beyond 100 %, some directions short). Correcting it makes full tilt exactly 100 % everywhere without touching the inner travel.</summary>
/// <param name="Full">How the circle is made. True: the whole travel of each direction is scaled so that it ends at 100 % on the physical stop, with no dead travel at the end.
/// False (the only way before 0.14.1, hence the value of a calibration that does not say): the inside is left as it is, what goes beyond 100 % is cut, which leaves dead travel there.</param>
/// <param name="Clipped">The pad stops its axes by itself before the stick touches its stop (see IsClipped).</param>
/// <param name="Push">How far an ordinary push goes compared with the outline drawn while leaning on the stop (0.98 = 2 % less), for each of the same directions. Null = not measured.</param>
/// <param name="Margin">How long before the measured outline 100 % is reached (0.02 = 2 %), so that a push softer than those of the calibration still gives it. 1 % before 0.14.2.</param>
public sealed record StickRim(double[] Radii, bool On = true, bool Full = false, bool Clipped = false, double Margin = .01, double[]? Push = null)
{
    public const int Count = 72;      // one radius every 5°, linear in between
    /// <summary>Margins offered, and the one of a new calibration. The outline keeps the farthest reading of three turns, made while leaning on the stop: a usual push reads a little less.</summary>
    public const double NewMargin = .02, PushMargin = .01, MostMargin = .08;

    public bool Equals(StickRim? o) => o is not null && On == o.On && Full == o.Full && Clipped == o.Clipped && Margin == o.Margin && Same(Radii, o.Radii) && Same(Push, o.Push);
    static bool Same(double[]? a, double[]? b) => ReferenceEquals(a, b) || a != null && b != null && a.AsSpan().SequenceEqual(b);
    public override int GetHashCode() => HashCode.Combine(On, Full, Clipped, Margin, Radii.Length, Radii.Length > 0 ? Radii[0] : 0);

    /// <summary>Where the travel ends in the direction of (x, y): the measured outline, brought back to an ordinary push when that was measured too.</summary>
    public double At(double x, double y)
    {
        double p = Math.Atan2(y, x) / (2 * Math.PI) * Count; if (p < 0) p += Count;
        int i = (int)p; double f = p - i; if (i >= Count) { i = 0; f = 0; }
        int j = i + 1 == Count ? 0 : i + 1; double r = Radii[i] + (Radii[j] - Radii[i]) * f;
        return Push is { } q ? r * (q[i] + (q[j] - q[i]) * f) : r;
    }

    /// <summary>The turns give the shape of the outline, but leaning on the stop reads farther than playing does. These pushes (calibrated coordinates) say by how much. One that stopped well
    /// short of the outline did not reach the stop: left aside. Fewer than half of the eight: the outline is kept as it is, with the wider margin.</summary>
    public StickRim WithPushes(IEnumerable<Vec> pushes)
    {
        var bare = this with { Push = null }; var kept = new List<(double A, double K)>();
        foreach (var v in pushes)
        {
            double r = Math.Sqrt(v.X * v.X + v.Y * v.Y), k = r / bare.At(v.X, v.Y); if (!double.IsFinite(k) || k < .92) continue;
            double a = Math.Atan2(v.Y, v.X) / (2 * Math.PI) * Count; kept.Add((a < 0 ? a + Count : a, Math.Min(1, k)));
        }
        if (kept.Count < 4) return bare;
        kept.Sort(); var q = new double[Count];
        for (int i = 0; i < Count; i++)
        {
            int n = kept.FindIndex(e => e.A >= i); var hi = n >= 0 ? kept[n] : (A: kept[0].A + Count, kept[0].K); var lo = n > 0 ? kept[n - 1] : (A: kept[^1].A - (n == 0 ? Count : 0), kept[^1].K);
            double gap = hi.A - lo.A; q[i] = Math.Round(gap < 1e-9 ? hi.K : lo.K + (hi.K - lo.K) * (i - lo.A) / gap, 5);
        }
        return bare with { Push = q, Margin = PushMargin };
    }

    /// <summary>The same outline, used this way. <paramref name="x"/>, <paramref name="y"/>: the range calibration it goes with.</summary>
    public StickRim Use(bool on, bool full, AxisCal x, AxisCal y) => this with { On = on, Full = full, Clipped = IsClipped(x, y) };

    /// <summary>The pad seems to cut each axis at its own 100 % although the stick goes on: the four ends are the largest value a pad can send, and the outline has flat sides there
    /// (10° and 15° beside each axis, a circle would already be shorter). What happens beyond never reaches the program, and up to there the travel is even.</summary>
    public bool IsClipped(AxisCal x, AxisCal y)
    {
        if (x.Min > -.998 || x.Max < .998 || y.Min > -.998 || y.Max < .998) return false;
        for (int side = 0; side < 4; side++) foreach (int d in (ReadOnlySpan<int>)[-3, -2, 2, 3])
            if (Math.Abs(Radii[(side * Count / 4 + d + Count) % Count] * Math.Cos(d * 2 * Math.PI / Count) - 1) > .015) return false;
        return true;
    }

    /// <summary>Mean distance to a perfect circle (0.067 = 6.7 %), the figure pad testers call circularity error.</summary>
    [JsonIgnore] public double Error => Radii.Average(r => Math.Abs(r - 1));
    [JsonIgnore] public double Min => Radii.Min();
    [JsonIgnore] public double Max => Radii.Max();
    [JsonIgnore] public bool Valid => Radii is { Length: Count } && Margin is >= 0 and <= MostMargin && Radii.All(r => double.IsFinite(r) && r is >= .6 and <= 1.5)
        && (Push == null || Push.Length == Count && Push.All(k => k is >= .9 and <= 1));

    /// <summary>Builds the outline from the outermost positions met in each direction (calibrated coordinates). Null when a part of the turn is missing or makes no sense.</summary>
    public static StickRim? From(IEnumerable<Vec> outermost)
    {
        var pts = outermost.Select(v => (A: Math.Atan2(v.Y, v.X), R: Math.Sqrt(v.X * v.X + v.Y * v.Y))).Where(p => p.R > .5).OrderBy(p => p.A).ToList();
        if (pts.Count < Count / 2) return null;
        // a direction where the stick was never pushed to its stop reads shorter than its neighbours: it is left out, the neighbours fill in
        var kept = new List<(double A, double R)>();
        for (int i = 0; i < pts.Count; i++)
        {
            var near = Enumerable.Range(-3, 7).Select(d => pts[(i + d + pts.Count) % pts.Count].R).Order().ToArray();
            if (pts[i].R >= near[3] * .97) kept.Add(pts[i]);
        }
        var radii = new double[Count];
        for (int i = 0, j = 0; i < Count; i++)
        {
            double a = i * 2 * Math.PI / Count; if (a > Math.PI) a -= 2 * Math.PI;
            j = kept.FindIndex(p => p.A >= a);
            var hi = j >= 0 ? kept[j] : (A: kept[0].A + 2 * Math.PI, kept[0].R);
            var lo = j > 0 ? kept[j - 1] : j == 0 ? (A: kept[^1].A - 2 * Math.PI, kept[^1].R) : kept[^1];
            double gap = hi.A - lo.A; if (gap > 20 * Math.PI / 180) return null;      // a hole in the turn
            radii[i] = Math.Round(gap < 1e-9 ? hi.R : lo.R + (hi.R - lo.R) * (a - lo.A) / gap, 5);
        }
        var rim = new StickRim(radii, Margin: NewMargin); return rim.Valid ? rim : null;
    }
}

/// <summary>Puts both shape corrections together, right after centre and range: the ring (asymmetry at mid travel) and the rim (outer outline).
/// Along each direction the travel is in at most two straight parts, centre → ring → rim, so it stays continuous and always increasing.
/// The rim says nothing about the inside, so without a ring there are two ways, left to the person:
/// - Full: each direction has one sensitivity, from the centre to its stop. Nothing is lost at the end. A pad that clips each axis at 100 % before the stop has a round inner travel
///   (measured on a G7 Pro in raw mode): scaling all of it dented the inner circle at the diagonals, so there only the outer half is adjusted.
/// - Cut: a direction that goes beyond 100 % is only stopped there, a short one is stretched in its outer half. The inside is untouched, the end of the longer directions is dead.</summary>
public static class StickShape
{
    /// <summary>Without a ring measurement, the travel below this is left exactly as it is.</summary>
    public const double Inside = .5;

    public static Vec Correct(double x, double y, StickAsym? asym, StickRim? rim)
    {
        if (rim is not { On: true }) return asym == null ? new(x, y) : asym.Correct(x, y);
        double r = Math.Sqrt(x * x + y * y); if (r < 1e-9) return new(x, y);
        double edge = rim.At(x, y) * (1 - rim.Margin), k; if (!rim.Full) edge = Math.Min(1, edge);
        if (r >= edge) k = 1 / r;
        else
        {
            double rho = rim is { Full: true, Clipped: false } ? 0 : Inside, target = rho;
            if (asym is { On: true }) { double f = asym.Factor(x / r, y / r), ring = asym.R * f; if (ring <= edge - .03) { rho = ring; target = asym.R; } }      // ring at the rim: the rim alone decides
            k = r <= rho ? target / rho : (target + (r - rho) * (1 - target) / (edge - rho)) / r;
        }
        return new(x * k, y * k);
    }
}
