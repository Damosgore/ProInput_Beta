namespace ProInput;

/// <summary>One result of the resolution test, kept to be compared with the next ones. Positions are from edge to edge.</summary>
/// <param name="Pad">Key of the pad and the name given to it: many pads say they are the same "XInput Controller".</param><param name="Way">0 = right, 1 = up, 2 = left, 3 = down.</param>
/// <param name="Even">Positions told apart in the same time for every pad, see <see cref="LinearResult.Even"/>.</param><param name="Sure">Under <paramref name="Real"/> when the pad is frozen at rest, see <see cref="LinearResult.Sure"/>.</param>
public sealed record TestRun(string Pad, int Stick, int Way, DateTime When, double Linearity, double Real, double Even, double AsLine, double Sure = 0, int Method = 0)
{
    /// <summary>The way the resolution is measured now: a result of an earlier way is not mixed with the new ones.</summary>
    public const int Now = 2;
}

/// <summary>The middle of several results, and how far they go: the noise of some sticks doubles from one minute to the next, so that one test alone says little.</summary>
public readonly record struct Middle(double Value, double Min, double Max)
{
    public static Middle Of(IEnumerable<double> all) { var a = all.Order().ToArray(); int n = a.Length; return n == 0 ? default : new(n % 2 == 1 ? a[n / 2] : (a[n / 2 - 1] + a[n / 2]) / 2, a[0], a[^1]); }
}

/// <summary>Names given to the pads and their latest resolution tests.</summary>
public sealed record TestBook
{
    public const int Keep = 10;
    public Dictionary<string, string> Names { get; init; } = [];
    public List<TestRun> Runs { get; init; } = [];

    public static string PadOf(string key, string name) => key + "|" + name.Trim().ToUpperInvariant();
    /// <summary>The latest results of the same stick pushed the same way, oldest first.</summary>
    public TestRun[] Of(string pad, int stick, int way) => [.. Runs.Where(r => r.Method == TestRun.Now && r.Pad == pad && r.Stick == stick && r.Way == way)];
    public void Add(TestRun run) { Runs.RemoveAll(r => r.Method != TestRun.Now); Runs.Add(run); var same = Of(run.Pad, run.Stick, run.Way); foreach (var old in same.Take(same.Length - Keep)) Runs.Remove(old); }
}
