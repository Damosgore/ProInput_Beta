namespace ProInput;

/// <summary>The time between two different positions read from the pad while its sticks are kept moving: how often it really says something new.</summary>
public sealed class PollingCapture
{
    /// <summary>Longer than this, the hand paused: not a gap of the pad.</summary>
    public const double Pause = .05;
    readonly List<double> gaps = []; double last = double.NaN; Vec l, r;
    public int Count => gaps.Count;
    /// <summary>The latest intervals, in ms, for the live graph.</summary>
    public IReadOnlyList<double> Gaps => gaps;

    public void Reset() { gaps.Clear(); last = double.NaN; }

    public void Feed(double t, Vec left, Vec right)
    {
        if (left == l && right == r) return;
        if (double.IsFinite(last) && t > last && t - last <= Pause) gaps.Add((t - last) * 1000);
        (l, r, last) = (left, right, t);
    }
    public PollingResult? Result() => gaps.Count < 200 ? null : PollingResult.From(gaps);
}

/// <summary>Intervals in ms. <paramref name="Steady"/>: share of the intervals within a quarter of the median. <paramref name="Doubled"/>: share longer than one and a half
/// time the median, that is a report lost or one that said nothing new, which cannot be told apart.</summary>
public sealed record PollingResult(int Count, double Median, double Mean, double Min, double Max, double P99, double Deviation, double Steady, double Doubled, double[] Gaps)
{
    public double MedianHz => 1000 / Median;
    public double MeanHz => 1000 / Mean;

    public static PollingResult From(IReadOnlyList<double> ms)
    {
        var s = ms.Order().ToArray(); int n = s.Length; double med = n % 2 == 1 ? s[n / 2] : (s[n / 2 - 1] + s[n / 2]) / 2, mean = s.Average();
        return new(n, med, mean, s[0], s[^1], s[(int)(.99 * (n - 1))], Math.Sqrt(s.Sum(v => (v - mean) * (v - mean)) / n),
            s.Count(v => Math.Abs(v - med) <= med * .25) / (double)n, s.Count(v => v > med * 1.5) / (double)n, [.. ms]);
    }

    /// <summary>How many intervals fall in each of <paramref name="bins"/> slices from 0 to <paramref name="top"/> ms; the last one also holds what is beyond.</summary>
    public int[] Histogram(int bins, double top) { var h = new int[bins]; foreach (var g in Gaps) h[Math.Clamp((int)(g / top * bins), 0, bins - 1)]++; return h; }
}

public enum CirclePhase { Idle, Rest, Turns, Done }

/// <summary>One stick turned three times against an O-ring, or against its own edge. For each direction of each turn, the farthest reading is kept; the outline is the median of the turns.</summary>
/// <param name="ring">With an O-ring: the outline is looked at from the rest position. Without: from 0, the farthest reading of all the turns, as the circularity websites do.</param>
public sealed class CircleCapture(bool ring)
{
    public const int Directions = 120, Turns = 3; const double RestSeconds = .6, Still = .03, Near = .25;
    readonly List<double>[] passes = [.. Enumerable.Range(0, Directions).Select(_ => new List<double>())];
    readonly bool[] armed = new bool[Directions]; readonly LapCounter laps = new(.12); readonly List<(double T, Vec V)> rest = []; double peak;

    public bool Ring => ring;
    public CirclePhase Phase { get; private set; }
    public Vec Center { get; private set; }
    /// <summary>Farthest reading in each direction so far, from <see cref="Center"/> (0 = not passed).</summary>
    public double[] Live { get; } = new double[Directions];
    public double TurnsDone => Math.Min(Turns, laps.Turns);

    public void Start() { foreach (var p in passes) p.Clear(); Array.Fill(armed, true); Array.Clear(Live); rest.Clear(); laps.Reset(); peak = 0; Center = default; Phase = ring ? CirclePhase.Rest : CirclePhase.Turns; }
    public void Stop() => Phase = CirclePhase.Idle;

    /// <summary>True when this position completes the measurement.</summary>
    public bool Feed(double t, Vec v)
    {
        if (Phase == CirclePhase.Rest) { FeedRest(t, v); return false; }
        if (Phase != CirclePhase.Turns) return false;
        double x = v.X - Center.X, y = v.Y - Center.Y, r = Math.Sqrt(x * x + y * y); if (!double.IsFinite(r)) return false;
        if (r > peak)
        {   // what was read on the way out is not the outline
            peak = r; for (int i = 0; i < Directions; i++) if (passes[i].RemoveAll(p => p < peak * .65) > 0) { armed[i] = true; Live[i] = passes[i].Count == 0 ? 0 : passes[i].Max(); }
        }
        laps.Feed(x, y); if (r < .12 || r < peak * .65) return false;
        double a = Math.Atan2(y, x); if (a < 0) a += 2 * Math.PI; int s = Math.Min(Directions - 1, (int)(a / (2 * Math.PI) * Directions)); var list = passes[s];
        if (armed[s]) { list.Add(r); armed[s] = false; } else if (list.Count > 0 && r > list[^1]) list[^1] = r;
        armed[(s + Directions / 2) % Directions] = true; for (int d = 1; d <= Directions / 6; d++) armed[(s + Directions / 2 + d) % Directions] = armed[(s + Directions / 2 - d) % Directions] = true;
        Live[s] = Math.Max(Live[s], r);
        if (laps.Laps < Turns || passes.Count(p => p.Count == 0) > Directions / 10) return false;
        Phase = CirclePhase.Done; return true;
    }

