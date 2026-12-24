using System.Diagnostics;
namespace ProInput;

/// <summary>Performance mode of the input loop: how the wait between two reads is spent. Equilibre sleeps as much as it can and always lets other
/// threads run while spinning; Performance spins the last 250 µs; Expert spins longer and never yields (meant for 4000-8000 Hz, ideally with a high loop priority).</summary>
public static class LoopMode
{
    public const int Balanced = 0, Performance = 1, Expert = 2;
    public static int Clamp(int m) => Math.Clamp(m, Balanced, Expert);
    public static double SpinMicros(int mode) => Clamp(mode) switch { Balanced => 120, Performance => 250, _ => 400 };
    /// <summary>Spin window in Stopwatch ticks for a loop period; never longer than the period itself (the loop then simply never sleeps).</summary>
    public static long SpinTicks(int mode, long periodTicks) => Math.Min((long)(SpinMicros(mode) * Stopwatch.Frequency / 1e6), periodTicks);
    /// <summary>Whether the spin loop yields its time slice to other ready threads. Expert never does; Performance only below maximum priority.</summary>
    public static bool Yield(int mode, int priorityLevel) => Clamp(mode) switch { Balanced => true, Performance => priorityLevel > 0, _ => false };
}

/// <summary>Output scheduler for a fixed output rate. Deadlines are absolute (the average rate is exact whatever the loop jitter), and a late loop never
/// triggers a burst of catch-up submissions: when the loop is a whole period or more behind, the schedule restarts from now.</summary>
public struct OutputSchedule
{
    long next; int hz; bool armed;
    /// <summary>True when a state must be submitted now. Call <see cref="Sent"/> after submitting.</summary>
    public bool Due(long now, int outputHz)
    {
        if (outputHz != hz) { hz = outputHz; armed = false; }       // rate changed: restart the schedule
        return !armed || now >= next;
    }

    public void Sent(long now, long frequency)
    {
        long period = Math.Max(1, frequency / Math.Max(1, hz));
        if (!armed || now - next >= period) next = now + period;     // first send, or a whole period late: no catch-up
        else next += period;
        armed = true;
    }

    public void Reset() { armed = false; }
}

/// <summary>Automatic output sends a report when what goes on the wire changes. At a 4000 Hz read rate or more that can be up to 8000 reports a second, and every one
/// of them makes the virtual pad's driver (WUDFHost) work: seen at about two cores on an 8-thread CPU. So automatic output is capped at 2000 reports a second there
/// (a report every 0.5 ms, about 0.2 ms more average latency); a button change is never held back. A fixed output rate is not affected.</summary>
public static class OutputPolicy
{
    public const int AutoCapHz = 2000, AutoCapFromReadHz = 4000;
    /// <summary>The most reports a second automatic output sends at this read rate; 0 = no cap.</summary>
    public static int AutoCap(int readHz) => readHz >= AutoCapFromReadHz ? AutoCapHz : 0;
}

/// <summary>Minimum spacing between two automatic reports. A change held back is not lost: the loop sees it again on its next iteration and sends it as soon as the spacing allows.</summary>
public struct AutoLimiter
{
    long last; bool armed;
    public readonly bool Allows(long now, long minTicks) => minTicks <= 0 || !armed || now - last >= minTicks;
    public void Sent(long now) { last = now; armed = true; }
    public void Reset() => armed = false;
}

/// <summary>What is actually put on the wire for an Xbox 360 pad: 16-bit sticks, 8-bit triggers, the button bits. Two states with the same wire form are the same report.</summary>
public readonly record struct Wire(short Lx, short Ly, short Rx, short Ry, byte Lt, byte Rt, uint Buttons)
{
    static short S(double v) { v = Math.Clamp(v, -1, 1); return (short)Math.Round(v < 0 ? v * 32768.0 : v * 32767.0); }     // same scale as XInput: -32768 … 32767
    static byte T(double v) => (byte)Math.Clamp(Math.Round(Math.Clamp(v, 0, 1) * 255.0), 0, 255);
    public static Wire From(double lx, double ly, double rx, double ry, double lt, double rt, uint buttons) => new(S(lx), S(ly), S(rx), S(ry), T(lt), T(rt), buttons);
}

