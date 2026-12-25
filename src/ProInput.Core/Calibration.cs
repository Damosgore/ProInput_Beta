namespace ProInput;

public enum CalPhase { Idle, Center, Returns, Range, Done }

public sealed record StickCalResult(AxisCal X, AxisCal Y, double Noise, double RecommendedDead, bool CenterStable, bool RangeOk, double[] Gate, StickRim? Rim = null, CenterReturns? Returns = null)
{
    /// <summary>Distance between the centre found from the returns and the one a single release would have given.</summary>
    public double SingleReleaseError { get; init; }
    /// <summary>Outermost raw position met in each direction, to draw the outline again around another centre.</summary>
    public Vec[] Outer { get; init; } = [];

    internal static StickRim? Pushed(StickRim? rim, CenterReturns? ret, AxisCal x, AxisCal y) => ret?.Reach is not { } r ? rim : rim?.WithPushes(r.OfType<Vec>().Select(v => new Vec(x.Apply(v.X), y.Apply(v.Y))));
    /// <summary>Trembling of the pad itself, at the centre or against the stop, whichever is stronger.</summary>
    public double Tremble => Math.Max(Noise, Returns?.EdgeNoise ?? 0);

    /// <summary>The same measurement for someone who does not want the centre moved: the travel and the outline are taken around the pad's own zero, and the recommended
    /// dead zone also has to hide the offset that stays.</summary>
    public StickCalResult AroundZero()
    {
        AxisCal x = new(X.Min, 0, X.Max), y = new(Y.Min, 0, Y.Max); if (!x.Valid || !y.Valid) { x = new(); y = new(); }
        double off = CenterReturns.Dist(default, new(x.Apply(X.Center), y.Apply(Y.Center)));
        return this with
        {
            X = x, Y = y, Rim = Rim == null ? null : Pushed(StickRim.From(Outer.Select(v => new Vec(x.Apply(v.X), y.Apply(v.Y)))), Returns, x, y),
            RecommendedDead = off < .002 ? RecommendedDead : Math.Min(.3, Math.Ceiling((RecommendedDead + off + .003) * 200 - 1e-9) / 200),
        };
    }
}

/// <summary>Guided calibration, independent of the UI. Feed timestamped raw samples; it reports the phase and the result.
/// Phase 1 (rest): centre = median, noise = 99th percentile distance from centre → recommended dead zone.
/// Phase 1b (returns, optional): where each stick rests when let go from eight directions → a better centre and dead zone (see CenterReturns).
/// Phase 2 (rotate): min/max per axis and reachable radius in 36 angular sectors. It has no time limit: it ends when each stick has done its full turns.</summary>
public sealed class CalibrationSession
{
    public const int Sectors = 36;
    public double CenterSeconds { get; init; } = 4;
    /// <summary>Full turns asked for each stick. A few more are taken (up to MostLaps) when some direction was never seen.</summary>
    public const int Laps = 3, MostLaps = 8;
    readonly LapCounter[] laps = [new(), new()]; readonly int[] checkedAt = new int[2]; readonly bool[] covered = new bool[2]; bool forced;
    public double Turns(int side) => laps[side].Turns;
    /// <summary>The three turns are done but a direction is still missing: the stick went round too fast.</summary>
    public bool NeedsMore(int side) => laps[side].Laps >= Laps && !LapsDone(side);
    public bool LapsDone(int side) => laps[side].Laps >= MostLaps || (laps[side].Laps >= Laps && Covered(side));      // looked at again every eighth of a turn, not at every position
    /// <summary>The turns drew a whole outline (see StickRim.From).</summary>
    bool Covered(int side)
    {
        int at = (int)(laps[side].Turns * 8); if (covered[side] || checkedAt[side] == at) return covered[side];
        checkedAt[side] = at;
        int i = side * 2; var c = side == 0 ? lc : rc; var (x, okx) = Axis(c.X, min[i], max[i]); var (y, oky) = Axis(c.Y, min[i + 1], max[i + 1]);
        return covered[side] = !okx || !oky || StickRim.From(Outer(side).Select(v => new Vec(x.Apply(v.X), y.Apply(v.Y)))) != null;
    }
    Vec[] Outer(int side) => [.. far[side].Where((_, i) => farR[side][i] > 0)];
    /// <summary>Also measure where the sticks come back to from eight directions. Has no time limit: it ends when both sticks are done, or with SkipReturns.</summary>
    public bool MeasureReturns { get; init; }
    public ReturnCapture LeftReturns { get; } = new();
    public ReturnCapture RightReturns { get; } = new();
    public CalPhase Phase { get; private set; } = CalPhase.Idle;
    public double Progress { get; private set; }
    public StickCalResult? Left { get; private set; }
    public StickCalResult? Right { get; private set; }
    public double[] GateLeft { get; } = new double[Sectors];
    public double[] GateRight { get; } = new double[Sectors];

