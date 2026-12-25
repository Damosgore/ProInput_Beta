using System.Diagnostics;
using System.Text;
using HIDMaestro;
using Microsoft.Win32;
namespace ProInput;

/// <summary>Makes real leftover virtual pads on the test machine, the way a PC switched off too early does, and checks that ProInput removes them, without touching the pads of a program still running.
/// "--ghost-check file" runs it; "--ghost-make profile…" is the program that makes the pads and gets killed. Never in the published program.</summary>
internal static class GhostCheck
{
    public static void Make(string[] profiles)
    {
        var ctx = new HMContext(); ctx.LoadDefaultProfiles(); ctx.InstallDriver();
        foreach (var p in profiles) ctx.CreateController(ctx.GetProfile(p)!).SubmitState(default);
        File.WriteAllText(Ready, "ok"); Thread.Sleep(Timeout.Infinite);
    }
    static string Ready => Path.Combine(Path.GetTempPath(), "proinput-ghosts-ready.txt");

    static Process Start(params string[] profiles)
    {
        File.Delete(Ready); var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--ghost-make", .. profiles]))!;
        for (int i = 0; i < 900 && !File.Exists(Ready); i++) { if (p.HasExited) throw new InvalidOperationException("the pads could not be made, exit code " + p.ExitCode); Thread.Sleep(100); }
        if (!File.Exists(Ready)) { p.Kill(); throw new InvalidOperationException("the pads could not be made in 90 s"); }
        Thread.Sleep(1500); return p;
    }
    static string List() => string.Join(" | ", DevNode.VirtualPads());

    public static void Run(string file)
    {
        var lines = new List<string>(); int problems = 0;
        void Say(string t) => lines.Add(t); void Check(bool ok, string t) { if (!ok) problems++; Say((ok ? "ok      " : "PROBLEM ") + t + ": " + (List() is { Length: > 0 } l ? l : "none")); }
        try
        {
            AppPaths.Root = Path.Combine(Path.GetTempPath(), "proinput-ghosts-" + Environment.ProcessId); AppPaths.EnsureAll(); Log.Init(AppPaths.Logs);
            string ds4 = VirtualPads.DualShock4.ProfileId, xbox = VirtualPads.Xbox360.ProfileId; string[] kinds = [ds4, ds4, VirtualPads.All.First(v => !v.XInput && v.ProfileId != ds4).ProfileId];
            // a Windows Server without the Xbox driver refuses the virtual Xbox pad (problem code 19): what is left of the attempt is then part of the test
            bool xboxWorks = true; try { using var x = Start(xbox); x.Kill(); x.WaitForExit(); } catch (InvalidOperationException e) { xboxWorks = false; Say("NOTE    no virtual Xbox pad on this machine: " + e.Message); }
            Thread.Sleep(3000); Say("        after the Xbox try: " + List()); Bridge.RemoveLeftovers(); if (xboxWorks) kinds = [xbox, xbox, ds4];
            Check(DevNode.VirtualPads().Count == 0, "clean start");
            var other = Start(kinds); Check(DevNode.VirtualPads().Count == 3, "three virtual pads of a running program");
            Bridge.RemoveLeftovers(); Check(DevNode.VirtualPads().Count == 3 && Bridge.OtherOwner != "", $"still there while that program runs ({Bridge.OtherOwner})");
            other.Kill(); other.WaitForExit(); Thread.Sleep(3000); Say("        after the program was killed: " + List());
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\HIDMaestroOwners", false);      // what is lost when the PC restarts
            foreach (var id in DevNode.Present("ROOT").Where(i => i.Contains(@"\HM_"))) using (var r = Process.Start(new ProcessStartInfo("pnputil.exe", ["/restart-device", id]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!) { string o = r.StandardOutput.ReadToEnd(); r.WaitForExit(); Say($"        restart {id}: {r.ExitCode} {o.ReplaceLineEndings(" ").Trim()}"); }
            Thread.Sleep(3000); Say("        after their restart: " + List());
            HMContext.RemoveAllVirtualControllers(HMCleanupScope.Orphaned, preserveInstall: true); int stay = DevNode.VirtualPads().Count; Say($"        left by the driver's own cleanup ({stay}): {List()}");
            if (stay == 0) Say("NOTE    the driver's own cleanup was enough here, the case of the reports is not reproduced");
            var sw = Stopwatch.StartNew(); int left = Bridge.RemoveLeftovers(); Check(left == 0 && DevNode.VirtualPads().Count == 0, $"after ProInput's cleanup, {sw.ElapsedMilliseconds} ms");
            using (var again = Start(kinds[0])) { Check(DevNode.VirtualPads().Count == 1, "a new virtual pad still starts afterwards"); again.Kill(); again.WaitForExit(); }
            Thread.Sleep(3000); Bridge.RemoveLeftovers(); Check(DevNode.VirtualPads().Count == 0, "removed after a crash");
        }
        catch (Exception e) { problems++; Say("PROBLEM stopped: " + e); }
        Log.Flush(); try { foreach (var l in Directory.GetFiles(AppPaths.Logs)) Say(File.ReadAllText(l)); } catch (IOException) { }
        File.WriteAllLines(file, lines, new UTF8Encoding(false)); Environment.Exit(problems);
    }
}