    void FeedRest(double t, Vec v)
    {
        if (rest.Count > 0 && Dist(rest[^1].V, v) > Still) rest.Clear();
        rest.Add((t, v)); if (Math.Sqrt(v.X * v.X + v.Y * v.Y) > Near || t - rest[0].T < RestSeconds) return;
        var half = rest.Where(p => p.T >= t - RestSeconds).ToList();
        if (half.Max(p => Dist(p.V, v)) > Still) { rest.Clear(); return; }
        Center = new(Mid(half.Select(p => p.V.X)), Mid(half.Select(p => p.V.Y))); Phase = CirclePhase.Turns;
    }
    static double Dist(Vec a, Vec b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    static double Mid(IEnumerable<double> v) { var a = v.Order().ToArray(); int n = a.Length; return n == 0 ? 0 : n % 2 == 1 ? a[n / 2] : (a[n / 2 - 1] + a[n / 2]) / 2; }

    /// <summary>The outline as positions of the stick; a direction passed between two readings takes the middle of its neighbours.</summary>
    public Vec[] Outline()
    {
        var r = passes.Select(p => p.Count == 0 ? 0 : ring ? Mid(p) : p.Max()).ToArray(); if (r.All(v => v <= 0)) return [];
        var o = new Vec[Directions];
        for (int i = 0; i < Directions; i++)
        {
            double v = r[i];
            if (v <= 0) { int a = 1, b = 1; while (r[(i - a + Directions) % Directions] <= 0) a++; while (r[(i + b) % Directions] <= 0) b++; v = (r[(i - a + Directions) % Directions] * b + r[(i + b) % Directions] * a) / (a + b); }
            double t = CircleResult.Angle(i); o[i] = new(Center.X + v * Math.Cos(t), Center.Y + v * Math.Sin(t));
        }
        return o;
    }
    /// <summary>How much the turns differ from each other, as a share of the outline: under this, a defect is not one.</summary>
    public double Repeat() { var d = passes.Where(p => p.Count > 1).Select(p => p.Max() - p.Min()).ToArray(); return d.Length == 0 || peak <= 0 ? 0 : Mid(d) / peak; }
}

/// <summary>An outline compared with a perfect circle. Radii in the scale of the stick (1 = full tilt), seen from <paramref name="Center"/>, one every 3°; deviations as shares of the circle's radius.</summary>
/// <param name="Perfect">Radius of the perfect circle.</param><param name="Mean">Average distance to the circle.</param><param name="Rms">The same, squared: weighs the big defects more.</param>
/// <param name="Out">Farthest outside the circle, and its direction in degrees (0 = right, 90 = up).</param><param name="In">Farthest inside (positive).</param>
/// <param name="Offset">Distance between the rest position and the middle of the outline.</param>
public sealed record CircleResult(double[] Radii, Vec Center, double Perfect, double Mean, double Rms, double Out, double OutAt, double In, double InAt, double Offset)
{
    public static double Angle(int i) => 2 * Math.PI * (i + .5) / CircleCapture.Directions;

    /// <param name="rest">Where the stick rests.</param><param name="onOutline">Circle around the middle of the outline instead: only the shape is judged, not where the stick rests.</param>
    /// <param name="radius">Radius to compare with; null = the one that leaves as much surface outside as inside.</param>
    public static CircleResult? From(Vec[] outline, Vec rest, bool onOutline = false, double? radius = null)
    {
        const int n = CircleCapture.Directions; if (outline.Length < 12) return null;
        var mid = Middle(outline); var c = onOutline ? mid : rest; var r = Around(outline, c); if (r == null) return null;
        // surface of the outline = half the sum of r²·dθ, surface of the circle = πR²: equal, what is outside weighs exactly what is inside
        double R = radius ?? Math.Sqrt(r.Sum(v => v * v) / n); if (R < .05) return null;
        var d = r.Select(v => v / R - 1).ToArray(); int hi = Array.IndexOf(d, d.Max()), lo = Array.IndexOf(d, d.Min()); double Deg(int i) => (i + .5) * 360 / n;
        return new(r, c, R, d.Average(Math.Abs), Math.Sqrt(d.Average(v => v * v)), Math.Max(0, d[hi]), Deg(hi), Math.Max(0, -d[lo]), Deg(lo), Math.Sqrt((mid.X - rest.X) * (mid.X - rest.X) + (mid.Y - rest.Y) * (mid.Y - rest.Y)) / R);
    }

