namespace ProInput;

/// <summary>Session, the stick calibrations: named, kept apart from the profiles, one chosen for each pad (see CalibrationBook). The bridge lays the active one over the profile.</summary>
internal sealed partial class Session
{
    readonly object calSync = new();
    CalibrationBook calBook = new(), calUndo = new(); bool calCanUndo;
    Dictionary<string, string> calPicked = [], calUndoPicked = [];      // choices of this run: they hold even when automatic application is off
    CalPick calPick; string calLogged = "";

    public CalibrationBook Calibrations { get { lock (calSync) return calBook; } }
    /// <summary>The pad the calibration was chosen for (null before any pad was opened).</summary>
    public PadKey? CalPad { get; private set; }
    public CalPick ActiveCalibration { get { lock (calSync) return calPick; } }
    /// <summary>Grows with every change of the active calibration or of the list; pages compare it.</summary>
    public int CalRevision { get; private set; }

    /// <summary>Reads the saved calibrations; the first time, takes over those that earlier versions stored inside the profiles.</summary>
    void LoadCalibrations()
    {
        var book = CalibrationBook.Load(AppPaths.CalibrationsFile);
        if (book == null)
        {
            var sources = new List<(string, Profile)> { (Loc.T("cal.imported"), ProfileStore.ReadUnstripped(AppPaths.CurrentFile)?.Settings ?? Profile.Default) };
            sources.AddRange(Store.ListUnstripped().Select(f => (Loc.T("cal.importedfrom", f.Name), f.Settings)));
            book = CalibrationBook.FromProfiles(sources, Settings.LastPad);
            if (book.Entries.Count > 0) Log.Info($"{book.Entries.Count} calibration(s) taken out of the profiles: {string.Join(", ", book.Entries.Select(e => e.Name))}");
            if (book.SaveTo(AppPaths.CalibrationsFile) is { } err) Log.Warn("Calibrations not saved: " + err);
        }
        lock (calSync) calBook = book;
        RefreshCalibration();
        Bridge.SourceOpened += OnSourceOpened;
    }

    /// <summary>On the input thread, before the first read of the pad: the right calibration is in place from the first position on.</summary>
    void OnSourceOpened(Device d, string? serial)
    {
        if (d.LooksVirtual) { lock (calSync) { Bridge.Calibration = PadCal.Empty; } return; }      // the latency test reads ProInput's own pad
        var sig = d.Signature; int slot = Bridge.XSlotOf(d);
        if (slot >= 0 && PadIdentity.IsGenericXInput(sig) && XInputNative.TryGetIds(slot, out ushort vid, out ushort pid) && PadIdentity.FromXInput(sig, vid, pid) is { } real) sig = real;
        if (!PadKey.Usable(serial)) serial = DevNode.UsbSerial(sig.Vid, sig.Pid);      // XInput never gives one; Windows often knows the USB one
        CalPad = new PadKey(sig.Vid, sig.Pid, d.Name, serial);
        RefreshCalibration();
    }

    void RefreshCalibration()
    {
        lock (calSync)
        {
            calPick = calBook.Resolve(CalPad, calPicked);
            Bridge.Calibration = calPick.Entry?.Cal ?? PadCal.Empty; CalRevision++;
            string line = $"Calibration: {calPick.Entry?.Name ?? "none"} ({calPick.Reason}), pad {CalPad?.Key ?? "none"}";
            if (line != calLogged) { calLogged = line; Log.Info(line); }
        }
        Changed?.Invoke();
    }

    /// <summary>Replaces the book, writes it, applies the result. Returns the reason when it could not be written (it still applies until the program closes).</summary>
    string? Update(CalibrationBook next)
    {
        string? err;
        lock (calSync)
        {
            calBook = next; err = next.SaveTo(AppPaths.CalibrationsFile);
        }
        if (err != null) Log.Warn("Calibrations not saved: " + err);
        RefreshCalibration(); return err;
    }

    /// <summary>Keeps the state before a change the user may take back (one level).</summary>
    void Remember() { lock (calSync) { calUndo = calBook; calUndoPicked = new(calPicked); calCanUndo = true; } }

    void Pick(string? name) { lock (calSync) calPicked[CalPad?.Key ?? ""] = name ?? ""; }

    /// <summary>Uses a saved calibration (null = none) with the connected pad, from now on.</summary>
    public string? ChooseCalibration(string? name) { Pick(name); return Update(Calibrations.Choose(name, CalPad)); }

    public string? SaveCalibration(string name, PadCal cal)
    {
        var next = Calibrations.Save(name, cal, CalPad); Remember(); Pick(CalibrationBook.CleanName(name)); return Update(next);
    }

    /// <summary>Changes the calibration in use without touching which pad it belongs to.</summary>
    public string? EditCalibration(PadCal cal, bool undoable)
    {
        if (ActiveCalibration.Entry is not { } e || !cal.Valid) return null;
        var b = Calibrations; if (undoable) Remember();
        return Update(b with { Entries = [.. b.Entries.Select(x => x.Name == e.Name ? x with { Cal = cal, SavedUtc = DateTime.UtcNow } : x)] });
    }

    public string? RenameCalibration(string from, string to)
    {
        var next = Calibrations.Rename(from, to);
        lock (calSync) foreach (var k in calPicked.Where(k => string.Equals(k.Value, from, StringComparison.OrdinalIgnoreCase)).Select(k => k.Key).ToList()) calPicked[k] = CalibrationBook.CleanName(to);
        return Update(next);
    }

    public string? DeleteCalibration(string name)
    {
        Remember();
        lock (calSync) foreach (var k in calPicked.Where(k => string.Equals(k.Value, name, StringComparison.OrdinalIgnoreCase)).Select(k => k.Key).ToList()) calPicked[k] = "";
        return Update(Calibrations.Delete(name));
    }

    public void SetCalibrationAuto(bool on) => Update(Calibrations with { Auto = on });

    public bool UndoCalibration()
    {
        CalibrationBook previous;
        lock (calSync) { if (!calCanUndo) return false; calCanUndo = false; previous = calUndo; calPicked = calUndoPicked; }
        Update(previous); return true;
    }
}
