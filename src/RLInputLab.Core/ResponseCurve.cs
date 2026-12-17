using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
namespace RLInputLab;

public enum CurveKind { Power, Sine, Custom }

public readonly record struct CurvePoint(double X, double Y);

/// <summary>The five movable points of a custom response curve. (0,0) and (1,1) are fixed ends. Value equality, so profiles compare correctly.</summary>
public sealed record CurvePoints(CurvePoint P1, CurvePoint P2, CurvePoint P3, CurvePoint P4, CurvePoint P5)
{
    public static CurvePoints Default => new(new(1 / 6.0, 1 / 6.0), new(2 / 6.0, 2 / 6.0), new(3 / 6.0, 3 / 6.0), new(4 / 6.0, 4 / 6.0), new(5 / 6.0, 5 / 6.0));
    public CurvePoint[] ToArray() => [P1, P2, P3, P4, P5];
    public static CurvePoints From(IReadOnlyList<CurvePoint> p) => new(p[0], p[1], p[2], p[3], p[4]);
    public const double MinGap = .01;
    [JsonIgnore] public bool Valid
    {
        get
        {
            var a = ToArray(); double prev = 0;
            foreach (var p in a)
            {
                if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || p.Y < 0 || p.Y > 1) return false;
                if (p.X < prev + MinGap - 1e-9 || p.X > 1 - MinGap + 1e-9) return false;
                prev = p.X;
            }
            return true;
        }
    }
}

/// <summary>Response curves 0..1 → 0..1 shared by sticks and triggers: power, sinusoid and a 5-point custom curve with adjustable smoothing.</summary>
public static class ResponseCurve
{
    const int N = 512;
    static readonly ConditionalWeakTable<object, double[]> cache = new();

    /// <summary>Sinusoid pivoting on the centre (0.5, 0.5): f(t) = t − a·sin(2πt)/(2π). a &gt; 0 is an S-curve (fine near the centre, flat at the end),
    /// a &lt; 0 is its mirror image (reactive near the centre and the end, flat in between). 0 = linear. Monotone for |a| ≤ 1.</summary>
    public static double Sine(double t, double amount)
    {
        t = Math.Clamp(t, 0, 1);
        double a = Math.Clamp(amount, -1, 1);
        return Math.Clamp(t - a * Math.Sin(2 * Math.PI * t) / (2 * Math.PI), 0, 1);
    }

    /// <summary>Evaluates the curve. <paramref name="owner"/> is the settings object, used only as the cache key for the custom-curve lookup table.</summary>
    public static double Eval(object owner, CurveKind kind, double power, double sine, CurvePoints? pts, double smooth, double t)
    {
        t = Math.Clamp(t, 0, 1);
        switch (kind)
        {
            case CurveKind.Sine: return Sine(t, sine);
            case CurveKind.Custom:
                var lut = Lut(owner, pts, smooth);
                double pos = t * N; int i = Math.Min((int)pos, N - 1); double f = pos - i;
                return lut[i] + (lut[i + 1] - lut[i]) * f;
            default: return power == 1 ? t : Math.Pow(t, power);
        }
    }

    // no lambdas here: this runs at thousands of calls per second and must not allocate
    static double[] Lut(object owner, CurvePoints? pts, double smooth)
    {
        if (cache.TryGetValue(owner, out var lut)) return lut;
        lut = Build(pts ?? CurvePoints.Default, smooth);
        cache.AddOrUpdate(owner, lut);
        return lut;
    }

    /// <summary>Samples one curve (for the graphs).</summary>
    public static double[] Samples(CurveKind kind, double power, double sine, CurvePoints? pts, double smooth, int count)
    {
        var owner = new object(); var res = new double[count];
        for (int i = 0; i < count; i++) res[i] = Eval(owner, kind, power, sine, pts, smooth, i / (double)(count - 1));
        return res;
    }