    /// <summary>Distance to the outline every 3° seen from another point; null when the point is not inside.</summary>
    static double[]? Around(Vec[] p, Vec c)
    {
        const int n = CircleCapture.Directions; var o = new double[n];
        for (int i = 0; i < p.Length; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Length]); double ax = a.X - c.X, ay = a.Y - c.Y, bx = b.X - c.X, by = b.Y - c.Y, from = Math.Atan2(ay, ax), step = Math.IEEERemainder(Math.Atan2(by, bx) - from, 2 * Math.PI);
            double ra = Math.Sqrt(ax * ax + ay * ay), rb = Math.Sqrt(bx * bx + by * by); if (step <= 0) continue;
            double first = (from < 0 ? from + 2 * Math.PI : from) / (2 * Math.PI) * n - .5, last = first + step / (2 * Math.PI) * n;
            for (int k = (int)Math.Ceiling(first - 1e-9); k <= last + 1e-9; k++) o[(k % n + n) % n] = ra + (rb - ra) * Math.Clamp((k - first) / (last - first), 0, 1);
        }
        return o.Any(v => v <= 0) ? null : o;
    }

    /// <summary>Centre of the circle that fits the points best (least squares).</summary>
    static Vec Middle(Vec[] p)
    {
        double mx = p.Average(v => v.X), my = p.Average(v => v.Y), uu = 0, vv = 0, uv = 0, a = 0, b = 0;
        foreach (var q in p) { double u = q.X - mx, v = q.Y - my, z = u * u + v * v; uu += u * u; vv += v * v; uv += u * v; a += u * z / 2; b += v * z / 2; }
        double det = uu * vv - uv * uv; return Math.Abs(det) < 1e-12 ? new(mx, my) : new(mx + (a * vv - b * uv) / det, my + (b * uu - a * uv) / det);
    }
}

/// <summary>One slow pass of the linearity test: positions along the travel (0 to 1, 1 = the end reached), from the centre to the edge, times from 0 in seconds.</summary>
/// <param name="Kept">Readings that go further than all those before, among all the states the pad sent: what Line counts. A slower push or a pad that sends more states gives more of them, as the noise gets more chances.</param>
/// <param name="Slow">Standard deviation of the readings around the movement where it was slowest (a quarter of the push), as a share of the travel; NaN = cannot be told. The hand and an uneven pace of the pad weigh as much
/// as the stick goes fast: what is left there is close to the noise alone, but never under it.</param>
/// <param name="Off">Average and largest distance to the straight line, as shares of the travel.</param><param name="Tremor">Share of the readings that do not go further than those before.</param>
public sealed record LinearPass((double T, double P)[] Points, double Linearity, double Off, double OffMax, double Tremor, int Kept, double Slow)
{
    public double Seconds => Points[^1].T;
    /// <summary>Average step between two kept readings, as a share of the travel from the centre to the end.</summary>
    public double LineStep => (Points[^1].P - Points[0].P) / Math.Max(1, Kept - 1);
}

/// <summary>Why a push does not count: under 2 seconds, over 4, or not from the centre to the edge.</summary>
public enum PushFault { None, Quick, Slow, Short }

/// <summary>A stick pushed slowly from its centre to one end, then let go, by hand or by a machine. The linearity compares the pass with a straight line in time, so it holds the evenness of the hand;
/// the step between two positions and the holes do not depend on it.
/// Method of the pass and of the linearity figure: Stick Analyzer (2025) by John Punch, Gamepadla, https://github.com/cakama3a/StickAnalyzer. This code is ours.</summary>
public sealed class LinearCapture
{
    /// <summary>Below <see cref="From"/>, the step between positions is not judged: many pads hide or round what is next to the centre.</summary>
    public const double From = .05, To = .99; public const int Trips = 3;
    /// <summary>How long a push must last, in seconds, from the rest to the edge; with a little tolerance.</summary>
    public const double Shortest = 2, Longest = 4; const double Slack = .1;
    /// <summary>Under this, the stick is back near its centre and a new push can start: far above where a stick that centres badly rests.</summary>
    public const double Back = .25;
    /// <summary>How long the stick should stay let go before a push, in seconds: its noise is measured there, without the hand. Under <see cref="Brief"/>, nothing is said.</summary>
    public const double Rest = 2; const double Brief = .25;
    const double Least = 1e-4, Full = .6, Leaves = .004, Hand = .015;      // a thumb laid on the stick moves it a little: still the rest
    const int Kept = 200000;
    readonly List<(double T, double P)> run = []; readonly List<(double T, double P)[]> pushes = []; readonly HashSet<double> seen = []; readonly List<double> pace = []; readonly List<(double T, double P)[]> rests = []; readonly List<(double P, double By)> hops = []; double best, top, floor, before, lastP, lastOther; (double T, double P)[] atRest = []; bool ready; int axis, shown; double sign = 1; (double T, double P) still, mark;

