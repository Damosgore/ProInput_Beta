namespace ProInput;

/// <summary>A stick that is not moved, seen from very close: how far its position wanders by itself, before and after the tremble filter. The window covers the last seconds, so that a
/// trembling that only shows now and then is not missed. Independent of the interface; the filter runs here with the threshold being chosen, before it is saved.</summary>
public sealed class TrembleWatch
{
    public const double Seconds = 5, QuietSeconds = 4;
    const double Settle = .3, Calm = .02, Away = .03, Slice = .05, TrailSeconds = 2.5, TrailStep = .004;
    static readonly double[] Ranges = [.0025, .005, .01, .02, .05];

    /// <summary>What happened in one short moment: the sums for the middle, the four extreme positions for the width.</summary>
    sealed class Bit(double t, Vec v)
    {
        public readonly double T = t; public double X = v.X, Y = v.Y; public int N = 1; public readonly Vec[] Ends = [v, v, v, v];
        public void Add(Vec v) { X += v.X; Y += v.Y; N++; if (v.X < Ends[0].X) Ends[0] = v; if (v.X > Ends[1].X) Ends[1] = v; if (v.Y < Ends[2].Y) Ends[2] = v; if (v.Y > Ends[3].Y) Ends[3] = v; }
    }
    sealed class Span
    {
        readonly List<Bit> bits = [];
        public void Clear() => bits.Clear();
        public void Add(double t, Vec v) { if (bits.Count == 0 || t - bits[^1].T >= Slice) { bits.Add(new(t, v)); while (t - bits[0].T > Seconds) bits.RemoveAt(0); } else bits[^1].Add(v); }
        public (Vec Middle, double Far) Look()
        {
            if (bits.Count == 0) return default; double n = bits.Sum(b => b.N); var m = new Vec(bits.Sum(b => b.X) / n, bits.Sum(b => b.Y) / n);
            double far = bits.Max(b => b.Ends.Max(e => CenterReturns.Dist(e, m))); return (m, far < 1e-9 ? 0 : far);
        }
    }

    readonly StickFilterRun run = new(); readonly Span before = new(), after = new(); readonly List<(double T, Vec V)> trail = [];
    double limit = -1, from, first; Vec firstAt, sum; int count;

    /// <summary>The stick stays in one place, and the figures below mean something.</summary>
    public bool Settled { get; private set; }
    public Vec Raw { get; private set; } public Vec Out { get; private set; }
    /// <summary>Middle of the view.</summary>
    public Vec Centre { get; private set; }
    /// <summary>Farthest from the middle in the last seconds, raw and filtered.</summary>
    public double Before { get; private set; } public double After { get; private set; }
    /// <summary>The filtered position has not changed at all for a while.</summary>
    public bool Quiet { get; private set; }
    /// <summary>Half the width of the view.</summary>
    public double Range { get; private set; } = .01;
    public IEnumerable<Vec> Trail => trail.Select(p => p.V);

    public void Reset() { run.Reset(); limit = -1; Lose(); trail.Clear(); }
    void Lose() { Settled = Quiet = false; count = 0; before.Clear(); after.Clear(); Before = After = 0; }

    /// <param name="threshold">Threshold of the filter, 0 = off.</param>
    public void Feed(double t, Vec v, double threshold)
    {
        if (threshold != limit) { limit = threshold; run.Reset(); after.Clear(); from = t; }
        Raw = v; Out = threshold > 0 ? run.Feed(t, v, new(true, threshold), default) : v;
        if (trail.Count == 0 || t - trail[^1].T >= TrailStep) { trail.Add((t, v)); int old = 0; while (old < trail.Count && t - trail[old].T > TrailSeconds) old++; if (old > 0) trail.RemoveRange(0, old); }
        if (!Settled)
        {
            if (count == 0 || CenterReturns.Dist(v, firstAt) > Calm) { first = t; firstAt = v; sum = default; count = 0; }
            sum = new(sum.X + v.X, sum.Y + v.Y); count++; if (t - first < Settle) return;
            Settled = true; Centre = new(sum.X / count, sum.Y / count); from = t; trail.Clear(); return;
        }
        if (CenterReturns.Dist(v, Centre) > Away) { Lose(); return; }
        before.Add(t, v); if (t - from >= .1) after.Add(t, Out);      // the filter needs an instant to hold its position
    }

