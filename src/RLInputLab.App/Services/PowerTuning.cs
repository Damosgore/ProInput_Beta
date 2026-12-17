using System.Text.Json;
using System.Text.RegularExpressions;
namespace RLInputLab;

/// <summary>While the virtual pad is active (and the PC is on AC power), keep the CPU awake: no deep idle states, no frequency floor, no core parking.
/// Waking a sleeping core costs 0.1–2 ms, which is exactly the jitter seen on the virtual pad's delivery path. The previous values are saved in a file
/// and restored on stop, on exit and after a crash. Battery settings are never touched.</summary>
internal static class PowerTuning
{
    static readonly (string Alias, int Value)[] Targets = [("893dee8e-2bef-41e0-89c6-b55d0929964c", 100)];   // minimum processor state only: no idle-disable (hidden on many PCs, very hot) and no core-parking override (fights the game's core steering)
    /// <summary>True while the power settings are changed and not yet restored.</summary>
    public static bool IsApplied => File.Exists(BackupFile);
    static string BackupFile => Path.Combine(AppPaths.Root, "power-backup.json");
    sealed record Backup(string Scheme, Dictionary<string, int> Ac);
    static readonly SemaphoreSlim gate = new(1, 1);

    const string GuidPattern = @"[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}";
    static int restoreFailures;      // the periodic restore stops retrying after a few failed attempts (the backup file is kept for the next launch)

    /// <summary>Runs powercfg and says whether it succeeded: a failure is logged, never turned into an empty success.</summary>
    static async Task<(bool Ok, string Out)> Pc(string args)
    {
        var (code, o, e) = await Admin.RunAsync("powercfg.exe", args, 15000);
        if (code != 0) Log.Warn($"powercfg {args} failed (exit {code}) {e}".TrimEnd());
        return (code == 0, code == 0 ? o : "");
    }

    public static async Task ApplyAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (File.Exists(BackupFile)) return;                       // already applied (or an earlier crash left it: restore first)
            restoreFailures = 0;
            var active = Regex.Match((await Pc("/getactivescheme")).Out, GuidPattern);
            if (!active.Success) { Log.Warn("Power tuning: no active scheme found"); return; }
            string guid = active.Value; var saved = new Dictionary<string, int>();
            foreach (var (alias, value) in Targets)
            {
                // output is localised: the AC "current index" is the second-to-last hex number (AC, then DC)
                var hex = Regex.Matches((await Pc($"/qh {guid} SUB_PROCESSOR {alias}")).Out, @"0x[0-9a-fA-F]+");
                if (hex.Count < 2) { Log.Warn("Power tuning: cannot read " + alias); continue; }
                int current = Convert.ToInt32(hex[^2].Value, 16);
                saved[alias] = current;
            }
            if (saved.Count == 0) return;
            Directory.CreateDirectory(AppPaths.Root);
            AtomicFile.WriteAllText(BackupFile, JsonSerializer.Serialize(new Backup(guid, saved)));      // before changing anything
            bool ok = true;
            foreach (var (alias, value) in Targets) if (saved.ContainsKey(alias)) ok &= (await Pc($"/setacvalueindex {guid} SUB_PROCESSOR {alias} {value}")).Ok;
            ok &= (await Pc($"/setactive {guid}")).Ok;
            if (!ok) { Log.Warn("Power tuning could not be applied cleanly: putting the previous values back"); await RestoreCoreAsync(); return; }
            Log.Info("Power tuning applied (AC): " + string.Join(", ", saved.Keys));
        }
        catch (Exception e) { Log.Warn("Power tuning failed: " + e.Message); }
        finally { gate.Release(); }
    }

    public static async Task RestoreAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (!File.Exists(BackupFile) || restoreFailures >= 3) return;
            await RestoreCoreAsync();
        }
        catch (Exception e) { Log.Warn("Power restore failed: " + e.Message); }
        finally { gate.Release(); }
    }

    /// <summary>Puts the saved AC values back into the plan that was modified. The plan is re-activated only if it is still the active one
    /// (the user may have chosen another plan meanwhile). The backup is deleted only when every step succeeded.</summary>
    static async Task RestoreCoreAsync()
    {
        var b = JsonSerializer.Deserialize<Backup>(File.ReadAllText(BackupFile));
        if (b == null) { File.Delete(BackupFile); return; }
        bool ok = true;
        foreach (var (alias, value) in b.Ac) ok &= (await Pc($"/setacvalueindex {b.Scheme} SUB_PROCESSOR {alias} {value}")).Ok;
        var cur = Regex.Match((await Pc("/getactivescheme")).Out, GuidPattern);
        if (cur.Success && string.Equals(cur.Value, b.Scheme, StringComparison.OrdinalIgnoreCase)) ok &= (await Pc($"/setactive {b.Scheme}")).Ok;
        else Log.Info("The active power plan was changed during the session: it is not re-activated");
        if (ok) { File.Delete(BackupFile); restoreFailures = 0; Log.Info("Power settings restored"); }
        else { restoreFailures++; Log.Warn($"Power restore incomplete (attempt {restoreFailures}); the backup file is kept"); }
    }
}
