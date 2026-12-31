namespace ProInput;

/// <summary>One axis of a stick that nobody touches, in the scale of the stick (1 = from the centre to the edge).</summary>
/// <param name="Each">Standard deviation of the readings, the same figure as the rest of the resolution test; 0 = the pad says nothing new.</param><param name="Reach">The farthest reading from the rest position.</param>
/// <param name="Real">Positions told apart from one edge to the other, with one reading and (<paramref name="Even"/>) with the average of one millisecond; 0 = no noise, only the steps of the pad count.</param>
/// <param name="Tone">Frequency in Hz of a steady interference, and <paramref name="Share"/>, its part of the noise; 0 = none.</param>
public sealed record NoiseAxis(double Each, double Center, double Reach, double Real, double Even, double Tone, double Share)
{
    /// <summary>Exactly 0 all the time: a dead zone inside the pad most likely hides whatever noise there is. A sensor alone never rests exactly there.</summary>
    public bool Hidden => Each == 0 && Reach < HeldStick.Nothing && Math.Abs(Center) < HeldStick.Nothing;
    /// <summary>The stick was held away from its centre during the measure, with a rubber band for instance.</summary>
    public bool Held => Math.Abs(Center) >= HeldStick.Aside;
}

/// <summary>A stick held a little away from its centre, out of a dead zone that the pad cannot turn off.</summary>
public static class HeldStick
{
    /// <summary>Where to hold it on each axis, as shares of the travel: far enough to leave most dead zones, near enough for the measure to accept it.</summary>
    public const double From = .10, To = .25;
    /// <summary>From here a stick is said to be held: worn ones rest nearer to the centre.</summary>
    internal const double Aside = .07, Nothing = 5e-5;
    public static bool Good(double axis) => Math.Abs(axis) is >= From and <= To;
}

/// <summary>The four axes in order: left horizontal, left vertical, right horizontal, right vertical.</summary>
/// <param name="Every">Time between two readings of the pad, in seconds; 0 = not known, the pad is too quiet.</param><param name="Group">Readings averaged in one millisecond; 1 = nothing to average.</param>
public sealed record NoiseResult(NoiseAxis[] Axes, double Every, int Group)
{
    /// <summary>Some axis is hidden by a dead zone: its noise is not known.</summary>
    public bool AnyHidden => Axes.Any(a => a.Hidden);
    public bool AnyHeld => Axes.Any(a => a.Held);
    /// <summary>The axis with clearly more noise than the others, and how many times more than the middle one of the three; null when they are alike.</summary>
    public (int Axis, double Times)? Loudest()
    {
        int top = Enumerable.Range(0, 4).MaxBy(i => Axes[i].Each); double usual = Axes.Where((_, i) => i != top).Select(a => a.Each).Order().ElementAt(1); return usual > 0 && Axes[top].Each >= 1.5 * usual ? (top, Axes[top].Each / usual) : null;
    }
}

/// <summary>Both sticks let go for ten seconds: how much each axis trembles by itself. A stick that moves starts it again.</summary>
public sealed class NoiseCapture
{
    public const double Seconds = 10; public const int Columns = 500; const double Settle = .5, Slice = .05, Near = .3;
    readonly List<(double T, double[] V)> run = []; readonly List<double> pace = []; readonly double[] sum = new double[4]; double[]? rest; double began, from, slice, last; int n, column;

    public bool Running { get; private set; }
    /// <summary>Seconds measured so far.</summary>
    public double Elapsed => Math.Clamp(last - from - Settle, 0, Seconds);
    /// <summary>A stick moved a moment ago: the measure started again.</summary>
    public bool Moved { get; private set; }
    /// <summary>Lowest and highest reading of each axis in each fiftieth of a second, and how many of these are filled.</summary>
    public (double Low, double High)[][] Trace { get; } = [.. Enumerable.Range(0, 4).Select(_ => new (double, double)[Columns])];
    public int Filled => column;
    public double Center(int axis) => rest?[axis] ?? 0;

    public void Start() { run.Clear(); began = double.NaN; Moved = false; Running = true; last = from = 0; column = 0; rest = null; }
    void Again(double t) { run.Clear(); pace.Clear(); Array.Clear(sum); n = 0; rest = null; from = slice = last = t; column = 0; }

    /// <summary>True when this position completes the measurement.</summary>
    public bool Feed(double t, Vec l, Vec r)
    {
        if (!Running) return false; if (double.IsNaN(began)) { began = t; Again(t); }
        double[] v = [l.X, l.Y, r.X, r.Y]; last = t;
        if (run.Count == 0 || !v.AsSpan().SequenceEqual(run[^1].V)) { if (run.Count > 0 && t > run[^1].T) pace.Add(t - run[^1].T); run.Add((t, v)); }
        for (int i = 0; i < 4; i++) sum[i] += v[i]; n++;
        if (t - slice >= Slice)
        {   // the average of a slice hardly feels the noise; a pad that wanders by itself is still measured in the end
            var mean = sum.Select(s => s / n).ToArray(); double most = t - began > 20 ? .04 : .01; bool moved = mean.Any(m => Math.Abs(m) > Near) || rest != null && mean.Zip(rest, (a, b) => Math.Abs(a - b)).Max() > most;
            if (moved) { Moved = true; Again(t); return false; } rest ??= mean; Array.Clear(sum); n = 0; slice = t; if (Elapsed > 1) Moved = false;
        }
        double done = t - from - Settle; if (done < 0) return false; int at = Math.Min(Columns, (int)(done / Seconds * Columns) + 1);
        for (; column < at; column++) for (int i = 0; i < 4; i++) Trace[i][column] = (v[i], v[i]);
        for (int i = 0; i < 4; i++) { ref var c = ref Trace[i][column - 1]; c = (Math.Min(c.Low, v[i]), Math.Max(c.High, v[i])); }
        if (done >= Seconds) Running = false; return !Running;
    }