    static double[] Build(CurvePoints pts, double smooth)
    {
        var k = new List<CurvePoint> { new(0, 0) }; k.AddRange(pts.ToArray()); k.Add(new(1, 1));
        int n = k.Count; var d = new double[n - 1]; var m = new double[n];
        for (int i = 0; i < n - 1; i++) d[i] = (k[i + 1].Y - k[i].Y) / Math.Max(1e-9, k[i + 1].X - k[i].X);
        m[0] = d[0]; m[n - 1] = d[n - 2];
        for (int i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2;
        for (int i = 0; i < n - 1; i++)              // Fritsch–Carlson: no overshoot between points
        {
            if (d[i] == 0) { m[i] = 0; m[i + 1] = 0; continue; }
            double a = m[i] / d[i], b = m[i + 1] / d[i], s = a * a + b * b;
            if (s > 9) { double tau = 3 / Math.Sqrt(s); m[i] = tau * a * d[i]; m[i + 1] = tau * b * d[i]; }
        }
        double sm = Math.Clamp(smooth, 0, 1);
        var lut = new double[N + 1]; int seg = 0;
        for (int j = 0; j <= N; j++)
        {
            double x = j / (double)N;
            while (seg < n - 2 && x > k[seg + 1].X) seg++;
            double h = Math.Max(1e-9, k[seg + 1].X - k[seg].X), u = Math.Clamp((x - k[seg].X) / h, 0, 1);
            double lin = k[seg].Y + (k[seg + 1].Y - k[seg].Y) * u;
            double u2 = u * u, u3 = u2 * u;
            double cub = (2 * u3 - 3 * u2 + 1) * k[seg].Y + (u3 - 2 * u2 + u) * h * m[seg] + (-2 * u3 + 3 * u2) * k[seg + 1].Y + (u3 - u2) * h * m[seg + 1];
            lut[j] = Math.Clamp(lin + (cub - lin) * sm, 0, 1);
        }
        lut[0] = 0; lut[N] = 1;
        return lut;
    }
}

/// <summary>Simple dead-zone shape choice: sets the inner dead zone AND the outer gate together.</summary>
public enum ShapePreset { Circular, Square, Cross, Native, Custom }

public static class ShapePresets
{
    public static ShapePreset Of(Stick s) => (s.Shape, s.Gate) switch
    {
        (Inner.Radial, Outer.Circle) => ShapePreset.Circular,
        (Inner.Square, Outer.Square) => ShapePreset.Square,
        (Inner.Axial, Outer.Circle) => ShapePreset.Cross,
        (Inner.Radial, Outer.Native) => ShapePreset.Native,
        _ => ShapePreset.Custom,
    };

    public static Stick With(Stick s, ShapePreset p) => p switch
    {
        ShapePreset.Circular => s with { Shape = Inner.Radial, Gate = Outer.Circle },
        ShapePreset.Square => s with { Shape = Inner.Square, Gate = Outer.Square },
        ShapePreset.Cross => s with { Shape = Inner.Axial, Gate = Outer.Circle },
        ShapePreset.Native => s with { Shape = Inner.Radial, Gate = Outer.Native },
        _ => s,
    };
}

/// <summary>Classifies what the pipeline does at every point of the stick's input square. Drives the stick visualisation.</summary>
public static class ZoneMap
{
    public const byte Normal = 0, Dead = 1, Axis = 2, Max = 3;
    /// <summary>An output counts as "perfectly on an axis" when it is exactly on it or within this angle of it (tan 1.5°). The angle is the same everywhere,
    /// so the zone does not flare near the centre or the rim the way a fixed distance did.</summary>
    public const double AxisSlope = .0262, MaxThreshold = .97;

    /// <summary>n×n grid, row 0 = top (y = +1), column 0 = left (x = −1). Returns the zone class and the output magnitude (0..1) of each cell.</summary>
    public static (byte[] Zone, byte[] Mag) Build(Stick s, int n)
    {
        var zone = new byte[n * n]; var mag = new byte[n * n];
        BuildInto(s, n, zone, mag);
        return (zone, mag);
    }

    /// <summary>Same as <see cref="Build"/> but into caller-owned buffers (at least n×n), so a UI can redraw at high resolution without allocating.</summary>
    public static void BuildInto(Stick s, int n, byte[] zone, byte[] mag)
    {
        var st = s with { X = null, Y = null }; double h = 1.0 / n + 1e-9;      // half a cell
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                double x = -1 + 2 * (i + .5) / n, y = 1 - 2 * (j + .5) / n;
                zone[j * n + i] = Sample(st, x, y, h, out double r);
                mag[j * n + i] = (byte)Math.Clamp(Math.Round(Math.Min(1, r) * 255), 0, 255);
            }
    }

    /// <summary>Classifies one point of the stick square. <paramref name="h"/> is the half-width of the always-visible axis lines; <paramref name="st"/> must have no X/Y override.</summary>
    public static byte Sample(Stick st, double x, double y, double h, out double r)
    {
        var o = Engine.Apply(new Vec(x, y), st);
        double ax = Math.Abs(o.X), ay = Math.Abs(o.Y), m = Math.Max(ax, ay); r = Math.Sqrt(ax * ax + ay * ay);
        if (ax == 0 && ay == 0) return Dead;
        if (m >= MaxThreshold) return Max;
        if (Math.Min(ax, ay) <= m * AxisSlope || Math.Abs(x) <= h || Math.Abs(y) <= h) return Axis;
        return Normal;
    }
}