    /// <summary>Works the figures out: once per picture, not once per reading.</summary>
    public void Look(double t)
    {
        if (!Settled) return;
        var (m, far) = before.Look(); Before = far; After = after.Look().Far; Quiet = t - from >= QuietSeconds && After == 0;
        double need = 1.6 * Math.Max(.0015, Math.Max(far, Math.Max(0, limit))); Range = Ranges.FirstOrDefault(r => r >= need, Ranges[^1]);
        if (far > 0 && CenterReturns.Dist(m, Centre) > .3 * Range) Centre = m;
    }
}

/// <summary>Where a stick comes to rest each time it is let go, for the first question of the guided tuning: in any direction, as many times as wanted.</summary>
public sealed class RestMarks
{
    public const int Wanted = 4, Most = 24; const double Out = .4, Near = .3, Still = .35, Calm = .012;
    readonly List<(double T, Vec V)> window = []; bool armed = true;
    public List<Vec> Marks { get; } = [];
    public void Reset() { Marks.Clear(); window.Clear(); armed = true; }

    /// <param name="v">Calibrated position: what the dead zone works on.</param>
    public void Feed(double t, Vec v)
    {
        double r = Math.Sqrt(v.X * v.X + v.Y * v.Y); if (r > Out) armed = true;
        if (!armed || r > Near) { window.Clear(); return; }
        window.Add((t, v)); if (window.Any(w => Math.Max(Math.Abs(w.V.X - v.X), Math.Abs(w.V.Y - v.Y)) > Calm)) { window.Clear(); window.Add((t, v)); return; }
        if (t - window[0].T < Still) return;
        var half = window.Skip(window.Count / 2).ToList(); Marks.Add(new(half.Average(w => w.V.X), half.Average(w => w.V.Y))); if (Marks.Count > Most) Marks.RemoveAt(0);
        armed = false; window.Clear();
    }

    /// <summary>How large a dead zone of this shape has to be to hold this position.</summary>
    public static double Size(Vec v, Inner shape) => shape == Inner.Radial ? Math.Sqrt(v.X * v.X + v.Y * v.Y) : Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
    public double Farthest(Inner shape) => Marks.Count == 0 ? 0 : Marks.Max(m => Size(m, shape));
    /// <summary>How far the middle of the marks is from the centre: beyond a few percent the stick is off centre, and only a calibration gives the lost travel back.</summary>
    public double Offset => Marks.Count == 0 ? 0 : Math.Sqrt(Math.Pow(Marks.Average(m => m.X), 2) + Math.Pow(Marks.Average(m => m.Y), 2));
}

/// <summary>A few short vibrations, one after the other: as many as the number of the profile. Says when the motors start and stop, knows nothing of the pad.</summary>
public sealed class PulseTrain(long frequency)
{
    public const int Most = 9; const double On = .1, Off = .14;
    int left; bool vibrating; long next;
    public bool Active => left > 0;
    long In(double s) => (long)(s * frequency);
    /// <summary>Starts again from the first one. <paramref name="busy"/>: the pad is vibrating for the game, it is silenced for an instant first, so that the first one can be told apart.</summary>
    public void Start(int times, long now, bool busy) { next = now + (busy || vibrating ? In(Off) : 0); left = Math.Clamp(times, 0, Most); vibrating = false; }
    public void Stop() { left = 0; vibrating = false; }
    /// <summary>true = start the motors, false = stop them, null = nothing to do now.</summary>
    public bool? Step(long now)
    {
        if (left == 0 || now < next) return null;
        if (vibrating) { vibrating = false; left--; next = now + In(Off); return false; }
        vibrating = true; next = now + In(On); return true;
    }
}