    public NoiseResult? Result()
    {
        if (Running || run.Count == 0 || Elapsed < Seconds) return null; double every = Noise.Pace(pace), step = every > 0 ? every : .001, open = from + Settle, end = open + Seconds; int group = Math.Max(1, (int)Math.Round(.001 / step)), held = Math.Max(0, run.FindLastIndex(q => q.T <= open));
        return new([.. Enumerable.Range(0, 4).Select(i =>
        {
            var q = run.Skip(held).Select(z => (Math.Max(z.T, open), z.V[i])).ToList(); q.Add((end, q[^1].Item2)); return Axis(Noise.Held([.. q], step), step, group);
        })], every, group);
    }

    static NoiseAxis Axis(double[] x, double every, int group)
    {
        double each = Noise.Around(x, every, .02), center = x.Order().ElementAt(x.Length / 2), root = Math.Sqrt(12), step = double.MaxValue; var codes = x.Distinct().Order().ToArray(); for (int i = 1; i < codes.Length; i++) if (codes[i] - codes[i - 1] > 1e-6) step = Math.Min(step, codes[i] - codes[i - 1]);
        double reach = Math.Max(codes[^1] - center, center - codes[0]); if (!(each > 0)) return new(0, center, reach, 0, 0, 0, 0);
        // as in the resolution test: never finer than the steps, and an average gains at most the root of what it holds
        double real = 2 / Math.Max(step, each * root), calm = group < 2 ? 0 : Noise.Around(Noise.Averages(x, group), every * group, .02) * root, even = calm > 0 && each * root > step ? Math.Clamp(2 / calm, real, real * Math.Sqrt(group)) : real;
        var (tone, share) = Spectrum.Tone(x, every); return new(each, center, reach, real, even, tone, share);
    }
}

/// <summary>Looks for a steady interference in readings taken at a steady pace.</summary>
static class Spectrum
{
    const int Size = 2048; const double Lowest = 40;

    /// <summary>The strongest frequency that stands out of the noise around it, and its share of the noise above 40 Hz (slower, it is the stick that settles); (0, 0) = none worth a word.</summary>
    public static (double Hz, double Share) Tone(double[] x, double every)
    {
        if (x.Length < 4 * Size) return default; var power = new double[Size / 2]; double[] re = new double[Size], im = new double[Size];
        for (int a = 0; a + Size <= x.Length; a += Size / 2)
        {
            double mean = 0; for (int i = 0; i < Size; i++) mean += x[a + i]; mean /= Size; for (int i = 0; i < Size; i++) { re[i] = (x[a + i] - mean) * (.5 - .5 * Math.Cos(2 * Math.PI * i / Size)); im[i] = 0; }
            Transform(re, im); for (int k = 0; k < power.Length; k++) power[k] += re[k] * re[k] + im[k] * im[k];
        }
        double width = 1 / (Size * every), total = 0, best = 0, hz = 0; int low = Math.Max(4, (int)Math.Ceiling(Lowest / width)); for (int k = low; k < power.Length; k++) total += power[k]; if (!(total > 0)) return default;
        for (int k = low; k < power.Length - 3; k++)
        {
            if (power[k] < power[k - 1] || power[k] < power[k + 1]) continue; var around = new List<double>(); for (int d = 8; d <= 40; d++) { if (k - d >= low) around.Add(power[k - d]); if (k + d < power.Length) around.Add(power[k + d]); }
            around.Sort(); double floor = around[around.Count / 2]; if (power[k] < 8 * floor) continue;
            double here = 0, turn = 0; for (int d = -3; d <= 3; d++) { double e = Math.Max(0, power[k + d] - floor); here += e; turn += e * (k + d); } if (here > best) { best = here; hz = turn / here * width; }
        }
        return best / total < .1 ? default : (hz, best / total);
    }

    /// <summary>Fourier transform in place; the length is a power of 2.</summary>
    static void Transform(double[] re, double[] im)
    {
        int n = re.Length; for (int i = 1, j = 0; i < n; i++) { int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); } }
        for (int len = 2; len <= n; len <<= 1) for (int k = 0; k < len / 2; k++)
        {
            double c = Math.Cos(-2 * Math.PI * k / len), s = Math.Sin(-2 * Math.PI * k / len);
            for (int i = k; i < n; i += len) { int j = i + len / 2; double a = re[j] * c - im[j] * s, b = re[j] * s + im[j] * c; (re[j], im[j]) = (re[i] - a, im[i] - b); re[i] += a; im[i] += b; }
        }
    }
}
