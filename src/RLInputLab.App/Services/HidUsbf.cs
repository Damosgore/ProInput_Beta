using System.Diagnostics;
using Microsoft.Win32;
namespace RLInputLab;

/// <summary>Integration with HIDUSBF (USB polling-rate overclock). HIDUSBF has no redistribution licence, so it is NOT bundled:
/// we only detect it, point to the official page and launch the copy the user downloaded.</summary>
internal static class HidUsbf
{
    public const string OfficialPage = "https://github.com/LordOfMice/hidusbf";

    /// <summary>True when the HIDUSBF driver service is registered in Windows.</summary>
    public static bool DriverInstalled()
    {
        try { using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\hidusbf"); return k != null; }
        catch { return false; }
    }

    /// <summary>Windows Memory Integrity (HVCI) blocks the patched HIDUSBF driver.</summary>
    public static bool MemoryIntegrityOn()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity");
            return k?.GetValue("Enabled") is int v && v == 1;
        }
        catch { return false; }
    }

    public static string? FindSetup(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
            return Directory.EnumerateFiles(folder, "SETUP.EXE", new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive, MaxRecursionDepth = 3 })
                .OrderBy(f => f.Length).FirstOrDefault();
        }
        catch { return null; }
    }

    public static bool Launch(string setupExe)
    {
        try { Process.Start(new ProcessStartInfo(setupExe) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(setupExe)! }); return true; }
        catch (Exception e) { Log.Warn("HIDUSBF launch failed: " + e.Message); return false; }
    }

    public static void OpenOfficialPage()
    {
        try { Process.Start(new ProcessStartInfo(OfficialPage) { UseShellExecute = true }); } catch (Exception e) { Log.Handled("Opening the HIDUSBF page", e); }
    }
}
