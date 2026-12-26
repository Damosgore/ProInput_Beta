namespace ProInput;

public enum HealthLevel { Good, Watch, Problem }
public enum HealthPhase { Idle, Rest, Returns, Range, Sweep, Release, Done }

/// <summary>What the health test measured on one stick, raw values (1 = 100 %).</summary>
/// <param name="Noise">Trembling at rest.</param><param name="Return">The farthest the stick rests from its own centre once let go.</param>
/// <param name="Reach">The shortest of its four ends.</param><param name="Jump">The largest leap during the slow pushes, beyond the usual step.</param>
/// <param name="FirstStep">First value after a rest at exactly zero: a dead zone made by the pad itself.</param><param name="Rebound">The farthest it goes to the other side after a sharp release.</param>
public sealed record StickHealth(double Noise, double Return, double Reach, double Jump, double FirstStep, double Rebound)
{
    /// <summary>Limits chosen by ProInput (there is no standard): below the first = good, below the second = to watch.</summary>
    public static readonly IReadOnlyList<(string Id, Func<StickHealth, double> Value, double Good, double Watch)> Measures =
    [
        ("noise", h => h.Noise, .005, .015), ("return", h => h.Return, .04, .08), ("reach", h => 1 - h.Reach, .03, .1),
        ("jump", h => h.Jump, .02, .05), ("firststep", h => h.FirstStep, .02, 1), ("rebound", h => h.Rebound, .06, .15),
    ];
    public static HealthLevel Level(double v, double good, double watch) => v <= good + 1e-9 ? HealthLevel.Good : v <= watch + 1e-9 ? HealthLevel.Watch : HealthLevel.Problem;
    public HealthLevel LevelOf(string id) { var m = Measures.First(x => x.Id == id); return Level(m.Value(this), m.Good, m.Watch); }
}

public sealed record HealthRecord(DateTime Date, string PadKey, string PadName, StickHealth Left, StickHealth Right);

/// <summary>Past results, by pad, newest first.</summary>
public sealed record HealthHistory
{
    public const int Most = 60;
    public List<HealthRecord> Records { get; init; } = [];
    public HealthHistory Add(HealthRecord r) => this with { Records = [.. Records.Prepend(r).Take(Most)] };
    public IEnumerable<HealthRecord> Of(string padKey) => Records.Where(r => r.PadKey == padKey);

    public static HealthHistory Load(string path)
    {
        try { if (File.Exists(path) && Json.Deserialize<HealthHistory>(File.ReadAllText(path)) is { Records: not null } h) return h with { Records = [.. h.Records.Where(r => r is { Left: not null, Right: not null })] }; }
        catch (Exception e) { Log.Handled("Reading the stick health history", e); }
        return new();
    }
    public string? SaveTo(string path) { try { AtomicFile.WriteAllText(path, Json.Serialize(this)); return null; } catch (Exception e) { return e.Message; } }
}

/// <summary>One stick pushed slowly from its centre to each of its four ends: does the value grow evenly, or by leaps?</summary>
public sealed class SweepCapture
{
    public const int Sides = 4;
    /// <summary>From 15 % to 85 % in less than this is too fast: the leaps would be those of the hand.</summary>
    const double SlowSeconds = .7, From = .15, To = .85, Aside = .4;
    readonly List<(double T, double R, double Dt)> run = []; double lastT; int side = -1; Vec centre; Vec last; bool atRest; double restX, restY; int restN;
    public bool[] Done { get; } = new bool[Sides];
    public bool Complete => Done.All(d => d); public bool TooFast { get; private set; }
    public double Jump { get; private set; } public double FirstStep { get; private set; }

    public void Begin(Vec center, bool steadyRest) { centre = center; Array.Clear(Done); run.Clear(); side = -1; TooFast = false; Jump = FirstStep = 0; atRest = steadyRest; last = center; restX = center.X; restY = center.Y; restN = 0; }