    double phaseStart;
    readonly List<Vec> cl = new(), cr = new();
    Vec lc, rc, lrest, rrest; CenterReturns? lret, rret;
    readonly double[] min = new double[4], max = new double[4];
    // outermost position met in each direction (finer than the outline drawn on screen), for the rim correction
    readonly Vec[][] far = [new Vec[StickRim.Count], new Vec[StickRim.Count]]; readonly double[][] farR = [new double[StickRim.Count], new double[StickRim.Count]];

    public void Start(double now) { Reset(); Phase = CalPhase.Center; phaseStart = now; }
    public void Cancel() { Reset(); Phase = CalPhase.Idle; }

    void Reset()
    {
        cl.Clear(); cr.Clear(); Left = Right = null; Progress = 0;
        Array.Fill(min, 0); Array.Fill(max, 0); Array.Clear(GateLeft); Array.Clear(GateRight);
        foreach (var f in farR) Array.Clear(f);
        foreach (var c in laps) c.Reset(); Array.Clear(checkedAt); Array.Clear(covered); forced = false;
    }

    public void Feed(double now, Vec l, Vec r)
    {
        if (Phase == CalPhase.Center)
        {
            if (now - phaseStart >= CenterSeconds) { EndRest(now); return; }   // the sample that ends the phase belongs to neither phase
            if (cl.Count < 20000) { cl.Add(l); cr.Add(r); }
            Progress = Math.Clamp((now - phaseStart) / CenterSeconds, 0, 1);
        }
        else if (Phase == CalPhase.Returns)
        {
            LeftReturns.Feed(now, l); RightReturns.Feed(now, r);
            Progress = (LeftReturns.Count + RightReturns.Count) / (2.0 * ReturnCapture.Directions);
            if (LeftReturns.Complete && RightReturns.Complete) BeginRange(now);
        }
        else if (Phase == CalPhase.Range)
        {
            Track(l, lc, 0, GateLeft); Track(r, rc, 2, GateRight);
            Progress = (Math.Min(1, Turns(0) / Laps) + Math.Min(1, Turns(1) / Laps)) / 2;
            if (LapsDone(0) && LapsDone(1)) Finish();
        }
    }

