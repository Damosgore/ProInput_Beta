using System.Diagnostics;
using System.IO.MemoryMappedFiles;
namespace ProInput;

/// <summary>The "game" of the latency test: a second copy of ProInput that does nothing but read the two pads through XInput and note when each one changes.
/// It has to be another process. The test used to read them from a thread of ProInput itself, right beside the input loop it measured, and the two calls into the same
/// XInput library could wait for each other: that delay does not exist when a game reads the pad.</summary>
internal sealed class LatencyObserver : IDisposable
{
    public const string Arg = "--latency-observer";
    // shared memory, 8-byte slots: the observer writes a stamp, then the state that makes it valid
    const int Ready = 0, Quit = 8, StateA = 16, StampA = 24, StateB = 32, StampB = 40, Size = 64;
    const int PressedFrom = 16000, NeutralUnder = 4000;

    readonly MemoryMappedFile map; readonly MemoryMappedViewAccessor view; readonly Process process;

    public LatencyObserver(int slotA, int slotB)
    {
        string name = "ProInput.Latency." + Guid.NewGuid().ToString("N");
        map = MemoryMappedFile.CreateNew(name, Size); view = map.CreateViewAccessor();
        var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { Arg, name, slotA.ToString(), slotB.ToString(), Environment.ProcessId.ToString() }) psi.ArgumentList.Add(a);
        try { process = Process.Start(psi) ?? throw new InvalidOperationException("the latency observer did not start"); }
        catch { view.Dispose(); map.Dispose(); throw; }
    }

    public bool WaitReady(int ms) { for (var sw = Stopwatch.StartNew(); sw.ElapsedMilliseconds < ms && !process.HasExited; Thread.Sleep(20)) if (Get(view, Ready) == 1) return true; return false; }
    public bool Neutral => Get(view, StateA) == 0 && Get(view, StateB) == 0;
    /// <summary>When each pad was seen pressed (Stopwatch ticks, the same clock in every process); null until both were.</summary>
    public (long A, long B)? Pressed => Get(view, StateA) == 1 && Get(view, StateB) == 1 ? (Get(view, StampA), Get(view, StampB)) : null;

    static long Get(MemoryMappedViewAccessor v, int at) { long x = v.ReadInt64(at); Thread.MemoryBarrier(); return x; }
    static void Set(MemoryMappedViewAccessor v, int at, long x) { Thread.MemoryBarrier(); v.Write(at, x); }

    public void Dispose()
    {
        try { Set(view, Quit, 1); if (!process.WaitForExit(2000)) process.Kill(); } catch (Exception e) { Log.Handled("Latency test: closing its observer", e); }
        process.Dispose(); view.Dispose(); map.Dispose();
    }

    /// <summary>The second process itself. Ends when told to, or when the ProInput that started it is gone.</summary>
    public static void Run(string[] args)
    {
        using var map = MemoryMappedFile.OpenExisting(args[1]); using var v = map.CreateViewAccessor();
        int a = int.Parse(args[2]), b = int.Parse(args[3]); using var parent = Process.GetProcessById(int.Parse(args[4]));
        long sA = -1, sB = -1, check = Stopwatch.GetTimestamp();
        void Look(int slot, ref long state, int stateAt, int stampAt)
        {
            int x = XInputNative.TryGet(slot, out var s) ? s.Pad.LX : 0;
            if (x > PressedFrom) { if (state != 1) { Set(v, stampAt, Stopwatch.GetTimestamp()); Set(v, stateAt, state = 1); } }
            else if (Math.Abs(x) <= NeutralUnder) { if (state != 0) Set(v, stateAt, state = 0); }
        }
        Set(v, StateA, 2); Set(v, StateB, 2);      // not known yet
        while (Get(v, Quit) == 0)
        {
            Look(a, ref sA, StateA, StampA); Look(b, ref sB, StateB, StampB);
            if (sA >= 0 && sB >= 0 && Get(v, Ready) == 0) Set(v, Ready, 1);
            Thread.SpinWait(60);     // do not hammer the drivers harder than the thing being measured
            if (Stopwatch.GetTimestamp() - check > Stopwatch.Frequency) { check = Stopwatch.GetTimestamp(); if (parent.HasExited) return; }
        }
    }
}