    public bool Running { get; private set; }
    /// <summary>Why the last push does not count.</summary>
    public PushFault Refused { get; private set; }
    /// <summary>How long that push lasted, in seconds.</summary>
    public double Lasted { get; private set; }
    /// <summary>Time since the push under way began, stopped once the edge is reached; 0 at rest. The exact start is only looked for at the end of the push.</summary>
    public double Elapsed => shown >= run.Count || mark.P < .1 ? 0 : mark.T - run[shown].T;
    public int Done => pushes.Count;
    /// <summary>How long the stick has been still near its centre.</summary>
    public double Rested { get; private set; }
    /// <summary>The push under way, for the live graph.</summary>
    public IReadOnlyList<(double T, double P)> Live => run.GetRange(Math.Min(shown, run.Count), Math.Max(0, run.Count - shown));

    /// <param name="direction">0 = right, 1 = up, 2 = left, 3 = down.</param>
    public void Start(int direction) { Clear(); pushes.Clear(); seen.Clear(); pace.Clear(); rests.Clear(); hops.Clear(); before = 0; Rested = 0; best = 0; ready = false; Refused = PushFault.None; axis = direction % 2; sign = direction < 2 ? 1 : -1; still = (0, 9); Running = true; }
    public void Stop() => Running = false;
    void Clear() { run.Clear(); top = 0; mark = default; shown = 0; floor = Back; }

    /// <summary>Only the way out is measured: the push ends as soon as the stick is let go, wherever it comes to rest. True when the last push wanted is done.</summary>
    public bool Feed(double t, Vec v)
    {
        if (!Running) return false;
        double p = sign * (axis == 0 ? v.X : v.Y); if (!double.IsFinite(p)) return false;
        if (p >= 0 && seen.Count < Kept) seen.Add(p); if (p > From && before > 0 && t > before && t - before < .02 && pace.Count < Kept) pace.Add(t - before);
        // from one reading to the next with the other axis unchanged: a whole number of steps
        double other = axis == 0 ? v.Y : v.X; if (p > From && p < To && before > 0 && t - before < .02 && other == lastOther && p != lastP && hops.Count < Kept) hops.Add((p, Math.Abs(p - lastP))); (before, lastP, lastOther) = (t, p, other);
        if (top >= Full && p < top / 2) { Refused = Close(); bool good = Refused == PushFault.None; Clear(); ready = false; if (good && pushes.Count >= Trips) { Running = false; return true; } }
        if (p < Back) ready = true; if (!ready) return false;
        if (run.Count == 0 || run[^1].P != p) run.Add((t, p));
        // for the live graph only: at rest, the push has not started
        Rested = p < Back && Math.Abs(p - still.P) <= .006 ? t - still.T : 0; bool stopped = Rested >= .2; if (stopped) floor = Math.Min(floor, p);
        if (stopped && p <= floor + 2 * Hand) { shown = run.Count - 1; top = 0; mark = default; } else if (p >= Back || Math.Abs(p - still.P) > .006) still = (t, p);
        if (p < Back && run.Count > Kept) { run.RemoveRange(0, Kept / 2); shown = Math.Max(0, shown - Kept / 2); }
        if (p > mark.P + .01) mark = (t, p); top = Math.Max(top, p); return false;
    }

    PushFault Close()
    {
        if (top < best * .95) return PushFault.Short; if (top > best) { best = top; for (int i = pushes.Count - 1; i >= 0; i--) if (pushes[i][^1].P < best * .94) { pushes.RemoveAt(i); rests.RemoveAt(i); } }
        int end = run.FindIndex(q => q.P >= top * To), from = Begin(end);
        if (from < end && run[from + 1].T - run[from].T > .02) from++;      // only changes are kept: the last value at rest is as old as the rest
        Lasted = run[end].T - run[from].T; if (run[from].P > Back) return PushFault.Short; if (Lasted < Shortest - Slack || end - from < 20) return PushFault.Quick; if (Lasted > Longest + Slack) return PushFault.Slow;
        pushes.Add([.. run.Skip(from).Take(end - from + 1)]); rests.Add(atRest); return PushFault.None;
    }

