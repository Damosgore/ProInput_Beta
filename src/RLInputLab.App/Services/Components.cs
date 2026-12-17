using System.Diagnostics;
using HIDMaestro;
namespace RLInputLab;

internal enum InstallOutcome { Ok, RebootRequired, Failed, NotFound }

/// <summary>Detects and installs the external components. Installers ship in the "redist" folder next to the program.</summary>
internal static class Components
{
    public static string RedistDir => Path.Combine(AppContext.BaseDirectory, "redist");

    public static string? FindHidHideInstaller()
    {
        try { return Directory.Exists(RedistDir) ? Directory.EnumerateFiles(RedistDir, "HidHide_*_x64.exe").OrderDescending().FirstOrDefault() : null; } catch { return null; }
    }

    public static async Task<InstallOutcome> InstallHidHideAsync()
    {
        var exe = FindHidHideInstaller();
        if (exe == null) return InstallOutcome.NotFound;
        try
        {
            // Switches declared by the publisher in the winget manifest: /exenoui /qn /norestart
            var (code, o, e) = await Admin.RunAsync(exe, "/exenoui /qn /norestart", 300000);
            Log.Info($"HidHide installer exit {code} {o.Trim()} {e.Trim()}");
            return code switch { 0 => InstallOutcome.Ok, 3010 or 1641 => InstallOutcome.RebootRequired, _ => InstallOutcome.Failed };
        }
        catch (Exception ex) { Log.Error("HidHide install failed", ex); return InstallOutcome.Failed; }
    }

    public static string? FindHidMaestroUninstaller()
    {
        var p = Path.Combine(RedistDir, "HIDMaestroUninstall.exe");
        return File.Exists(p) ? p : null;
    }

    /// <summary>Opens the official HIDMaestro uninstaller (it lists what it removes and asks for confirmation).</summary>
    public static bool LaunchHidMaestroUninstall()
    {
        var p = FindHidMaestroUninstaller();
        if (p == null) return false;
        try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true, Verb = "runas" }); return true; } catch { return false; }
    }

    public static bool IsHidMaestroDriverInstalled()
    {
        try { using var ctx = new HMContext(); return ctx.IsDriverInstalled; } catch { return false; }
    }

    public static string HidMaestroVersion() =>
        typeof(HMContext).Assembly.GetName().Version?.ToString() ?? "?";
}