    public void Feed(double t, Vec v)
    {
        double x = v.X - centre.X, y = v.Y - centre.Y, r = Math.Max(Math.Abs(x), Math.Abs(y)), dt = t - lastT; lastT = t;
        // a pad that says exactly the same thing at rest, then leaves it by a leap: it hides the first part of the travel by itself
        if (atRest && v.X == restX && v.Y == restY) restN++;
        else { if (atRest && restN > 5 && last.X == restX && last.Y == restY && r is > 0 and < .3) FirstStep = FirstStep == 0 ? r : Math.Min(FirstStep, r); restN = 0; }
        last = v; if (Complete) return;
        int s = Math.Abs(x) >= Math.Abs(y) ? x >= 0 ? 0 : 2 : y >= 0 ? 1 : 3; double other = Math.Min(Math.Abs(x), Math.Abs(y));
        if (r < From * .8 || other > Aside) { side = -1; run.Clear(); return; }
        if (side != s) { side = s; run.Clear(); if (r > From * 1.6) { side = -2; } }      // arrived sideways: the push must start from the centre
        if (side < 0) return;
        if (run.Count > 0 && r < run[^1].R - .06) { run.Clear(); side = -2; return; }      // came back before the end
        if (run.Count == 0 || r > run[^1].R + 1e-6) run.Add((t, r, dt));
        if (r < To || Done[s]) return;
        var part = run.Where(p => p.R >= From).ToList(); run.Clear(); side = -2;
        if (part.Count < 8 || part[^1].T - part[0].T < SlowSeconds) { TooFast = true; return; }
        TooFast = false; Done[s] = true;
        // a leap: much more than the steps around it, between two readings (what the hand does meanwhile, at three times its median speed, is taken off)
        double speed = Median(part.Zip(part.Skip(1), (a, b) => (b.R - a.R) / Math.Max(1e-4, b.T - a.T)));
        for (int i = 1; i < part.Count; i++) { double d = part[i].R - part[i - 1].R, hand = Math.Min(.02, 3 * speed * part[i].Dt); Jump = Math.Max(Jump, d - hand); }
    }
    static double Median(IEnumerable<double> v) { var a = v.Order().ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
}

/// <summary>The stick health test, about two minutes: rest, returns to the centre, turns, slow pushes, sharp releases. Both sticks at each step, one after the other or together.
/// Raw values: no calibration, no setting. Independent of the interface.</summary>
public sealed class HealthSession
{
    public const double RestSeconds = 8; public const int Turns = 2;
    public HealthPhase Phase { get; private set; }
    readonly List<Vec>[] rest = [[], []]; double start; readonly Vec[] centre = new Vec[2]; readonly double[] noise = new double[2];
    public ReturnCapture[] Returns { get; } = [new(), new()]; public SweepCapture[] Sweeps { get; } = [new(), new()]; public SnapCapture[] Releases { get; } = [new(), new()];
    readonly LapCounter[] laps = [new(), new()]; readonly double[][] ends = [new double[4], new double[4]];
    public StickHealth[] Result { get; private set; } = [];
    public bool Moved { get; private set; }
    /// <summary>Outline drawn by the turns so far, for the display: farthest reading in each direction, 0 = not passed.</summary>
    public double[][] Outlines { get; } = [new double[OutlineSize], new double[OutlineSize]]; const int OutlineSize = 72;
    public double TurnsDone(int side) => Math.Min(Turns, laps[side].Turns);

    public void Start(double t) { Phase = HealthPhase.Rest; start = t; foreach (var l in rest) l.Clear(); Result = []; Moved = false; }
    public void Cancel() => Phase = HealthPhase.Idle;

