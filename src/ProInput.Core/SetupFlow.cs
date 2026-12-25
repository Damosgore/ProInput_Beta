namespace ProInput;

public enum SetupStep { Install, Restart, Pad, Activate }

/// <summary>The first-install assistant: which step comes next. Restart is only there when Windows needs it.</summary>
public static class SetupFlow
{
    /// <param name="maestro">Virtual pad driver installed.</param><param name="hidHide">HidHide installed.</param><param name="hidHideAnswers">Its driver answers: it is really running.</param>
    /// <param name="restartNeeded">An installer asked for a restart that has not happened yet.</param>
    public static SetupStep Next(bool maestro, bool hidHide, bool hidHideAnswers, bool restartNeeded) =>
        !maestro || !hidHide ? SetupStep.Install : restartNeeded || !hidHideAnswers ? SetupStep.Restart : SetupStep.Pad;

    /// <summary>Everything is there and works.</summary>
    public static bool Complete(bool maestro, bool hidHide, bool hidHideAnswers, bool restartNeeded) => Next(maestro, hidHide, hidHideAnswers, restartNeeded) == SetupStep.Pad;

    /// <summary>When Windows started, from the running time: a "shut down" with fast start-up does not count as a restart, and drivers are not loaded again either.</summary>
    public static DateTime Boot(DateTime utcNow, long uptimeMs) => utcNow.AddMilliseconds(-uptimeMs);
    /// <summary>Still the same Windows session as when the restart was asked for? (the clock may have been adjusted by a little)</summary>
    public static bool StillPending(DateTime? askedAtBoot, DateTime bootNow) => askedAtBoot is { } a && Math.Abs((bootNow - a).TotalSeconds) < 90;
}