/// <summary>Reaction to consecutive failed XInput reads: hold the previous state for a very short time, then neutral, then the source is considered lost.</summary>
public enum ReadVerdict { Ok, Hold, Neutral, Lost }

public struct ReadFailureGate
{
    long since;
    /// <summary>Time (ms) before the output is neutralised, and before the source is declared lost.</summary>
    public const double NeutralAfterMs = 50, LostAfterMs = 400;
    public bool Failing => since != 0;
    /// <summary>Only an uninterrupted run of failures counts: any successful read resets it.</summary>
    public ReadVerdict Update(bool readOk, long now, long frequency)
    {
        if (readOk) { since = 0; return ReadVerdict.Ok; }
        if (since == 0) since = now;
        double ms = (now - since) * 1000.0 / frequency;
        return ms >= LostAfterMs ? ReadVerdict.Lost : ms >= NeutralAfterMs ? ReadVerdict.Neutral : ReadVerdict.Hold;
    }
}

/// <summary>Rumble request from the driver callback thread to the input thread: both motors and a generation number are published together,
/// so the input thread never pairs the low motor of one packet with the high motor of the next.</summary>
public sealed class RumbleCell
{
    long packed;
    public void Set(byte lo, byte hi)
    {
        long o, n;
        do { o = Volatile.Read(ref packed); n = (((o >> 16) + 1) << 16) | ((long)hi << 8) | lo; }
        while (Interlocked.CompareExchange(ref packed, n, o) != o);
    }
    public (byte Lo, byte Hi, long Generation) Read() { long v = Volatile.Read(ref packed); return ((byte)(v & 0xFF), (byte)((v >> 8) & 0xFF), v >> 16); }
}

public static class NumberInput
{
    /// <summary>Reads what a user typed in a value box: a number with a decimal comma or point, optionally followed by the unit (%), spaces ignored.
    /// With <paramref name="percent"/> the number is a percentage (typing 5 gives 0.05). Null when it is not a number (or is ambiguous, like "1,234.5").</summary>
    public static double? Parse(string text, bool percent)
    {
        var t = (text ?? "").Trim().TrimEnd('%').Trim().Replace(" ", "").Replace("\u00A0", "");
        if (t.Length == 0) return null;
        if (t.Contains(',') && t.Contains('.')) return null;
        t = t.Replace(',', '.');
        if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) || double.IsNaN(v) || double.IsInfinity(v)) return null;
        return percent ? v / 100.0 : v;
    }
}

/// <summary>The latency test's two pads: the emulated one copies the test pad, so it can only change after it.</summary>
public static class LatencyPairs
{
    /// <summary>The differences "emulated minus test pad" are mostly negative: the two were taken for each other.</summary>
    public static bool Reversed(IReadOnlyCollection<double> added) => added.Count > 0 && added.Count(x => x < 0) * 2 > added.Count;
}

/// <summary>Small pure helpers for the diagnostic report's CPU and power-plan lines.</summary>
public static class CpuReport
{
    /// <summary>Share of one core used: CPU time over a wall-clock window, in percent (100 = one core fully busy).</summary>
    public static double CorePercent(TimeSpan cpu, TimeSpan wall) => wall <= TimeSpan.Zero ? 0 : Math.Max(0, cpu.TotalSeconds / wall.TotalSeconds * 100);

    static readonly (string Guid, string Name)[] Plans =
    [
        ("381b4222-f694-41f0-9685-ff5bb260df2e", "Balanced"),
        ("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", "High performance"),
        ("a1841308-3541-4fab-bc81-f71556f20b4a", "Power saver"),
        ("e9a42b02-d5df-448d-aa00-03f14749eb61", "Ultimate Performance"),
    ];

