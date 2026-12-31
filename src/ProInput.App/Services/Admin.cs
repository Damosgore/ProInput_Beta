using System.Diagnostics;
using System.Security.Principal;
using System.Text;
namespace ProInput;

internal static class Admin
{
    public static bool IsElevated()
    {
        try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
    }

    public static bool Relaunch()
    {
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" }); return true; }
        catch { return false; }
    }

    /// <summary>Runs a process with redirected output and a timeout. Optional stdin text (closed afterwards).</summary>
    public static async Task<(int Code, string Out, string Err)> RunAsync(string exe, string args, int timeoutMs = 30000, string? stdin = null, Encoding? enc = null, string? dir = null)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir ?? "",
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = enc, StandardErrorEncoding = enc, StandardInputEncoding = enc,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start " + exe);
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        if (!string.IsNullOrEmpty(stdin)) await p.StandardInput.WriteAsync(stdin);
        p.StandardInput.Close();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException($"{Path.GetFileName(exe)} timed out"); }
        return (p.ExitCode, await o, await e);
    }
}
