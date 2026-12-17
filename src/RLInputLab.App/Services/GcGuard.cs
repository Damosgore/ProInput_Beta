using System.Runtime;
namespace RLInputLab;

/// <summary>While the virtual pad is active: ask the runtime for "sustained low latency" (background gen-2 collections only). The input loop allocates
/// nothing, so what remains are the UI's small allocations. No collection is forced at activation (a blocking, compacting gen-2 costs tens of ms and
/// buys nothing measurable); the pauses that happen while the pad is active are measured instead and appear in the diagnostic report.
/// (A NoGC region was tried and removed: re-arming it forces a full blocking GC.)</summary>
internal static class GcGuard
{
    static TimeSpan pauseAtEnter; static int gen0, gen1, gen2; static bool entered;

    public static void Enter()
    {
        try
        {
            pauseAtEnter = GC.GetTotalPauseDuration(); gen0 = GC.CollectionCount(0); gen1 = GC.CollectionCount(1); gen2 = GC.CollectionCount(2); entered = true;
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        }
        catch (Exception e) { Log.Warn("GC latency mode: " + e.Message); }
    }

    public static void Exit() { try { GCSettings.LatencyMode = GCLatencyMode.Interactive; } catch (Exception e) { Log.Handled("Restoring the GC mode", e); } }

    /// <summary>Collections and total pause time since the virtual pad became active (zeros when it never was).</summary>
    public static (int Gen0, int Gen1, int Gen2, double PauseMs) SinceEnter() =>
        entered ? (GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2, (GC.GetTotalPauseDuration() - pauseAtEnter).TotalMilliseconds) : (0, 0, 0, 0);
}
