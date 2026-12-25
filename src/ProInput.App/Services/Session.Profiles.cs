namespace ProInput;

/// <summary>Session, the working profile: loading, publishing to the engine, saving, undo.</summary>
internal sealed partial class Session
{
    bool needSave;
    /// <summary>Writes the working profile if it changed (called about once a second and on exit). A failed write keeps the change pending and is reported.</summary>
    public void FlushCurrent()
    {
        if (!needSave) return;
        var err = ProfileStore.SaveCurrent(AppPaths.CurrentFile, ActiveName, Bridge.Settings, Dirty);
        if (err == null) { needSave = false; if (SaveError != null) { SaveError = null; SaveFailed?.Invoke(null); } }
        else if (err != SaveError) { SaveError = err; Log.Warn("Working profile not saved: " + err); SaveFailed?.Invoke(err); }
    }

    Profile? ResolveSaved(string name)
    {
        try
        {
            foreach (var p in Presets.All) if (string.Equals(Loc.T(p.NameKey), name, StringComparison.Ordinal)) return p.Profile;
            return Store.Load(name)?.Settings;
        }
        catch { return null; }
    }

    public void RefreshComponents()
    {
        var cli = HidHideService.FindCli();
        HidHide = cli == null ? null : new HidHideService(cli);
    }

    ProfileSnapshot? undo; string undoLabel = "";
    public bool CanUndo => undo != null;
    public string UndoLabel => undoLabel;

    void Publish(string origin, bool flushNow)
    {
        Bridge.Settings = tracker.Current; needSave = true;
        if (flushNow) FlushCurrent();
        ProfileChanged?.Invoke(origin); Changed?.Invoke();
    }

    /// <summary>Loads a saved or built-in profile: it replaces the working profile and becomes the reference for "modified". The previous state can be undone once.</summary>
    public void ApplyProfile(Profile p, string name)
    {
        if (!p.Valid) throw new ArgumentException("Invalid profile");
        undo = tracker.Snapshot(); undoLabel = "load"; DropAside(name);
        tracker.Load(p, name); Publish("load", true);
    }

    /// <summary>Edits the working profile (a slider, the calibration…). The profile is marked as modified only if it now differs from the saved one.
    /// <paramref name="origin"/> lets the page that made the edit skip re-reading it. A combination outside the supported range is refused, and the user is told.</summary>
    public bool UpdateProfile(Profile p, string origin = "tuning", bool undoable = false)
    {
        if (!p.Valid)
        {
            Log.Warn("Profile edit rejected: the combination of values is outside the supported range");
            ProfileRejected?.Invoke(origin); return false;
        }
        if (undoable) { undo = tracker.Snapshot(); undoLabel = origin; }
        if (!tracker.Edit(p, origin)) return false;
        Publish(origin, false); return true;
    }

    /// <summary>Goes back to the state before the last load or calibration change.</summary>
    public bool UndoLast()
    {
        if (undo == null) return false;
        tracker.Revert(undo); undo = null; Publish("undo", true); return true;
    }

    /// <summary>The working profile was saved under this name (saving does not change it, it only makes it the reference).</summary>
    public void MarkSaved(string name) { DropAside(name); tracker.MarkSaved(name); needSave = true; FlushCurrent(); Changed?.Invoke(); }

    public void NotifyModeChanged() => ModeChanged?.Invoke();
}