    /// <summary>Where the stick leaves its rest. The rest is the lowest place where it stayed 0.15 s without any movement, and the last time it did; a slow start (over about 2 % a second) or a stop further on, when the stick sticks, is part of the push.</summary>
    int Begin(int end)
    {
        atRest = []; const double Slice = .01; const int Still = 15; var level = new List<double>(); var now = new List<double>(); double hold = run[0].P; int i = 0;      // the middle of the readings of each hundredth of a second
        for (double t = run[0].T + Slice; i <= end; t += Slice)
        {
            now.Clear(); for (; i <= end && run[i].T < t; i++) now.Add(run[i].P); if (now.Count > 0) { hold = run[i - 1].P; now.Sort(); level.Add(now[now.Count / 2]); } else level.Add(hold);
        }
        var stops = new List<(int B, double Level)>();
        for (int b = level.Count - 1; b >= Still; b--)
        {
            if (level[b] >= Back) continue; double lo = double.MaxValue, hi = double.MinValue; for (int k = b - Still; k <= b; k++) { lo = Math.Min(lo, level[k]); hi = Math.Max(hi, level[k]); }
            if (hi - lo <= .003) stops.Add((b, (lo + hi) / 2));
        }
        if (stops.Count > 0)
        {
            double lowest = stops.Min(q => q.Level); var (b, rest) = stops.First(q => q.Level <= lowest + Hand); double since = run[0].T + (b - Still) * Slice, until = run[0].T + b * Slice, noise = 0; for (int k = 0; k < end; k++) if (run[k].T >= since && run[k].T < until) noise = Math.Max(noise, run[k].P - rest);
            // the readings before the push, over the time asked at most: the first one holds from the beginning, the last one until the end
            int first = b - Still; while (first > 0 && (b - first) * Slice < Rest && Math.Abs(level[first - 1] - rest) <= .003) first--; double open = run[0].T + first * Slice; int held = Math.Max(0, run.FindLastIndex(end, q => q.T <= open));
            if (until - open >= Brief) { var part = run.Skip(held).TakeWhile(q => q.T < until).ToList(); part[0] = (Math.Max(open, part[0].T), part[0].P); part.Add((until, part[^1].P)); atRest = [.. part]; }
            return Math.Max(0, run.FindLastIndex(end, q => q.P <= rest + Math.Max(Leaves, noise * 1.2)));
        }
        // no rest at all: pushed again at once, or a pad that shakes a lot
        int last = run.FindLastIndex(end, q => q.P <= From); if (last >= 0) return last; int low = 0; for (int k = 0; k < end; k++) if (run[k].P <= run[low].P) low = k; return low;
    }

    public LinearResult? Result()
    {
        if (pushes.Count == 0) return null; double every = Every(), pace = every > 0 ? every : .001; int group = (int)Math.Round(.001 / pace); if (group < 2) group = 1;
        var quiet = rests.Where(q => q.Length > 1).Select(q => Noise.Held(q, pace)).Select(x => (Noise.Around(x, pace, .02), group < 2 ? double.NaN : Noise.Around(Noise.Averages(x, group), pace * group, .02))).Where(q => double.IsFinite(q.Item1)).ToArray();
        return LinearResult.From([.. pushes.Select(q => { double end = q[^1].P / To; return Pass([.. q.Select(z => (z.T, z.P / end))], every); })], seen, best, every, quiet, group, hops) with { AtZero = quiet.Length > 0 && rests.Where(q => q.Length > 1).All(q => Noise.Held(q, pace) is var x && x.Count(z => Math.Abs(z) < HeldStick.Nothing) >= .9 * x.Length) };
    }

    /// <summary>Time between two readings of the pad: the usual time between two different states of its sticks during the pushes. The longer ones are states that said the same again.</summary>
    double Every() => Noise.Pace(pace);

    /// <param name="every">Time between two readings of the pad, in seconds; 0 = not known.</param>
    public static LinearPass Pass((double T, double P)[] q, double every = 0)
    {
        double t0 = q[0].T, span = q[^1].T - t0, p0 = q[0].P, rise = q[^1].P - p0, sum = 0, max = 0, far = double.MinValue; int back = 0;
        var pts = q.Select(z => (T: z.T - t0, z.P)).ToArray();
        foreach (var (t, p) in pts) { double d = Math.Abs(p - (p0 + rise * t / span)) / rise; sum += d; max = Math.Max(max, d); if (p < far + Least) back++; else far = p; }
        double off = sum / pts.Length;
        return new(pts, Math.Max(0, 100 - 150 * (.4 * off + .6 * max)), off, max, back / (double)pts.Length, pts.Length - back, every > 0 ? Noise.Slowest(Noise.Held(pts, every), every) : double.NaN);
    }
}

/// <summary>How far readings taken at a steady pace are from the movement itself: standard deviation around a parabola fitted to each short stretch.</summary>
static class Noise
{
    const int Fewest = 12;

    /// <summary>What the pad said at each of its readings. Only changes are recorded: a reading that said the same again is put back, otherwise the values that do not move would weigh too little.</summary>
    public static double[] Held((double T, double P)[] q, double every)
    {
        // a little after each reading: its time is never exact
        var o = new double[(int)Math.Min(1e6, (q[^1].T - q[0].T) / every)]; for (int k = 0, i = 0; k < o.Length; k++) { double t = q[0].T + (k + .4) * every; while (i + 1 < q.Length && q[i + 1].T <= t) i++; o[k] = q[i].P; }
        return o;
    }
    public static double[] Averages(double[] x, int group) => [.. Enumerable.Range(0, x.Length / group).Select(i => x.AsSpan(i * group, group).ToArray().Average())];
    /// <summary>Time between two readings of the pad, from the times between two different states: the longer ones are states that said the same again. 0 = too few to tell.</summary>
    public static double Pace(List<double> between)
    {
        if (between.Count < 100) return 0; var s = between.Order().ToArray(); double low = s[s.Length / 5]; return s.Where(x => x >= low * .6 && x <= low * 1.6).Average();
    }

