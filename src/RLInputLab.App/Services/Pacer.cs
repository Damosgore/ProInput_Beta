using System.Diagnostics;
using System.Runtime.InteropServices;
namespace RLInputLab;

/// <summary>Paces a loop at a given period without keeping a core at 100 %: sleeps on a high-resolution waitable timer until shortly before the deadline,
/// then spins for the last stretch (the timer can overshoot by a few hundred µs). Falls back to Sleep(1) + spin where high-resolution timers are missing.</summary>
internal sealed class Pacer : IDisposable
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWaitableTimerExW(IntPtr attrs, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetWaitableTimer(IntPtr h, ref long due, int period, IntPtr cb, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    const uint HighResolution = 0x2, TimerAllAccess = 0x1F0003;
    /// <summary>Final stretch that is spun instead of slept (timer wake-up jitter). Set by the loop from the performance mode and the period.</summary>
    public long SpinTicks = Stopwatch.Frequency / 4000;          // 250 µs
    readonly IntPtr timer;
    int timerFaults; bool timerDisabled;
    public bool HighRes => timer != IntPtr.Zero && !timerDisabled;
    /// <summary>The timer failed three times in a row and the pacer fell back to Sleep(1) + spin.</summary>
    public bool TimerDisabled => timerDisabled;
    /// <summary>While spinning, let any other ready thread of this core run (used when the loop does not run at maximum priority).</summary>
    public volatile bool Yielding;

    public Pacer() { try { timer = CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, TimerAllAccess); } catch { timer = IntPtr.Zero; } }

    /// <summary>Waits until <paramref name="target"/> (Stopwatch ticks).</summary>
    public void WaitUntil(long target)
    {
        long remain = target - Stopwatch.GetTimestamp();
        if (remain > SpinTicks + Stopwatch.Frequency / 20000)         // only sleep when there is more than ~50 µs to gain
        {
            long sleepTicks = remain - SpinTicks;
            if (timer != IntPtr.Zero && !timerDisabled)
            {
                long due = -(sleepTicks * 10_000_000L / Stopwatch.Frequency);      // relative, 100 ns units
                if (due < 0)
                {
                    bool ok = SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false) && WaitForSingleObject(timer, 100) == 0;
                    if (ok) timerFaults = 0;
                    else if (++timerFaults >= 3) { timerDisabled = true; Log.Warn("High-resolution timer failed 3 times in a row: falling back to Sleep(1) + spin"); }
                }
            }
            else if (sleepTicks > Stopwatch.Frequency / 500) Thread.Sleep(1);
        }
        while (Stopwatch.GetTimestamp() < target) { if (Yielding) Thread.Yield(); else Thread.SpinWait(4); }
    }

    public void Dispose() { if (timer != IntPtr.Zero) CloseHandle(timer); }
}
