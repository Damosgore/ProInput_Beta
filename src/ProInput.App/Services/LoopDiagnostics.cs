using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace ProInput;

/// <summary>What the diagnostic report says about the machine around the input loop: how much CPU the loop thread uses (user and kernel), at which priority it runs,
/// the power plan, and which other processes were busiest while it was measured. A one-second sample taken when the report is made.</summary>
internal static class LoopDiagnostics
{
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern int GetThreadPriority(IntPtr h);
    const uint ThreadQueryLimitedInformation = 0x0800;

    /// <summary>Call on the thread to be measured; the id is kept by its owner.</summary>
    public static uint CurrentThreadId() => GetCurrentThreadId();

    static string PriorityName(int p) => p switch
    {
        15 => "time critical (15)", 2 => "highest (2)", 1 => "above normal (1)", 0 => "normal (0)", -1 => "below normal (-1)", -2 => "lowest (-2)", -15 => "idle (-15)",
        0x7FFFFFFF => "unreadable", _ => p.ToString(),
    };

    static bool Times(IntPtr h, out TimeSpan kernel, out TimeSpan user)
    {
        kernel = user = default;
        if (h == IntPtr.Zero || !GetThreadTimes(h, out _, out _, out long k, out long u)) return false;
        kernel = TimeSpan.FromTicks(k); user = TimeSpan.FromTicks(u);       // FILETIME units are 100 ns, like TimeSpan ticks
        return true;
    }

    static Dictionary<int, (string Name, TimeSpan Cpu)> ProcessCpu()
    {
        var d = new Dictionary<int, (string, TimeSpan)>();
        foreach (var p in Process.GetProcesses())
        {
            try { d[p.Id] = (p.ProcessName, p.TotalProcessorTime); } catch { }    // protected processes refuse: left out
            finally { p.Dispose(); }
        }
        return d;
    }

    [StructLayout(LayoutKind.Sequential)] struct PowerStatus { public byte AcLine, BatteryFlag, BatteryPercent, Saver; public uint Life, FullLife; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus s);
    [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid scheme);

    /// <summary>Processor, mains or battery, power plan and Windows' power mode (the choice in Settings > System > Power). Runs powercfg: not for the interface thread.</summary>
    public static string Machine()
    {
        string cpu = "unknown", supply = "unknown", mode = "unknown";
        try { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"); cpu = (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? cpu; } catch (Exception e) { Log.Handled("Reading the processor's name", e); }
        try { if (GetSystemPowerStatus(out var s)) supply = s.AcLine == 1 ? "mains" : s.AcLine == 0 ? $"battery {s.BatteryPercent} %" : supply; } catch (Exception e) { Log.Handled("Reading the power supply", e); }
        try { if (PowerGetEffectiveOverlayScheme(out var g) == 0) mode = CpuReport.PowerMode(g); } catch (Exception e) { Log.Handled("Reading the power mode", e); }
        return $"{cpu}, {Environment.ProcessorCount} logical processors; {supply}; plan {PowerPlan()}; power mode {mode}";
    }

    static string PowerPlan()
    {
        try
        {
            var psi = new ProcessStartInfo("powercfg", "/getactivescheme") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var pr = Process.Start(psi); if (pr == null) return "unknown";
            string line = pr.StandardOutput.ReadToEnd();
            if (!pr.WaitForExit(3000)) { try { pr.Kill(); } catch { } return "unknown (powercfg did not answer)"; }
            return CpuReport.DescribePlan(line);
        }
        catch (Exception e) { return "unknown (" + e.Message + ")"; }
    }

    /// <summary>Samples one second. Never throws: a line that cannot be read says so instead.</summary>
    public static async Task<string> BuildAsync(uint inputThreadId, Snapshot snap, string preferredCore)
    {
        var sb = new StringBuilder();
        try
        {
            string plan = await Task.Run(PowerPlan), machine = await Task.Run(Machine);
            IntPtr h = inputThreadId == 0 ? IntPtr.Zero : OpenThread(ThreadQueryLimitedInformation, false, inputThreadId);
            try
            {
                bool t1ok = Times(h, out var k1, out var u1);
                var before = await Task.Run(ProcessCpu); var self = Process.GetCurrentProcess(); var self1 = self.TotalProcessorTime;
                var clock = Stopwatch.StartNew();
                await Task.Delay(1000);
                bool t2ok = Times(h, out var k2, out var u2);
                var wall = clock.Elapsed; self.Refresh(); var self2 = self.TotalProcessorTime;
                var after = await Task.Run(ProcessCpu);
                int cores = Environment.ProcessorCount;

                sb.AppendLine($"Sample: {wall.TotalSeconds:0.00} s, {cores} logical processors");
                if (t1ok && t2ok)
                {
                    double ku = CpuReport.CorePercent(k2 - k1, wall), us = CpuReport.CorePercent(u2 - u1, wall);
                    sb.AppendLine($"Input loop thread: {ku + us:0.0} % of one core (user {us:0.0} %, kernel {ku:0.0} %)");
                }
                else sb.AppendLine("Input loop thread: not measurable (thread not running or not readable)");
                double proc = CpuReport.CorePercent(self2 - self1, wall);
                sb.AppendLine($"ProInput process: {proc:0.0} % of one core = {proc / cores:0.0} % of the whole CPU");
                string cls; try { cls = self.PriorityClass.ToString(); } catch { cls = "unreadable"; }
                sb.AppendLine($"Process priority class: {cls}; input thread priority: {(h == IntPtr.Zero ? "unreadable" : PriorityName(GetThreadPriority(h)))}");
                sb.AppendLine($"Loop rate (last second): reads {snap.Reads:0} Hz, distinct states {snap.Changes:0} Hz, sent {snap.Submits:0} Hz");
                sb.AppendLine("Power plan: " + plan); sb.AppendLine("Machine: " + machine);
                sb.AppendLine("Preferred core: " + preferredCore);
                var busiest = after.Where(kv => before.ContainsKey(kv.Key))
                    .Select(kv => (kv.Value.Name, Pct: CpuReport.CorePercent(kv.Value.Cpu - before[kv.Key].Cpu, wall)))
                    .Where(x => x.Pct >= 0.5 && x.Name != "Idle").GroupBy(x => x.Name).Select(g => (Name: g.Key, Pct: g.Sum(x => x.Pct)))
                    .OrderByDescending(x => x.Pct).Take(8).ToList();
                sb.AppendLine("Busiest processes during the sample (% of one core): " + (busiest.Count == 0 ? "none above 0.5 %" : string.Join(", ", busiest.Select(x => $"{x.Name} {x.Pct:0}"))));
            }
            finally { if (h != IntPtr.Zero) CloseHandle(h); }
        }
        catch (Exception e) { sb.AppendLine("Loop diagnostics failed: " + e.Message); }
        return sb.ToString().TrimEnd();
    }
}
