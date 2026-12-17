namespace RLInputLab;

public enum CalPhase { Idle, Center, Range, Done }

public sealed record StickCalResult(AxisCal X, AxisCal Y, double Noise, double RecommendedDead, bool CenterStable, bool RangeOk, double[] Gate);

/// <summary>Guided calibration, independent of the UI. Feed timestamped raw samples; it reports the phase and the result.
/// Phase 1 (rest): centre = median, noise = 99th percentile distance from centre → recommended dead zone.
/// Phase 2 (rotate): min/max per axis and reachable radius in 36 angular sectors.</summary>
public sealed class CalibrationSession
{
    public const int Sectors = 36;
    public double CenterSeconds { get; init; } = 4;
    public double RangeSeconds { get; init; } = 10;
    public CalPhase Phase { get; private set; } = CalPhase.Idle;
    public double Progress { get; private set; }
    public StickCalResult? Left { get; private set; }
    public StickCalResult? Right { get; private set; }
    public double[] GateLeft { get; } = new double[Sectors];
    public double[] GateRight { get; } = new double[Sectors];

    double phaseStart;
    readonly List<Vec> cl = new(), cr = new();
    Vec lc, rc;
    readonly double[] min = new double[4], max = new double[4];

    public void Start(double now) { Reset(); Phase = CalPhase.Center; phaseStart = now; }
    public void Cancel() { Reset(); Phase = CalPhase.Idle; }

    void Reset()
    {
        cl.Clear(); cr.Clear(); Left = Right = null; Progress = 0;
        Array.Fill(min, 0); Array.Fill(max, 0); Array.Clear(GateLeft); Array.Clear(GateRight);
    }

    public void Feed(double now, Vec l, Vec r)
    {
        if (Phase == CalPhase.Center)
        {
            if (now - phaseStart >= CenterSeconds) { BeginRange(now); return; }   // the sample that ends the phase belongs to neither phase
            if (cl.Count < 20000) { cl.Add(l); cr.Add(r); }
            Progress = Math.Clamp((now - phaseStart) / CenterSeconds, 0, 1);
        }
        else if (Phase == CalPhase.Range)
        {
            Track(l, lc, 0, GateLeft); Track(r, rc, 2, GateRight);
            Progress = Math.Clamp((now - phaseStart) / RangeSeconds, 0, 1);
            if (now - phaseStart >= RangeSeconds) Finish();
        }
    }

    static double Median(IEnumerable<double> v) { var a = v.Order().ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
    static double Percentile(IEnumerable<double> v, double p) { var a = v.Order().ToArray(); return a.Length == 0 ? 0 : a[Math.Min(a.Length - 1, (int)Math.Floor(p * (a.Length - 1)))]; }

    void BeginRange(double now)
    {
        lc = new(Median(cl.Select(v => v.X)), Median(cl.Select(v => v.Y)));
        rc = new(Median(cr.Select(v => v.X)), Median(cr.Select(v => v.Y)));
        Phase = CalPhase.Range; phaseStart = now; Progress = 0;
        Array.Fill(min, 0); Array.Fill(max, 0);
    }

    void Track(Vec v, Vec c, int idx, double[] gate)
    {
        double dx = v.X - c.X, dy = v.Y - c.Y;
        min[idx] = Math.Min(min[idx], v.X); max[idx] = Math.Max(max[idx], v.X);
        min[idx + 1] = Math.Min(min[idx + 1], v.Y); max[idx + 1] = Math.Max(max[idx + 1], v.Y);
        double ang = Math.Atan2(dy, dx); if (ang < 0) ang += 2 * Math.PI;
        int s = Math.Min(Sectors - 1, (int)(ang / (2 * Math.PI) * Sectors));
        gate[s] = Math.Max(gate[s], Math.Sqrt(dx * dx + dy * dy));
    }

    StickCalResult Build(List<Vec> samples, Vec c, int idx, double[] gate)
    {
        var dist = samples.Select(v => Math.Sqrt((v.X - c.X) * (v.X - c.X) + (v.Y - c.Y) * (v.Y - c.Y)));
        double noise = Percentile(dist, .99);
        double spreadX = samples.Count == 0 ? 0 : samples.Max(v => v.X) - samples.Min(v => v.X);
        double spreadY = samples.Count == 0 ? 0 : samples.Max(v => v.Y) - samples.Min(v => v.Y);
        bool stable = samples.Count >= 20 && spreadX <= .08 && spreadY <= .08;
        double rec = noise < .002 ? 0 : Math.Min(.3, Math.Ceiling((noise * 1.5 + .005) * 200) / 200);
        var (ax, okx) = Axis(c.X, min[idx], max[idx]);
        var (ay, oky) = Axis(c.Y, min[idx + 1], max[idx + 1]);
        return new(ax, ay, noise, rec, stable, okx && oky, (double[])gate.Clone());
    }

    static (AxisCal, bool) Axis(double center, double mn, double mx)
    {
        bool ok = center - mn > .5 && mx - center > .5;
        double cc = Math.Clamp(center, -.9, .9);
        var cal = ok ? new AxisCal(Math.Max(-1, mn), cc, Math.Min(1, mx)) : new AxisCal(-1, cc, 1);
        return cal.Valid ? (cal, ok) : (new AxisCal(-1, cc, 1), false);
    }

    void Finish()
    {
        Left = Build(cl, lc, 0, GateLeft);
        Right = Build(cr, rc, 2, GateRight);
        Phase = CalPhase.Done; Progress = 1;
    }

    /// <summary>Applies the measured centre when stable, the range when the stick was moved fully, and optionally the recommended dead zone.</summary>
    public static Profile Apply(Profile p, StickCalResult? l, StickCalResult? r, bool applyDeadZone)
    {
        static Stick Merge(Stick s, StickCalResult? res, bool dz)
        {
            if (res == null || !res.CenterStable) return s;
            var x = res.RangeOk ? res.X : new AxisCal(-1, res.X.Center, 1);
            var y = res.RangeOk ? res.Y : new AxisCal(-1, res.Y.Center, 1);
            var next = s with { X = x, Y = y };
            if (dz && res.RecommendedDead > s.Dead) next = next with { Dead = res.RecommendedDead };
            return next.Valid ? next : s;
        }
        return p with { Left = Merge(p.Left, l, applyDeadZone), Right = Merge(p.Right, r, applyDeadZone) };
    }
}
