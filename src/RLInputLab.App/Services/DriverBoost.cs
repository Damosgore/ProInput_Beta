using System.Diagnostics;
namespace RLInputLab;

/// <summary>Optional (off by default). HIDMaestro's UMDF2 driver runs inside a WUDFHost.exe process at normal priority; raising that host's priority class
/// (and turning off EcoQoS) can reduce delivery jitter. Only the process class and the EcoQoS flag are touched, never its threads, and both are put back on
/// <see cref="Restore"/>. A process is identified by its id AND its start time, so a recycled id is never modified or restored by mistake.</summary>
internal static class DriverBoost
{
    static readonly Dictionary<int, (ProcessPriorityClass Class, DateTime Start)> original = [];
    static readonly object gate = new();
    static CancellationTokenSource? retry;

    public static int Apply()
    {
        int n = 0;
        try
        {
            foreach (var p in Process.GetProcessesByName("WUDFHost"))
            {
                try
                {
                    bool ours = p.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.Contains("hidmaestro", StringComparison.OrdinalIgnoreCase));
                    if (!ours) continue;
                    lock (gate) if (!original.ContainsKey(p.Id)) original[p.Id] = (p.PriorityClass, p.StartTime);
                    if (p.PriorityClass != ProcessPriorityClass.AboveNormal && p.PriorityClass != ProcessPriorityClass.High) p.PriorityClass = ProcessPriorityClass.AboveNormal;
                    SystemTuning.DisableThrottling(p.Id);
                    Log.Info($"Driver host {p.Id}: priority class raised");
                    n++;
                }
                catch { /* protected or exited */ }
                finally { p.Dispose(); }
            }
        }
        catch (Exception e) { Log.Warn("Driver boost: " + e.Message); }
        Log.Info($"Driver host boost: {n} process(es)");
        return n;
    }

    /// <summary>Applies the boost, retrying once after a delay: the driver host may not be loaded yet right after the virtual pad is created.
    /// The retry is cancelled by <see cref="Restore"/> (virtual pad stopped), so it can never fire after the session ended.</summary>
    public static void ApplyWithRetry()
    {
        CancelRetry();
        if (Apply() > 0) return;
        var cts = new CancellationTokenSource(); var token = cts.Token;
        retry = cts;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(1500, token); if (!token.IsCancellationRequested) Apply(); }
            catch (OperationCanceledException) { }
        });
    }

    static void CancelRetry() { var c = Interlocked.Exchange(ref retry, null); try { c?.Cancel(); } catch { } }

    public static void Restore()
    {
        CancelRetry();
        KeyValuePair<int, (ProcessPriorityClass Class, DateTime Start)>[] items;
        lock (gate) { items = [.. original]; original.Clear(); }
        foreach (var (pid, saved) in items)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.StartTime != saved.Start) continue;                    // the id now belongs to another process
                p.PriorityClass = saved.Class; SystemTuning.ResetThrottling(pid);
                Log.Info($"Driver host {pid}: priority class and power throttling restored");
            }
            catch { /* the host has exited */ }
        }
    }
}
