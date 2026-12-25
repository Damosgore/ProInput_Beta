using System.Security;
using System.Security.Principal;
namespace ProInput;

/// <summary>Start with Windows through a scheduled task that runs at logon with the highest privileges
/// (the app needs administrator rights; a plain Run-key entry would show a UAC prompt at every boot).</summary>
internal static class Startup
{
    const string TaskName = "ProInput", ResumeTask = "ProInputSetup";
    /// <summary>Argument of the one-time start after the restart of the first installation.</summary>
    public const string ResumeArg = "--resume-setup";

    public static Task<bool> IsEnabledAsync() => ExistsAsync(TaskName);
    static async Task<bool> ExistsAsync(string task) => (await Admin.RunAsync("schtasks.exe", $"/Query /TN {task}", 15000)).Code == 0;

    public static Task SetAsync(bool enabled) => SetAsync(TaskName, "--background", enabled);
    /// <summary>Opens ProInput once at the next logon (it removes the task itself), or gives up on it.</summary>
    public static Task ResumeOnceAsync(bool enabled) => SetAsync(ResumeTask, ResumeArg, enabled);

    static async Task SetAsync(string task, string args, bool enabled)
    {
        if (!enabled)
        {
            await Admin.RunAsync("schtasks.exe", $"/Delete /TN {task} /F", 15000);
            return;
        }
        string user = WindowsIdentity.GetCurrent().Name, exe = Environment.ProcessPath!;
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>ProInput</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(user)}</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{SecurityElement.Escape(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>{args}</Arguments></Exec></Actions>
            </Task>
            """;
        string tmp = Path.Combine(Path.GetTempPath(), "proinput-task-" + Guid.NewGuid().ToString("N")[..8] + ".xml");
        string detail = "";
        try
        {
            await File.WriteAllTextAsync(tmp, xml, System.Text.Encoding.Unicode);
            var (code, o, e) = await Admin.RunAsync("schtasks.exe", $"/Create /TN {task} /XML \"{tmp}\" /F", 20000);
            detail = $"XML create: code {code} {o} {e}".Trim(); Log.Info("Startup task: " + detail);
        }
        catch (Exception ex) { detail = "XML create failed: " + ex.Message; Log.Warn("Startup task: " + detail); }
        finally { try { File.Delete(tmp); } catch { } }

        if (!await ExistsAsync(task))
        {   // fallback: plain command line (same trigger, highest privileges, 5 s delay)
            var (code, o, e) = await Admin.RunAsync("schtasks.exe", $"/Create /TN {task} /TR \"\\\"{exe}\\\" {args}\" /SC ONLOGON /RL HIGHEST /DELAY 0000:05 /F", 20000);
            detail += $" | command-line create: code {code} {o} {e}"; Log.Info("Startup task: command-line create: " + code + " " + o + " " + e);
            if (!await ExistsAsync(task)) throw new InvalidOperationException(detail.Trim());
        }
    }
}
