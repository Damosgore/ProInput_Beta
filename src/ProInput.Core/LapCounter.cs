namespace ProInput;

/// <summary>Counts the full turns of a stick kept against its stop. A turn is 360° of travel in one direction: going back and forth adds nothing, and leaving the edge
/// starts the current turn again unless the stick comes back where it left.</summary>
public sealed class LapCounter
{
    /// <summary>Share of the farthest position met so far from which the stick counts as pushed out (a square outline reads 0.71 on its sides), and its floor.</summary>
    const double Share = .65, Floor = .6;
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
        if (r < Math.Max(Floor, Share * far)) { on = false; return; }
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
    const int Size = 1 << 13;
    readonly (Vec L, Vec R)[] buf = new (Vec, Vec)[Size]; int head, tail; volatile bool on;

    /// <summary>Reader: starts (dropping what is left from before) or stops the recording.</summary>
    public bool On { get => on; set { if (value && !on) Volatile.Write(ref tail, Volatile.Read(ref head)); on = value; } }

    public void Write(Vec l, Vec r)
    {
        if (!on) return;
        int h = head; if (h - Volatile.Read(ref tail) >= Size) return;
        buf[h & (Size - 1)] = (l, r); Volatile.Write(ref head, h + 1);
    }

    public bool TryRead(out Vec l, out Vec r)
    {
        int t = tail; if (t == Volatile.Read(ref head)) { l = r = default; return false; }
        (l, r) = buf[t & (Size - 1)]; Volatile.Write(ref tail, t + 1); return true;
    }
}