    /// <summary>The usual noise of a stick that is not moved; NaN = too short.</summary>
    public static double Around(double[] x, double every, double seconds) { var w = Windows(x, Math.Max(Fewest, (int)Math.Round(seconds / every)), out int free); return w.Count < 5 ? double.NaN : Middle(w.Select(q => q.Left), free); }

    /// <summary>The noise of a push where it is slowest: a quarter of the stretches (5 ms, 12 readings at least), without those where the stick hardly moved, as a pad can hide small movements.</summary>
    public static double Slowest(double[] x, double every)
    {
        var w = Windows(x, Math.Max(Fewest, (int)Math.Round(.005 / every)), out int free).Where(q => q.Values >= 4).OrderBy(q => q.Speed).ToArray(); return w.Length < 20 ? double.NaN : Middle(w.Take(w.Length / 4).Select(q => q.Left), free);
    }

    // the median of a sum of squares is a little under its average
    static double Middle(IEnumerable<double> left, int free) { var a = left.Order().ToArray(); return Math.Sqrt(a[a.Length / 2] / Math.Pow(1 - 2.0 / (9 * free), 3)); }

    static List<(double Left, double Speed, int Values)> Windows(double[] x, int n, out int free)
    {
        // least squares on 1, k, k² by making the three orthogonal in turn
        var o = new List<(double, double, int)>(); free = n - 3; var bases = new double[3][];
        for (int d = 0; d < 3; d++) { var e = new double[n]; for (int i = 0; i < n; i++) e[i] = Math.Pow(2.0 * i / (n - 1) - 1, d); for (int b = 0; b < d; b++) Take(e, bases[b]); double norm = Math.Sqrt(e.Sum(v => v * v)); for (int i = 0; i < n; i++) e[i] /= norm; bases[d] = e; }
        var y = new double[n]; var seen = new HashSet<double>();
        for (int a = 0; a + n <= x.Length; a += n) { Array.Copy(x, a, y, 0, n); seen.Clear(); foreach (double v in y) seen.Add(v); double speed = 0; for (int d = 0; d < 3; d++) { double k = Take(y, bases[d]); if (d == 1) speed = Math.Abs(k); } o.Add((seen.Count == 1 ? 0 : y.Sum(v => v * v) / free, speed, seen.Count)); }
        return o;
        static double Take(double[] from, double[] unit) { double k = 0; for (int i = 0; i < from.Length; i++) k += from[i] * unit[i]; for (int i = 0; i < from.Length; i++) from[i] -= k * unit[i]; return k; }
    }
}

/// <summary>The distance between the positions a pad sends, found from the way from one reading to the next, which is a whole number of steps. It works when the pad skips most of its positions, and when its steps are not the same everywhere.</summary>
static class Pitch
{
    public const int Zones = 10; const int Enough = 80, Most = 1500;

    /// <summary>The step in each tenth of the travel (0 = not clear); null when too few are clear.</summary>
    public static double[]? Along(IReadOnlyList<(double P, double By)> hops, double end)
    {
        var by = new List<double>[Zones]; for (int z = 0; z < Zones; z++) by[z] = []; foreach (var (p, d) in hops) if (p > 0 && p < end) by[(int)(p / end * Zones)].Add(d);
        var o = by.Select(Of).ToArray(); return o.Count(q => q > 0) < Zones * .6 ? null : o;
    }

    /// <summary>The step of which all these are multiples: some of one step, some of two, some of three, hardly any smaller; 0 = none. Steps that all look alike prove nothing: that is only the speed of the hand.</summary>
    static double Of(List<double> all)
    {
        if (all.Count < Enough) return 0; int skip = Math.Max(1, all.Count / Most); var s = all.Where((_, i) => i % skip == 0).ToArray(); double best = .3, found = 0, any = 0;
        for (double q = 2.2 / 32767; q < .02; q *= 1.01)
        {
            int small = 0, one = 0, two = 0, three = 0, n = 0; double sum = 0; foreach (double d in s) { double k = d / q; if (k > 6.5) continue; n++; if (k < .5) small++; else if (k < 1.5) one++; else if (k < 2.5) two++; else if (k < 3.5) three++; sum += Math.Cos(2 * Math.PI * k); }
            if (n < Enough || small > .03 * n) continue; any = Math.Max(any, sum / n); if (one < .1 * n || two < .05 * n || three < .03 * n || sum / n <= best) continue; best = sum / n; found = q;
        }
        if (found == 0 || any > best + .15) return 0;      // a step that lacks one of the three explains them far better: not clear here
        double up = 0, down = 0; foreach (double d in s) { double k = Math.Round(d / found); if (k is >= 1 and <= 6) { up += d * k; down += k * k; } } return up / down;
    }
}

