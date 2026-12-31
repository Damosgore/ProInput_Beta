namespace ProInput;

/// <summary>Counts the full turns of a stick kept against its stop. A turn is 360° of travel in one direction: going back and forth adds nothing, and leaving the edge
/// starts the current turn again unless the stick comes back where it left.</summary>
/// <param name="floor">Nearer to the centre than this, the stick is not turning along an edge (a ring around the stem stops it earlier than its own stop).</param>
public sealed class LapCounter(double floor = .6)
{
    /// <summary>Share of the farthest position met so far from which the stick counts as pushed out (a square outline reads 0.71 on its sides), which never goes under the floor.</summary>
    const double Share = .65;
    const double Same = Math.PI / 6;

    double partial, last, far; bool on, any;
    public int Laps { get; private set; }
    /// <summary>Turns done, the one under way included (0, 0.5, 1.2…).</summary>
    public double Turns => Laps + Math.Min(.99, Math.Abs(partial) / (2 * Math.PI));

    public void Reset() { partial = last = far = 0; on = any = false; Laps = 0; }

    /// <summary><paramref name="dx"/>, <paramref name="dy"/>: position from the centre of the stick.</summary>
    public void Feed(double dx, double dy)
    {
        double r = Math.Sqrt(dx * dx + dy * dy); if (!double.IsFinite(r)) return;
        far = Math.Max(far, r);
        if (r < Math.Max(floor, Share * far)) { on = false; return; }
        double a = Math.Atan2(dy, dx), d = Math.IEEERemainder(a - last, 2 * Math.PI); last = a;
        if (!any) { any = on = true; return; }
        // after a moment away from the edge, or a jump of more than a third of a turn between two samples, the way travelled is not known
        if (Math.Abs(d) > (on ? 2 * Math.PI / 3 : Same)) { partial = 0; on = true; return; }
        on = true; partial += d;
        if (Math.Abs(partial) >= 2 * Math.PI) { Laps++; partial -= Math.Sign(partial) * 2 * Math.PI; }
    }
}

/// <summary>Every distinct position the input loop reads, handed to the interface, which only looks 10 to 60 times a second: a quick turn of the stick would leave holes.
/// One writer (the input thread, which never waits nor allocates), one reader. Nothing is written while it is off; when the reader is too late the newest are dropped.</summary>
public sealed class StickTap
{
    const int Size = 1 << 15;      // four seconds at 8000 a second: the interface may be late for a moment
    readonly (Vec L, Vec R, long T)[] buf = new (Vec, Vec, long)[Size]; int head, tail, lost; volatile bool on;

    /// <summary>Positions dropped because the reader was too late: a measurement of time cannot use what surrounds them.</summary>
    public int Lost => Volatile.Read(ref lost);

    /// <summary>Reader: starts (dropping what is left from before) or stops the recording.</summary>
    public bool On { get => on; set { if (value && !on) Volatile.Write(ref tail, Volatile.Read(ref head)); on = value; } }

    /// <summary><paramref name="time"/>: when it was read, in Stopwatch ticks.</summary>
    public void Write(Vec l, Vec r, long time = 0)
    {
        if (!on) return;
        int h = head; if (h - Volatile.Read(ref tail) >= Size) { lost++; return; }
        buf[h & (Size - 1)] = (l, r, time); Volatile.Write(ref head, h + 1);
    }

    public bool TryRead(out Vec l, out Vec r) => TryRead(out l, out r, out _);
    public bool TryRead(out Vec l, out Vec r, out long time)
    {
        int t = tail; if (t == Volatile.Read(ref head)) { l = r = default; time = 0; return false; }
        (l, r, time) = buf[t & (Size - 1)]; Volatile.Write(ref tail, t + 1); return true;
    }
}
