using System.Diagnostics;
namespace ProInput;

/// <summary>Every stick position the input thread reads, with its time, for a measurement run by the interface (calibration, health test, rebound). One measurement at a time: starting one ends the
/// other. Used from the interface thread only.</summary>
internal sealed class StickFeed(Bridge bridge)
{
    Action? stop; Vec l, r;
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>Nobody is measuring: a view that only shows what the stick does may take it.</summary>
    public bool Idle => stop == null;
    /// <summary>Positions the interface was too late to take, since the start of the program.</summary>
    public int Lost => bridge.Tap.Lost;

    /// <param name="stopped">Called when another measurement takes over.</param><param name="hz">Reads a second wanted meanwhile (0 = as usual).</param>
    public void Begin(Action stopped, int hz = 0)
    {
        if (stop == stopped) return;
        var other = stop; stop = null; other?.Invoke(); stop = stopped;
        var s = bridge.Snapshot; l = s.Raw.L; r = s.Raw.R; bridge.Tap.On = false; bridge.Tap.On = true; if (hz > 0) bridge.BeginReadOverride(hz, 900);
    }
    public void End(Action stopped) { if (stop != stopped) return; stop = null; bridge.Tap.On = false; bridge.EndReadOverride(); }

    /// <summary>Everything read since the last call, then the position the stick is still in: a pad that says nothing new is a stick that does not move.</summary>
    public void Drain(Action<double, Vec, Vec> to)
    {
        double last = 0; while (bridge.Tap.TryRead(out var tl, out var tr, out long t)) { (l, r) = (tl, tr); to(last = t / (double)Stopwatch.Frequency, l, r); }
        double now = Now; if (now > last) to(now, l, r);
    }
}
