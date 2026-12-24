namespace ProInput;

/// <summary>Disc-to-square FG-squircular mapping (C. Fong, "Analytical Methods for Squaring the Disc", 2014), in its radial form: the direction of the input is kept
/// exactly (no angle shift), the four axes are left as they are, the rim of the disc reaches the edge of the square, and the stretch grows progressively with the
/// radius (diagonal: x1.005 at 20 %, x1.035 at 50 %, x1.18 at 90 %, x1.41 at 100 %).
/// Derivation: the square-to-disc map multiplies x and y by the same factor, so the radius rho of the disc and the radius R of the square along one direction satisfy
/// rho² = R² − R⁴·cos²·sin²; solving for R gives R² = 2·rho² / (1 + √(1 − rho²·sin²(2θ))).</summary>
public static class SquircleMap
{
    /// <summary>Factor R/rho for a disc radius <paramref name="rho"/> (0..1) along the unit direction (dx, dy).</summary>
    public static double Factor(double rho, double dx, double dy)
    {
        double k = 2 * dx * dy;
        return Math.Sqrt(2 / (1 + Math.Sqrt(Math.Max(0, 1 - rho * rho * k * k))));
    }

    /// <summary>(u, v) inside the unit disc → (x, y) inside the square [-1, 1]², same direction. Points beyond the disc are brought back to its rim first.</summary>
    public static Vec DiscToSquare(double u, double v)
    {
        double rho = Math.Sqrt(u * u + v * v);
        if (rho == 0) return default;
        double dx = u / rho, dy = v / rho; rho = Math.Min(rho, 1);
        double r = rho * Factor(rho, dx, dy);
        return new(Math.Clamp(dx * r, -1, 1), Math.Clamp(dy * r, -1, 1));
    }
}

/// <summary>Analog pipeline: calibration → dead zones / outer gate → response curve → gain → quantisation.</summary>
public static class Engine
{
    /// <summary>Quantise so that the whole axis, from one end to the other, has 2^bits distinct values: "8 bits" = 256 positions over the full axis (128 on
    /// each side of the centre), the usual way an axis resolution is stated. Zero and both ends are exact; the grid is asymmetric like XInput (one more step
    /// on the negative side). Until 0.12.1 ProInput counted 2^bits from the centre to the edge instead (twice as fine for the same number).</summary>
    public static double Quant(double v, int bits)
    {
        v = Math.Clamp(v, -1, 1);
        if (bits == 0) return v;
        int n = 1 << (bits - 1);          // positions on each side of the centre
        int scale = v < 0 ? n : n - 1;
        return Math.Round(v * scale, MidpointRounding.AwayFromZero) / scale;
    }

    static double Remap(double r, double d, double a, double o) => r <= d ? 0 : a + (1 - a) * Math.Clamp((r - d) / (1 - o - d), 0, 1);

    public static Vec Apply(Vec raw, Stick s)
    {
        if (s.Bypass) return raw;
        double x = s.CalX.Apply(raw.X), y = s.CalY.Apply(raw.Y);
        if (s.Asym != null || s.Rim != null) { var even = StickShape.Correct(x, y, s.Asym, s.Rim); x = even.X; y = even.Y; }      // before everything else: the settings then act on an even stick
        double r = Math.Sqrt(x * x + y * y), m = Math.Max(Math.Abs(x), Math.Abs(y));
        if (r > 1 && s.Gate == Outer.Circle) { m /= r; x /= r; y /= r; r = 1; }
        if (s.Shape == Inner.Axial)
        {
            if (m > 0 && s.Gate == Outer.Square) { double k = Math.Min(r, 1) / m; x *= k; y *= k; }
            else if (r > 0 && s.Gate is Outer.SquircleSquare or Outer.EllipticalSquare) { var q = SquircleMap.DiscToSquare(x, y); x = q.X; y = q.Y; }
            x = Math.Sign(x) * Remap(Math.Abs(x), s.Dead, 0, s.OuterDead);
            y = Math.Sign(y) * Remap(Math.Abs(y), s.Dead, 0, s.OuterDead);
        }
        else if (s.Dead != 0 || s.OuterDead != 0 || s.Gate is Outer.Square or Outer.SquircleSquare or Outer.EllipticalSquare)
        {
            // Everything is measured along the ray through the input, in the stick's own (raw) coordinates:
            //   D = distance where the dead zone ends (circle: d, square: d / mh), B = distance where the input range ends, O = where the output range ends.
            // mh is the largest component of the unit direction (0.707..1): a square of half-size 1 reaches 1/mh along that ray.
            if (m == 0) return default;
            double mh = m / r, dz = s.Shape == Inner.Square ? s.Dead / mh : s.Dead;
            bool round = s.Gate == Outer.Native && s.Rim is { On: true };      // a native pad whose rim was made circular
            double inEdge = s.Gate == Outer.Native && !round ? 1 / mh : 1;          // native pads reach the square, circle / square gates assume a circular range
            double outEdge = s.Gate == Outer.Circle || round ? 1 : 1 / mh;         // the square gate stretches that circle onto the square
            if (r <= dz) return default;
            double u = Math.Clamp((r - dz) / Math.Max(inEdge * (1 - s.OuterDead) - dz, 1e-6), 0, 1);
            if (s.Gate is Outer.SquircleSquare or Outer.EllipticalSquare)
            {
                // progressive and angle-preserving: the axes stay put, the diagonals grow more and more toward the rim, the direction of the push never changes
                var q = SquircleMap.DiscToSquare(x / r * u, y / r * u); x = q.X; y = q.Y;
            }
            else { double k = outEdge * u / r; x *= k; y *= k; }
        }
        if (s.HasCurve)
        {
            double rr = Math.Sqrt(x * x + y * y);
            if (rr > 0 && rr < 1) { double k = s.ApplyCurve(rr) / rr; x *= k; y *= k; }
        }
        // The anti dead zone comes after the response curve and BEFORE the gains and the quantisation: at this point the output magnitude never falls
        // between 0 and Anti. Applied before the curve, a curve below the diagonal (like a custom curve) shrank it and the real value no longer matched the setting.
        // The later stages can still move it: a gain below 100 % scales the result down and a coarse grid rounds it, so the final output can sit slightly under Anti.
        // It acts on the magnitude, so a per-axis offset cannot make the minor axis jump when sliding along the rim next to an axis.
        if (s.Anti > 0)
        {
            double rr = Math.Sqrt(x * x + y * y);
            if (rr > 0 && rr < 1) { double k = (s.Anti + (1 - s.Anti) * rr) / rr; x *= k; y *= k; }
        }
        return new(Quant(x * s.GainX, s.Bits), Quant(y * s.GainY, s.Bits));
    }

    /// <summary>Distinct positions over the whole axis for a bit depth (0 = native 16-bit).</summary>
    public static int Levels(int bits) => bits == 0 ? 65536 : 1 << bits;

    /// <summary>Transfer curve of a stick along one axis (input 0..1 → output 0..1), exactly as the pipeline computes it. Used by the graphs.</summary>
    public static double[] CurveSamples(Stick stick, int count)
    {
        var res = new double[count]; var st = stick.WithoutCalibration();      // one instance: a custom curve builds its table once
        for (int i = 0; i < count; i++) res[i] = Math.Abs(Apply(new Vec(i / (double)(count - 1), 0), st).X);
        return res;
    }
}