/// <param name="Shown">The pass that runs between the others (its average position is in the middle): the one drawn and judged. Line shows the same one, as far as its pictures tell.</param>
/// <param name="Real">Positions that can be told apart over the whole axis, from one end to the other, by the noise of the stick let go: neither the hand nor the speed changes it. A pad without noise and with a step s is wrong by
/// s/√12 on average: a noise e is worth a step of e·√12. Two positions that far apart are told from each other 96 times out of 100 with one reading each. Converters are rated with other factors (1 for the effective resolution,
/// 6.6 for the noise-free one). It is never finer than what the pad sends. The middle of the pushes; without any rest, the figure found while moving.</param>
/// <param name="Limited">Too few of the possible positions were read to be sure of the smallest step: there may be more.</param>
/// <param name="AsLine">What the method of Line gives, from the centre to the edge as it shows it: more than <paramref name="Real"/> on a noisy pad.</param>
/// <param name="RealMin">The lowest and the highest <paramref name="Real"/> of the pushes: how far it can be trusted.</param>
/// <param name="Even">The same as <paramref name="Real"/> with the average of the readings of one millisecond: compares a pad of 8000 Hz with one of 1000 Hz. Equal to it when there is nothing to average.</param>
/// <param name="Every">Time between two readings of the pad, in seconds; 0 = not known.</param>
/// <param name="Noise">Standard deviation where the pushes are slowest and <paramref name="Rest"/> before them, in the scale of the stick; NaN = cannot be told, no rest seen.</param>
/// <param name="Moving">Positions told apart where the pushes are slowest: at least that many, as the hand is still in it; NaN = cannot be told.</param><param name="Group">Readings averaged in <paramref name="Even"/>; 1 = nothing to average.</param>
/// <param name="Step">Smallest step between two positions, in the scale of the stick (1 = full tilt); 0 = not enough different positions.</param>
/// <param name="Seen">Share of the possible positions met: under a third, the step may be smaller than found.</param>
/// <param name="Start">First value away from the centre: well above the step, the pad hides the beginning of the travel.</param>
/// <param name="Hole">Largest stretch without any position, in steps, and where on the travel (0 to 1).</param>
/// <param name="Steps">Step met in each twentieth of the travel, compared with <paramref name="Step"/>: all near 1 = the pad has the same fineness everywhere; 0 = too few readings to tell.</param>
public sealed record LinearResult(LinearPass[] Passes, LinearPass Shown, double End, int Positions, double Step, double Seen, double Start, double Hole, double HoleAt, double[] Steps, double Real, bool Limited, double AsLine, double RealMin, double RealMax, double Even, double Every, double Noise, double Rest, double Moving, int Group)
{
    public const int Zones = 20;
    /// <summary>N bits = 2^N positions over the whole axis, from one end to the other.</summary>
    public double Bits => Real <= 0 ? 0 : Math.Log2(Real);
    public double EvenBits => Even <= 0 ? 0 : Math.Log2(Even);
    /// <summary>The pad says nothing at rest, but the movement does not prove that it is as fine as its steps: a very clean stick, or a pad that smooths. The truth is between <see cref="Moving"/> and <see cref="Real"/>.</summary>
    public bool Frozen => Rest * Math.Sqrt(12) < Step / 2 && Moving < .7 * Real;
    /// <summary>At rest the pad sent exactly 0.</summary>
    public bool AtZero { get; init; }
    /// <summary>The noise at rest is hidden by a dead zone inside the pad, most likely.</summary>
    public bool Hidden => AtZero && Rest == 0;
    /// <summary>What is sure: the low end when the pad is <see cref="Frozen"/>.</summary>
    public double Sure => Frozen ? Moving : Real;
    /// <summary>The same with everything the pad sends, noise included.</summary>
    public double PerAxis => Step <= 0 ? 0 : 2 / Step;