    /// <summary>Windows' power mode (the slider over the plan), from its GUID.</summary>
    public static string PowerMode(Guid g) => g == Guid.Empty ? "balanced / recommended" : g.ToString() switch
    {
        "ded574b5-45a0-4f42-8737-46345c09c238" => "best performance", "3af9b8d9-7c97-431d-ad78-34a8bfea439f" => "better performance",
        "961cc777-2547-4f9d-8174-7d86181b8a7a" => "best power efficiency", var other => other,
    };

    /// <summary>The line `powercfg /getactivescheme` printed → the plan's GUID with its well-known name when it is one of the four Windows ships
    /// (the printed name is localised and may be garbled by the console code page, so the GUID is what identifies the plan).</summary>
    public static string DescribePlan(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return "unknown";
        var m = System.Text.RegularExpressions.Regex.Match(line, "[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
        if (!m.Success) return line.Trim();
        string g = m.Value.ToLowerInvariant();
        var known = Plans.FirstOrDefault(p => p.Guid == g);
        return known.Name != null ? $"{known.Name} ({g})" : $"custom plan ({g})";
    }
}

/// <summary>One logical processor as the OS reports it.</summary>
public readonly record struct CpuEntry(int Group, int Logical, int Core, int Efficiency);

/// <summary>Chooses the core the input loop should prefer. A performance core (the highest efficiency class: on a hybrid CPU never an efficiency core), not the physical core
/// of logical processor 0 (Windows delivers most device interrupts there by default), and the highest-numbered one left: Windows fills cores from the low end, so it is the
/// one a game is least likely to want. On an SMT CPU it takes the first logical processor of that core, so the sibling can stay idle. Only processor group 0 is considered.</summary>
public static class CorePicker
{
    public static CpuEntry? Choose(IReadOnlyList<CpuEntry> all)
    {
        var g0 = all.Where(e => e.Group == 0).ToList();
        if (g0.Count < 4) return null;                  // with so few logical processors a preference means nothing
        int best = g0.Max(e => e.Efficiency);
        var perf = g0.Where(e => e.Efficiency == best).ToList();
        int core0 = g0.OrderBy(e => e.Logical).First().Core;
        var cores = perf.Select(e => e.Core).Distinct().ToList();
        var usable = cores.Count > 1 ? cores.Where(c => c != core0).ToList() : cores;
        int core = usable.Max();
        return perf.Where(e => e.Core == core).OrderBy(e => e.Logical).First();
    }
}

/// <summary>A value shared by one writer thread and any number of readers without allocation and without locks (a sequence lock). The writer marks the
/// sequence odd while it copies, even when done; a reader copies the value and retries if the sequence moved meanwhile, so it never sees half of a write.
/// Exactly one thread may write.</summary>
public sealed class SeqBox<T> where T : struct
{
    T value; int seq;
    public SeqBox(T initial = default) { value = initial; }
    public void Write(in T v)
    {
        int s = seq;
        Volatile.Write(ref seq, s + 1); Interlocked.MemoryBarrier();
        value = v;
        Interlocked.MemoryBarrier(); Volatile.Write(ref seq, s + 2);
    }
    public T Read()
    {
        var spin = new SpinWait();
        while (true)
        {
            int s1 = Volatile.Read(ref seq);
            if ((s1 & 1) == 0)
            {
                T v = value;
                Interlocked.MemoryBarrier();
                if (Volatile.Read(ref seq) == s1) return v;
            }
            spin.SpinOnce();      // a write is a few dozen nanoseconds; SpinOnce yields if the writer was preempted in the middle
        }
    }
    /// <summary>Number of completed writes (for tests and diagnostics).</summary>
    public int Writes => Volatile.Read(ref seq) / 2;
}
