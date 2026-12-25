namespace ProInput;

/// <summary>A profile that can be chosen by a shortcut or for a game. Id: "preset:id" or "user:name" (the names of the built-in ones depend on the language).</summary>
internal sealed record ProfileChoice(string Id, string Name, Profile Profile);

/// <summary>Session, changing profile without the window: from the pad, or with the game. Unsaved changes are never lost: they are set aside with their profile and come back with it.</summary>
internal sealed partial class Session
{
    sealed record AsideFile(List<ProfileSnapshot> Profiles);
    Dictionary<string, ProfileSnapshot> aside = new(StringComparer.OrdinalIgnoreCase);
    GameWatch watch = new("", ""); uint gamePid;

    public IReadOnlyList<ProfileChoice> Choices() => [.. Presets.All.Select(p => new ProfileChoice("preset:" + p.Id, Loc.T(p.NameKey), p.Profile)), .. Store.List().Select(f => new ProfileChoice("user:" + f.Name, f.Name, f.Settings))];
    static string IdOf(string name) => Presets.All.FirstOrDefault(p => Strings.Fr[p.NameKey] == name || Strings.En[p.NameKey] == name) is { } p ? "preset:" + p.Id : "user:" + name;
    public string ActiveId => IdOf(ActiveName);
    /// <summary>The name to show for an id, also when the profile is gone.</summary>
    public static string NameOf(string id) => id.StartsWith("preset:", StringComparison.Ordinal) && Presets.All.FirstOrDefault(p => p.Id == id[7..]) is { } p ? Loc.T(p.NameKey) : id.StartsWith("user:", StringComparison.Ordinal) ? id[5..] : id;

    /// <summary>Makes this profile the working one. Returns false when it does not exist any more. The profile already in use is left as it is, unsaved changes included.</summary>
    public bool SwitchTo(string id)
    {
        if (string.Equals(id, ActiveId, StringComparison.OrdinalIgnoreCase)) return true;
        var kept = aside.Values.FirstOrDefault(s => string.Equals(IdOf(s.Name), id, StringComparison.OrdinalIgnoreCase)); Profile? saved = null;
        if (kept == null)
        {
            saved = id.StartsWith("preset:", StringComparison.Ordinal) ? Presets.All.FirstOrDefault(p => p.Id == id[7..])?.Profile : id.StartsWith("user:", StringComparison.Ordinal) ? SafeLoad(id[5..]) : null;
            if (saved == null) { Log.Warn("Profile to switch to not found: " + id); return false; }
        }
        undo = null;
        if (Dirty) aside[ActiveName] = tracker.Snapshot();
        if (kept != null) { aside.Remove(kept.Name); tracker.Revert(kept); } else tracker.Load(saved!, NameOf(id));
        SaveAside(); Publish("switch", true); return true;
    }
    Profile? SafeLoad(string name) { try { return Store.Load(name)?.Settings; } catch (Exception e) { Log.Handled("Reading the profile " + name, e); return null; } }

    void DropAside(string name) { if (aside.Remove(name)) SaveAside(); }

    void LoadAside()
    {
        try
        {
            if (!File.Exists(AppPaths.AsideFile) || Json.Deserialize<AsideFile>(File.ReadAllText(AppPaths.AsideFile)) is not { Profiles: { } list }) return;
            foreach (var s in list) if (s is { Profile: { Valid: true }, Name: not null }) aside[s.Name] = s with { Profile = ProfileRules.Upgrade(s.Profile), Baseline = ResolveSaved(s.Name) };
        }
        catch (Exception e) { Log.Handled("Reading the profiles set aside", e); }
    }

    void SaveAside()
    {
        try { if (aside.Count == 0) File.Delete(AppPaths.AsideFile); else AtomicFile.WriteAllText(AppPaths.AsideFile, Json.Serialize(new AsideFile([.. aside.Values]))); }
        catch (Exception e) { Log.Handled("Writing the profiles set aside", e); }
    }

    /// <summary>A saved profile was deleted: nothing points at it any more.</summary>
    public void ForgetProfile(string name)
    {
        string id = "user:" + name; DropAside(name);
        SaveSettings(x => x with { Switch = x.Switch with { Shortcuts = [.. x.Switch.Shortcuts.Where(k => k.Profile != id)], GameList = [.. x.Switch.GameList.Where(g => g.Profile != id)] } });
    }

    /// <summary>About once a second: does the program in front ask for a profile, has the game closed? Returns the id of the profile to load, or null.</summary>
    public string? LookAtGames()
    {
        var w = Settings.Switch; string? load;
        if (!w.Games || w.GameList.Count == 0) { if (watch.Game == "") return null; load = watch.Stop(); }
        else
        {
            string front = Programs.Front(out uint pid); bool running = false;
            if (watch.Game != "") { if (gamePid == 0) gamePid = Programs.Find(watch.Game); running = gamePid != 0 && Programs.Alive(gamePid) || front.Equals(watch.Game, StringComparison.OrdinalIgnoreCase); }
            load = watch.Step(w.GameList, front, running, ActiveId);
            if (watch.Game == "") gamePid = 0; else if (front.Equals(watch.Game, StringComparison.OrdinalIgnoreCase)) gamePid = pid;      // a game that starts again has another process
        }
        if (watch.Game != w.Game || watch.Usual != w.Usual) { SaveSettings(x => x with { Switch = x.Switch with { Game = watch.Game, Usual = watch.Usual } }); Log.Info(watch.Game == "" ? "Game closed: usual profile" : $"Game in front: {watch.Game}"); }
        return load;
    }
}
