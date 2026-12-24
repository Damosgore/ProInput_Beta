using System.Text.Json.Serialization;
namespace ProInput;

/// <summary>Outer outline of a stick: how far it really reads at full tilt in each direction, after the centre / range calibration. A pad in raw mode does not draw a
/// circle there (diagonals beyond 100 %, some directions short). Correcting it makes full tilt exactly 100 % everywhere without touching the inner travel.</summary>
public sealed record StickRim(double[] Radii, bool On = true)
{
    public const int Count = 72;      // one radius every 5°, linear in between
    /// <summary>Full output is reached 1 % before the measured rim: a slightly softer push, or measurement noise, still gives 100 % in every direction.</summary>
    public const double Margin = .99;

    public bool Equals(StickRim? o) => o is not null && On == o.On && (ReferenceEquals(Radii, o.Radii) || Radii.AsSpan().SequenceEqual(o.Radii));
    public override int GetHashCode() => HashCode.Combine(On, Radii.Length, Radii.Length > 0 ? Radii[0] : 0);

    /// <summary>Measured radius in the direction of (x, y).</summary>
    public double At(double x, double y)
    {
        double p = Math.Atan2(y, x) / (2 * Math.PI) * Count; if (p < 0) p += Count;
        int i = (int)p; double f = p - i; if (i >= Count) { i = 0; f = 0; }
        return Radii[i] + (Radii[i + 1 == Count ? 0 : i + 1] - Radii[i]) * f;
    }

    /// <summary>Mean distance to a perfect circle (0.067 = 6.7 %), the figure pad testers call circularity error.</summary>
    [JsonIgnore] public double Error => Radii.Average(r => Math.Abs(r - 1));
    [JsonIgnore] public double Min => Radii.Min();
    [JsonIgnore] public double Max => Radii.Max();
    [JsonIgnore] public bool Valid => Radii is { Length: Count } && Radii.All(r => double.IsFinite(r) && r is >= .6 and <= 1.5);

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
        var rim = new StickRim(radii); return rim.Valid ? rim : null;
    }
}

/// <summary>Puts both shape corrections together, right after centre and range: the ring (asymmetry at mid travel) and the rim (outer outline).
/// Along each direction the travel is in at most two straight parts, centre → ring → rim, so it stays continuous and always increasing.
/// The rim says nothing about the inside: a pad often clips each axis at 100 % while its diagonals go on to 109 %, over an inner travel that is round. So a direction
/// that goes beyond 100 % is only stopped there, and a short one is stretched in its outer half only. Scaling the whole travel dented the inner circle at the diagonals.</summary>
public static class StickShape
{
    /// <summary>Without a ring measurement, the travel below this is left exactly as it is.</summary>
    public const double Inside = .5;

    public static Vec Correct(double x, double y, StickAsym? asym, StickRim? rim)
    {
        if (rim is not { On: true }) return asym == null ? new(x, y) : asym.Correct(x, y);
        double r = Math.Sqrt(x * x + y * y); if (r < 1e-9) return new(x, y);
        double edge = Math.Min(1, rim.At(x, y) * StickRim.Margin), k;
        if (r >= edge) k = 1 / r;
        else
        {
            double rho = Inside, target = Inside;
            if (asym is { On: true }) { double f = asym.Factor(x / r, y / r); rho = asym.R * f; target = asym.R; if (rho > edge - .03) rho = target = Inside; }      // ring at the rim: the rim alone decides
            k = r <= rho ? target / rho : (target + (r - rho) * (1 - target) / (edge - rho)) / r;
        }
        return new(x * k, y * k);
    }
}