    public double Progress(double t) => Phase switch
    {
        HealthPhase.Rest => Math.Clamp((t - start) / RestSeconds, 0, 1), HealthPhase.Returns => (Returns[0].Count + Returns[1].Count) / 16.0,
        HealthPhase.Range => (TurnsDone(0) + TurnsDone(1)) / (2 * Turns), HealthPhase.Sweep => (Sweeps[0].Done.Count(d => d) + Sweeps[1].Done.Count(d => d)) / 8.0,
        HealthPhase.Release => (Releases[0].Progress + Releases[1].Progress) / 2, HealthPhase.Done => 1, _ => 0,
    };

    public void Feed(double t, Vec l, Vec r)
    {
        switch (Phase)
        {
            case HealthPhase.Rest:
                if (rest[0].Count < 40000) { rest[0].Add(l); rest[1].Add(r); }
                if (t - start < RestSeconds) return;
                for (int i = 0; i < 2; i++)
                {
                    var c = new Vec(Mid(rest[i], v => v.X), Mid(rest[i], v => v.Y)); centre[i] = c; var d = rest[i].Select(v => CenterReturns.Dist(v, c)).Order().ToArray();
                    noise[i] = d[(int)(.99 * (d.Length - 1))]; if (d[^1] > .15) Moved = true;
                }
                if (Moved) { Start(t); Moved = true; return; }      // touched during the rest: from the beginning
                for (int i = 0; i < 2; i++) Returns[i].Start(centre[i], noise[i]);
                Phase = HealthPhase.Returns; break;
            case HealthPhase.Returns:
                Returns[0].Feed(t, l); Returns[1].Feed(t, r); if (!Returns[0].Complete || !Returns[1].Complete) return;
                for (int i = 0; i < 2; i++) { centre[i] = Returns[i].Middle.C; laps[i].Reset(); Array.Clear(ends[i]); Array.Clear(Outlines[i]); }
                Phase = HealthPhase.Range; break;
            case HealthPhase.Range:
                Turn(0, l); Turn(1, r); if (laps[0].Laps < Turns || laps[1].Laps < Turns) return;
                for (int i = 0; i < 2; i++) Sweeps[i].Begin(noise[i] == 0 ? rest[i][0] : centre[i], noise[i] == 0);
                Phase = HealthPhase.Sweep; break;
            case HealthPhase.Sweep:
                Sweeps[0].Feed(t, l); Sweeps[1].Feed(t, r); if (!Sweeps[0].Complete || !Sweeps[1].Complete) return;
                for (int i = 0; i < 2; i++) Releases[i].Begin(centre[i], noise[i]);
                Phase = HealthPhase.Release; break;
            case HealthPhase.Release:
                Releases[0].Feed(t, l); Releases[1].Feed(t, r); if (!Releases[0].Complete || !Releases[1].Complete) return;
                Result = [.. Enumerable.Range(0, 2).Select(i => new StickHealth(R(noise[i]), R(Returns[i].Middle.R), R(ends[i].Min()), R(Sweeps[i].Jump), R(Sweeps[i].FirstStep), R(Releases[i].Peak)))];
                Phase = HealthPhase.Done; break;
        }
    }
    static double R(double v) => Math.Round(v, 4);
    static double Mid(List<Vec> l, Func<Vec, double> f) { var a = l.Select(f).Order().ToArray(); return a[a.Length / 2]; }
    void Turn(int i, Vec v)
    {
        double r = Math.Sqrt(v.X * v.X + v.Y * v.Y), a = Math.Atan2(v.Y, v.X); int k = Math.Clamp((int)((a < 0 ? a + 2 * Math.PI : a) / (2 * Math.PI) * OutlineSize), 0, OutlineSize - 1); Outlines[i][k] = Math.Max(Outlines[i][k], r);
        laps[i].Feed(v.X - centre[i].X, v.Y - centre[i].Y); var e = ends[i]; e[0] = Math.Max(e[0], v.X); e[1] = Math.Max(e[1], v.Y); e[2] = Math.Max(e[2], -v.X); e[3] = Math.Max(e[3], -v.Y);
    }
}
