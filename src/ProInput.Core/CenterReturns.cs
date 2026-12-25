namespace ProInput;

/// <summary>Where a stick comes to rest when it is let go from each side. Springs and friction never bring it back to exactly the same point: it stops a little short,
/// on the side it comes from. One rest position is therefore only one point of a small cloud, and not its middle.</summary>
/// <param name="Points">Rest positions, raw coordinates.</param>
/// <param name="Center">Average of the eight directions: the output is moved so that the stick rests on zero on average, whatever the dead zone (even none).</param>
/// <param name="Radius">The farthest the stick rests from that centre.</param>
/// <param name="Noise">99th percentile of the movement around each rest position.</param>
/// <param name="Reach">Where the stick stopped at the end of each push (raw), one per direction, null when it was not seen: how far an ordinary push goes.</param>
/// <param name="EdgeNoise">The pad's own trembling while the stick was held against its stop (from one reading to the next, so the hand hardly counts).</param>
public sealed record CenterReturns(Vec[] Points, Vec Center, double Radius, double Noise, Vec?[]? Reach = null, double EdgeNoise = 0)
{
    /// <summary>Beyond this the stick does not really come back: worn, blocked, or a finger was left on it.</summary>
    public bool Plausible => Radius <= .15 && Math.Abs(Center.X) <= .5 && Math.Abs(Center.Y) <= .5;

    /// <summary>Smallest dead zone that hides every rest position, with a little room, in steps of 0.5 %. 0 when the pad itself reports a steady centre.</summary>
    public double RecommendedDead => Radius + Noise < .002 ? 0 : Math.Min(.3, Math.Ceiling((Radius * 1.1 + Noise + .003) * 200 - 1e-9) / 200);

    /// <summary>Middle of the cloud: each direction counts once, however many times it was done, and the farthest point from it.</summary>
    public static (Vec C, double R) Middle(IEnumerable<IReadOnlyList<Vec>> byDirection)
    {
        var dirs = byDirection.Where(l => l.Count > 0).ToList(); if (dirs.Count == 0) return (default, 0);
        var c = new Vec(dirs.Average(l => l.Average(v => v.X)), dirs.Average(l => l.Average(v => v.Y)));
        return (c, dirs.Max(l => l.Max(v => Dist(c, v))));
    }

