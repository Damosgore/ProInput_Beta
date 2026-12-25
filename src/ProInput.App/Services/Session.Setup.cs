using HIDMaestro;
namespace ProInput;

/// <summary>Session, the first installation: what is there, what is missing, installing it, and restarting Windows when needed (see SetupFlow).</summary>
internal sealed partial class Session
{
    static DateTime Boot => SetupFlow.Boot(DateTime.UtcNow, Environment.TickCount64);
    public bool RestartNeeded => SetupFlow.StillPending(Settings.General.RestartAskedAtBoot, Boot);
    /// <summary>The next step of the installation at the last look; null = not looked at yet. Pad = everything is there.</summary>
    public SetupStep? Setup { get; private set; }
    public bool MaestroInstalled { get; private set; }

    public async Task<SetupStep> LookAtSetupAsync()
    {
        RefreshComponents(); MaestroInstalled = await Task.Run(Components.IsHidMaestroDriverInstalled); bool answers = false;
        if (HidHide is { } hh) try { await hh.ReadStateAsync(); answers = true; } catch (Exception e) { Log.Handled("Asking HidHide's driver", e); }
        if (Settings.General.RestartAskedAtBoot != null && !RestartNeeded) SaveSettings(x => x with { General = x.General with { RestartAskedAtBoot = null } });
        var step = SetupFlow.Next(MaestroInstalled, HidHide != null, answers, RestartNeeded); bool changed = Setup != step; Setup = step; if (changed) Changed?.Invoke(); return step;
    }

    /// <summary>Installs what is missing: the virtual pad driver, then HidHide. Returns null, or why it stopped.</summary>
    public async Task<string?> InstallComponentsAsync(IProgress<string> progress)
    {
        SaveSettings(x => x with { AcceptedDriverNotice = true });
        if (!await Task.Run(Components.IsHidMaestroDriverInstalled))
        {
            progress.Report("setup.doing.hm");
            try { await Task.Run(() => { using var ctx = new HMContext(); ctx.LoadDefaultProfiles(); ctx.InstallDriver(); }); } catch (Exception e) { Log.Error("HIDMaestro install", e); return Loc.T("setup.fail.hm", e.Message); }
            if (!await Task.Run(Components.IsHidMaestroDriverInstalled)) return Loc.T("setup.fail.hm", "?");
        }
        RefreshComponents();
        if (HidHide == null)
        {
            progress.Report("setup.doing.hh"); var r = await Components.InstallHidHideAsync();
            if (r is InstallOutcome.NotFound or InstallOutcome.Failed) return Loc.T(r == InstallOutcome.NotFound ? "comp.nofile" : "comp.installfail");
            if (r == InstallOutcome.RebootRequired) AskRestart();
            RefreshComponents(); if (HidHide == null && r != InstallOutcome.RebootRequired) return Loc.T("comp.installfail");
        }
        progress.Report("setup.doing.check");
        if (await LookAtSetupAsync() == SetupStep.Restart) AskRestart();
        return null;
    }
    void AskRestart() { var boot = Boot; SaveSettings(x => x with { General = x.General with { RestartAskedAtBoot = boot, SetupPending = true } }); }

    /// <summary>Restarts Windows; ProInput opens again by itself afterwards, at the right step.</summary>
    public async Task RestartWindowsAsync()
    {
        SaveSettings(x => x with { General = x.General with { SetupPending = true } }); FlushCurrent();
        try { await Startup.ResumeOnceAsync(true); } catch (Exception e) { Log.Warn("Reopening after the restart: " + e.Message); }
        var (code, o, err) = await Admin.RunAsync("shutdown.exe", "/r /t 2 /d p:4:2", 15000); if (code != 0) throw new InvalidOperationException((o + " " + err).Trim());
    }
}