    public static LinearResult From(List<LinearPass> passes, IEnumerable<double> values, double end, double every, IReadOnlyList<(double Each, double Calm)> rests, int group = 1, IReadOnlyList<(double P, double By)>? hops = null)
    {
        var mid = passes.OrderBy(Height).ElementAt((passes.Count - 1) / 2);
        var v = values.Order().ToArray(); var used = v.Where(p => p >= LinearCapture.From && p <= end * LinearCapture.To).ToArray(); double step = 0, seen = 0, hole = 0, at = 0, start = 0; var zones = new double[Zones];
        if (used.Length >= 30)
        {
            var gaps = used.Zip(used.Skip(1), (a, b) => b - a).ToArray(); step = Unit(gaps); seen = Math.Min(1, (used.Length - 1) * step / (used[^1] - used[0]));
            for (int i = 0; i < gaps.Length; i++) if (gaps[i] / step > hole) { hole = gaps[i] / step; at = (used[i] + used[i + 1]) / 2 / end; }
            var by = Enumerable.Range(0, Zones).Select(z => gaps.Where((_, k) => (int)Math.Min(Zones - 1, used[k] / end * Zones) == z).ToArray()).ToArray();
            // how often the next position is met too, in an ordinary part of the travel: a slow pad skips many by itself, which says nothing about its steps
            var met = by.Where(g => g.Length > 0).Select(g => Math.Min(.95, g.Length * step / g.Sum())).Order().ToArray(); double usual = met[met.Length / 2];
            double begun = passes.Max(p => p.Points[0].P);      // nearer to the centre, not every push went through
            for (int z = 0; z < Zones; z++)
            {
                var g = by[z]; if (usual < .4 || z < begun * Zones - .1 || -g.Length * Math.Log(1 - usual) < 9) continue;      // too few readings there to tell
                var near = g.Where(x => x <= step * 1.5).ToArray(); zones[z] = near.Length >= .2 * usual * g.Length && near.Length > 0 ? near.Average() / step : Unit(g) / step;
            }
            // the pad's own dead zone: nothing at all between the centre and the first value
            var low = v.Where(p => p < .2).ToArray(); for (int i = 1; i < low.Length; i++) if (low[i] - low[i - 1] > Math.Max(.01, 6 * step) && low[i - 1] < .02) { start = low[i]; break; }
        }
        var pitch = hops == null ? null : Pitch.Along(hops, end); if (pitch != null)
        {
            var clear = pitch.Where(q => q > 0).Order().ToArray(); double usual = clear[clear.Length / 2], was = step; step = Pitch.Zones / pitch.Sum(q => 1 / (q > 0 ? q : usual)); seen = 1; hole *= was / step; for (int z = 0; z < Zones; z++) zones[z] = pitch[z * Pitch.Zones / Zones] / step;
        }
        double Mid(Func<LinearPass, double> f) => passes.Select(f).Order().ElementAt(passes.Count / 2);
        var known = passes.Select(p => p.Slow).Where(double.IsFinite).Order().ToArray(); double slow = known.Length == 0 ? double.NaN : known[known.Length / 2] * end, rest = Half(rests.Select(q => q.Each)), noise = double.IsNaN(rest) ? double.IsNaN(slow) ? 0 : slow : rest, worth = noise * Math.Sqrt(12);
        // the pushes hardly ever met the same positions: those between them are not known either
        bool strangers = passes.Count > 1 && Mid(p => p.Points.Length) < .45 * used.Length, limited = step <= 0 || pitch == null && worth < step && (seen < .33 || strangers); if (limited) Array.Clear(zones);
        // averaging brings nothing when the pad's own step is the limit, and at most the square root of the number of readings when the noise is
        double single = Count(noise), calm = Half(rests.Select(q => q.Calm)) * Math.Sqrt(12), even = group < 2 || worth < step || !(calm > 0) ? single : Math.Clamp(2 / calm, single, single * Math.Sqrt(group)); bool still = !double.IsNaN(rest);
        return new([.. passes], mid, end, used.Length, step, seen, start, hole, at, zones, single, limited, 1 / Math.Max(1e-6, Mid(p => p.LineStep) * end), still ? Count(rests.Max(q => q.Each)) : single, still ? Count(rests.Min(q => q.Each)) : single, even, every, slow, rest, double.IsNaN(slow) ? double.NaN : Count(slow), group);
        static double Half(IEnumerable<double> all) { var a = all.Where(double.IsFinite).Order().ToArray(); return a.Length == 0 ? double.NaN : a[a.Length / 2]; }
        // average position over the time of the push
        static double Height(LinearPass p) { double s = 0; for (int i = 1; i < p.Points.Length; i++) s += (p.Points[i].T - p.Points[i - 1].T) * (p.Points[i].P + p.Points[i - 1].P) / 2; return s / p.Seconds; }
        double Count(double spread) => 2 / Math.Max(1e-6, Math.Max(step, spread * Math.Sqrt(12)));
    }

    /// <summary>The widest part of the travel where the pad sends positions clearly farther apart than elsewhere (from, to: shares of the travel; times: how much farther, at worst); null = none found.
    /// A pad with much noise can hide it: the noise fills the gaps.</summary>
    public (double From, double To, double Times)? Coarse()
    {
        (int A, int B) wide = (0, 0); for (int a = 0; a < Zones; a++) { int b = a; while (b < Zones && Steps[b] > 1.5) b++; if (b - a > wide.B - wide.A) wide = (a, b); }
        return wide.B == wide.A ? null : (wide.A / (double)Zones, wide.B / (double)Zones, Steps[wide.A..wide.B].Max());
    }

    /// <summary>The step: the middle of the smallest gaps, those that are not made of several steps.</summary>
    static double Unit(double[] gaps) { var g = gaps.Order().ToArray(); double low = g[g.Length / 10]; var one = g.Where(x => x >= low * .6 && x <= low * 1.5).ToArray(); return one.Average(); }
}