    public static double Dist(Vec a, Vec b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>One direction of the exercise: still to do, the edge was touched and the stick is on its way back, done.</summary>
public enum PushMark { Todo, Touched, Done }

/// <summary>Collects those rest positions for one stick: push it out in a direction, let it come back, let go; eight directions, in any order.
/// Independent of the interface and of the sampling rate.</summary>
public sealed class ReturnCapture
{
    public const int Directions = 8;
    /// <summary>The stick must have gone this far for a release to count, and be this close to the centre to be at rest.</summary>
    const double Out = .6, Near = .25;
    const double SettleSeconds = .4;

    readonly List<Vec>[] landed = [.. Enumerable.Range(0, Directions).Select(_ => new List<Vec>())];
    readonly bool[] askedAgain = new bool[Directions];
    readonly List<(double T, Vec V)> window = []; readonly List<double> moves = [];
    Vec rough; double still; bool pushed, waiting; Vec from;
    // the push under way: the last moments beyond Out, the farthest reading, and where the stick stopped (it was far and did not get any farther)
    const double StopSeconds = .05, StopSpread = .008;
    readonly List<(double T, Vec V, double R)> edge = []; readonly List<double> edgeMoves = []; Vec farthest, stop; double farR, stopR;
    readonly Vec?[] reach = new Vec?[Directions];

    /// <summary>Directions already done (0 = right, then counter-clockwise by 45°).</summary>
    public bool[] Done { get; } = new bool[Directions];
    public int Count => Done.Count(d => d);
    public bool Complete => Count == Directions;
    /// <summary>Each direction for the display.</summary>
    public PushMark[] Marks
    {
        get
        {
            var m = new PushMark[Directions]; for (int i = 0; i < Directions; i++) m[i] = Done[i] ? PushMark.Done : PushMark.Todo;
            if (pushed && stopR > 0) m[DirectionOf(stop)] = PushMark.Touched;
            return m;
        }
    }
    int DirectionOf(Vec v) => ((int)Math.Round(Math.Atan2(v.Y - rough.Y, v.X - rough.X) / (Math.PI / 4)) + Directions) % Directions;
    public Vec[] Points => [.. landed.SelectMany(l => l)];
    public (Vec C, double R) Middle => CenterReturns.Middle(landed);

    /// <summary><paramref name="center"/> and <paramref name="noise"/>: rough values from the short rest at the start.</summary>
    public void Start(Vec center, double noise)
    {
        foreach (var l in landed) l.Clear();
        Array.Clear(askedAgain); Array.Clear(Done); window.Clear(); moves.Clear(); pushed = waiting = false; edge.Clear(); edgeMoves.Clear(); farR = stopR = 0; Array.Clear(reach);
        rough = center; still = Math.Clamp(noise * 3, .012, .05);
    }

    public void Feed(double now, Vec v)
    {
        if (Complete) return;
        double r = CenterReturns.Dist(v, rough);
        if (r >= Out) { if (!pushed) { farR = stopR = 0; } pushed = true; waiting = false; window.Clear(); Push(now, v, r); } else edge.Clear();
        if (pushed && r >= Out * .8) from = v;                       // the last position on the way out of the edge: the direction the stick comes back from
        if (!pushed) return;
        if (r > Near) { waiting = false; window.Clear(); return; }
        if (!waiting) { waiting = true; window.Clear(); }
        window.Add((now, v));
        // the last 0.4 s only; at rest once nothing moved in it
        while (window.Count > 2 && now - window[1].T >= SettleSeconds) window.RemoveAt(0);
        if (window.Count < 5 || now - window[0].T < SettleSeconds) return;
        if (window.Max(s => s.V.X) - window.Min(s => s.V.X) > still || window.Max(s => s.V.Y) - window.Min(s => s.V.Y) > still) return;
        var end = window.Skip(window.Count / 2).ToList();             // the first half may still hold the end of the movement
        var rest = new Vec(end.Average(s => s.V.X), end.Average(s => s.V.Y));
        moves.AddRange(end.Select(s => CenterReturns.Dist(s.V, rest)));
        pushed = waiting = false; window.Clear();
        int d = DirectionOf(from);
        if (stopR > 0 && DirectionOf(stop) == d) reach[d] = stop; else if (farR > 0 && DirectionOf(farthest) == d) reach[d] = farthest;      // a flick touches the stop for a few readings only
        farR = stopR = 0; Land(d, rest);
    }

    /// <summary>Out there: the stop is where the stick stays for a moment without going any farther. The farthest such moment of the push is kept.</summary>
    void Push(double now, Vec v, double r)
    {
        if (r > farR) { farR = r; farthest = v; }
        edge.Add((now, v, r)); while (edge.Count > 2 && now - edge[1].T >= StopSeconds) edge.RemoveAt(0);
        if (edge.Count >= 3) { var (a, b, c) = (edge[^3].V, edge[^2].V, edge[^1].V); if (edgeMoves.Count < 20000) edgeMoves.Add(CenterReturns.Dist(b, new((a.X + c.X) / 2, (a.Y + c.Y) / 2))); }
        if (now - edge[0].T < StopSeconds * .98 || edge.Max(e => e.R) - edge.Min(e => e.R) > StopSpread || r < farR - StopSpread) return;
        var mid = edge.OrderBy(e => e.R).ElementAt(edge.Count / 2); if (mid.R > stopR) { stopR = mid.R; stop = mid.V; }
    }

    void Land(int dir, Vec rest)
    {
        if (landed[dir].Count < 3) landed[dir].Add(rest);
        Done[dir] = true;
        if (Complete) Check();
    }

    /// <summary>A rest position far from all the others is more likely a finger left on the stick than the stick itself: that direction is asked again,
    /// once. What it gives the second time is kept, whatever it is.</summary>
    void Check()
    {
        for (int d = 0; d < Directions; d++)
        {
            if (askedAgain[d]) continue;
            var c = CenterReturns.Middle(landed.Where((_, i) => i != d)); var last = landed[d][^1];
            if (CenterReturns.Dist(last, c.C) <= Math.Max(.03, c.R * 2.5)) continue;
            askedAgain[d] = true; landed[d].Clear(); Done[d] = false;
        }
    }

    public CenterReturns? Result()
    {
        if (!Complete) return null;
        var pts = Points; var (c, r) = Middle; var m = moves.Order().ToArray();
        // a reading compared with the middle of its two neighbours: 1.22 times the noise of one reading when they are independent
        var e = edgeMoves.Order().ToArray();
        return new(pts, c, r, m.Length == 0 ? 0 : m[(int)(.99 * (m.Length - 1))], [.. reach], e.Length < 20 ? 0 : e[(int)(.95 * (e.Length - 1))] / 1.22);
    }
}
