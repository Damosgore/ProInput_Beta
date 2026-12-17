using System.Security;
using System.Security.Principal;
namespace RLInputLab;

/// <summary>Start with Windows through a scheduled task that runs at logon with the highest privileges
/// (the app needs administrator rights; a plain Run-key entry would show a UAC prompt at every boot).</summary>
internal static class Startup
{
    const string TaskName = "ProInput";

    public static async Task<bool> IsEnabledAsync()
    {
        var (code, _, _) = await Admin.RunAsync("schtasks.exe", $"/Query /TN {TaskName}", 15000);
        return code == 0;
    }

    public static async Task SetAsync(bool enabled)
    {
        if (!enabled)
        {
            await Admin.RunAsync("schtasks.exe", $"/Delete /TN {TaskName} /F", 15000);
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
              <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>--background</Arguments></Exec></Actions>
            </Task>
            """;
        string tmp = Path.Combine(Path.GetTempPath(), "proinput-task-" + Guid.NewGuid().ToString("N")[..8] + ".xml");
        string detail = "";
        try
        {
            await File.WriteAllTextAsync(tmp, xml, System.Text.Encoding.Unicode);
            var (code, o, e) = await Admin.RunAsync("schtasks.exe", $"/Create /TN {TaskName} /XML \"{tmp}\" /F", 20000);
            detail = $"XML create: code {code} {o} {e}".Trim(); Log.Info("Startup task: " + detail);
        }
        catch (Exception ex) { detail = "XML create failed: " + ex.Message; Log.Warn("Startup task: " + detail); }
        finally { try { File.Delete(tmp); } catch { } }

        if (!await IsEnabledAsync())
        {   // fallback: plain command line (same trigger, highest privileges, 5 s delay)
            var (code, o, e) = await Admin.RunAsync("schtasks.exe", $"/Create /TN {TaskName} /TR \"\\\"{exe}\\\" --background\" /SC ONLOGON /RL HIGHEST /DELAY 0000:05 /F", 20000);
            detail += $" | command-line create: code {code} {o} {e}"; Log.Info("Startup task: command-line create: " + code + " " + o + " " + e);
            if (!await IsEnabledAsync()) throw new InvalidOperationException(detail.Trim());
        }
    }
}