    static double Median(IEnumerable<double> v) { var a = v.Order().ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
    static double Percentile(IEnumerable<double> v, double p) { var a = v.Order().ToArray(); return a.Length == 0 ? 0 : a[Math.Min(a.Length - 1, (int)Math.Floor(p * (a.Length - 1)))]; }

    /// <summary>Goes on without the missing returns: a stick whose eight directions are done keeps its better centre, the other uses its rest position.</summary>
    public void SkipReturns(double now) { if (Phase == CalPhase.Returns) BeginRange(now); }
    /// <summary>Ends without the missing turns: a stick that did not do them all only gets its centre, its travel and outline are not used.</summary>
    public void SkipLaps() { if (Phase == CalPhase.Range) { forced = true; Finish(); } }

    void EndRest(double now)
    {
        lc = new(Median(cl.Select(v => v.X)), Median(cl.Select(v => v.Y)));
        rc = new(Median(cr.Select(v => v.X)), Median(cr.Select(v => v.Y)));
        lret = rret = null; lrest = lc; rrest = rc;
        if (!MeasureReturns) { BeginRange(now); return; }
        double N(List<Vec> s, Vec c) => Percentile(s.Select(v => CenterReturns.Dist(v, c)), .95);
        LeftReturns.Start(lc, N(cl, lc)); RightReturns.Start(rc, N(cr, rc));
        Phase = CalPhase.Returns; phaseStart = now; Progress = 0;
    }

    void BeginRange(double now)
    {
        if (MeasureReturns)
        {
            lret = LeftReturns.Result() is { Plausible: true } a ? a : null; rret = RightReturns.Result() is { Plausible: true } b ? b : null;
            if (lret != null) lc = lret.Center;
            if (rret != null) rc = rret.Center;
        }
        Phase = CalPhase.Range; phaseStart = now; Progress = 0;
        Array.Fill(min, 0); Array.Fill(max, 0);
    }

    void Track(Vec v, Vec c, int idx, double[] gate)
    {
        double dx = v.X - c.X, dy = v.Y - c.Y; laps[idx / 2].Feed(dx, dy);
        min[idx] = Math.Min(min[idx], v.X); max[idx] = Math.Max(max[idx], v.X);
        min[idx + 1] = Math.Min(min[idx + 1], v.Y); max[idx + 1] = Math.Max(max[idx + 1], v.Y);
        double ang = Math.Atan2(dy, dx); if (ang < 0) ang += 2 * Math.PI;
        int s = Math.Min(Sectors - 1, (int)(ang / (2 * Math.PI) * Sectors));
        double r = Math.Sqrt(dx * dx + dy * dy); gate[s] = Math.Max(gate[s], r);
        int k = Math.Min(StickRim.Count - 1, (int)(ang / (2 * Math.PI) * StickRim.Count));
        if (r > farR[idx / 2][k]) { farR[idx / 2][k] = r; far[idx / 2][k] = v; }
    }

    StickCalResult Build(List<Vec> samples, Vec c, int idx, double[] gate, CenterReturns? ret, Vec rest)
    {
        var dist = samples.Select(v => Math.Sqrt((v.X - c.X) * (v.X - c.X) + (v.Y - c.Y) * (v.Y - c.Y)));
        double noise = Percentile(dist, .99);
        double spreadX = samples.Count == 0 ? 0 : samples.Max(v => v.X) - samples.Min(v => v.X);
        double spreadY = samples.Count == 0 ? 0 : samples.Max(v => v.Y) - samples.Min(v => v.Y);
        bool stable = samples.Count >= 20 && spreadX <= .08 && spreadY <= .08;
        double rec = noise < .002 ? 0 : Math.Min(.3, Math.Ceiling((noise * 1.5 + .005) * 200) / 200);
        if (ret != null) { noise = ret.Noise; stable = true; rec = ret.RecommendedDead; }
        bool turned = !forced || laps[idx / 2].Laps >= Laps;
        var (ax, okx) = Axis(c.X, turned ? min[idx] : c.X, turned ? max[idx] : c.X);
        var (ay, oky) = Axis(c.Y, turned ? min[idx + 1] : c.Y, turned ? max[idx + 1] : c.Y);
        var outer = Outer(idx / 2);
        var rim = okx && oky ? StickCalResult.Pushed(StickRim.From(outer.Select(v => new Vec(ax.Apply(v.X), ay.Apply(v.Y)))), ret, ax, ay) : null;
        return new(ax, ay, noise, rec, stable, okx && oky, (double[])gate.Clone(), rim, ret) { SingleReleaseError = ret == null ? 0 : CenterReturns.Dist(rest, c), Outer = outer };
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
        Left = Build(cl, lc, 0, GateLeft, lret, lrest);
        Right = Build(cr, rc, 2, GateRight, rret, rrest);
        Phase = CalPhase.Done; Progress = 1;
    }

    /// <summary>Applies the range when the stick was moved fully and, each on its own, the measured centre, the recommended dead zone and the circular rim. None of the
    /// three needs another. The outline is kept either way, so it can be switched on later without measuring again. Nothing is used when the stick moved at rest.</summary>
    public static Profile Apply(Profile p, StickCalResult? l, StickCalResult? r, bool applyDeadZone, bool roundRim = false, bool centre = true, bool fullTravel = true)
    {
        static Stick Merge(Stick s, StickCalResult? res, bool dz, bool round, bool centre, bool full)
        {
            if (res == null || !res.CenterStable) return s;
            if (!centre) res = res.AroundZero();
            var x = res.RangeOk ? res.X : new AxisCal(-1, res.X.Center, 1);
            var y = res.RangeOk ? res.Y : new AxisCal(-1, res.Y.Center, 1);
            var next = s with { X = x, Y = y, Asym = s.Asym?.Rebase(s.CalX, s.CalY, x, y), Rim = res.Rim?.Use(round, full, x, y) };
            if (dz && res.RecommendedDead > s.Dead) next = next with { Dead = res.RecommendedDead };
            return next.Valid ? next : s;
        }
        return p with { Left = Merge(p.Left, l, applyDeadZone, roundRim, centre, fullTravel), Right = Merge(p.Right, r, applyDeadZone, roundRim, centre, fullTravel) };
    }
}
