using System.Text.Json;
using System.Text.RegularExpressions;
namespace ProInput;

/// <summary>Built-in profile. NameKey/DescKey are localisation keys.</summary>
public sealed record Preset(string Id, string NameKey, string DescKey, Profile Profile);

public static class Presets
{
    public static IReadOnlyList<Preset> All { get; } =
    [
        new("native", "preset.native", "preset.native.desc", Profile.Default),
        new("bits8", "preset.bits8", "preset.bits8.desc", Profile.Default with { Left = new Stick(Bits: 8) }),
        new("mecaprecis", "preset.mecaprecis", "preset.mecaprecis.desc", MecaPrecis),
        new("freestyle", "preset.freestyle", "preset.freestyle.desc", Freestyle),
        new("damos", "preset.damos", "preset.damos.desc", Damos),
    ];

    static Profile MecaPrecis => new(
        Left: new Stick(Shape: Inner.Axial, Gate: Outer.Square, Dead: .06, Anti: .06, OuterDead: .01, Bits: 8,
            CurveType: CurveKind.Sine, SineAmount: .25, CurveSmooth: 1),
        Right: new Stick(),
        LeftTrigger: new TriggerSettings(0, 1, .9, CurveKind.Power, 0),
        RightTrigger: new TriggerSettings(0, 1, .9, CurveKind.Power, 1));

    static Profile Freestyle => new(
        Left: new Stick(Shape: Inner.Axial, Gate: Outer.Square, Dead: .1, Anti: .1, OuterDead: .05, Bits: 8,
            CurveType: CurveKind.Sine, SineAmount: 0, CurveSmooth: 1),
        Right: new Stick(),
        LeftTrigger: new TriggerSettings(0, .95, .7, CurveKind.Power, 0),
        RightTrigger: new TriggerSettings(0, .95, .7, CurveKind.Power, 1));

    static Profile Damos => new(
        Left: new Stick(Shape: Inner.Square, Gate: Outer.Square, Bits: 8, CurveType: CurveKind.Custom, SineAmount: 0, CurveSmooth: 1,
            CurvePoints: new CurvePoints(new(.175, .13), new(.365, .3), new(.54, .495), new(.69, .67), new(.84, .835))),
        Right: new Stick(),
        LeftTrigger: new TriggerSettings(0, 1, .9, CurveKind.Power, 0),
        RightTrigger: new TriggerSettings(0, 1, .9, CurveKind.Power, 1));
}

/// <summary>Reads/writes user profiles (one JSON file per profile) and imports legacy files.</summary>
public sealed class ProfileStore(string directory)
{
    public string Directory { get; } = directory;

    public static string Sanitize(string name)
    {
        var s = Regex.Replace(name.Trim(), @"[\\/:*?""<>|\x00-\x1f]", "_").Trim(' ', '.');
        if (s.Length > 60) s = s[..60].TrimEnd();
        return s;
    }

    string PathFor(string name) => Path.Combine(Directory, Sanitize(name) + ".rlprofile.json");

    public IReadOnlyList<ProfileFile> List()
    {
        var result = new List<ProfileFile>();
        if (!System.IO.Directory.Exists(Directory)) return result;
        foreach (var f in System.IO.Directory.EnumerateFiles(Directory, "*.rlprofile.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            try { var p = ReadFile(f); if (p is { Settings.Valid: true }) result.Add(p); } catch { /* ignore corrupt file */ }
        }
        return result;
    }

    public ProfileFile? Load(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path)) return null;
        var p = ReadFile(path);
        return p is { Settings.Valid: true } ? p : null;
    }

    public ProfileFile Save(string name, Profile settings, string? notes = null)
    {
        var clean = Sanitize(name);
        if (clean.Length == 0) throw new ArgumentException("Empty profile name");
        if (!settings.Valid) throw new ArgumentException("Invalid settings");
        System.IO.Directory.CreateDirectory(Directory);
        var file = new ProfileFile(clean, settings, notes, 2, DateTime.UtcNow);
        AtomicFile.WriteAllText(PathFor(clean), Json.Serialize(file));
        return file;
    }

    public bool Delete(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    /// <summary>The working profile (name + settings + "modified" flag) kept between runs, so the app restarts exactly as it was closed.
    /// Returns null on success, otherwise the reason it could not be written (the caller keeps the change pending and shows the error).</summary>
    public static string? SaveCurrent(string path, string name, Profile p, bool dirty)
    {
        if (!p.Valid) return "invalid profile";
        try { AtomicFile.WriteAllText(path, Json.Serialize(new ProfileFile(name, p, dirty ? "dirty" : null, 2, DateTime.UtcNow))); return null; }
        catch (Exception e) { return e.Message; }
    }

    public static (string Name, Profile Profile, bool Dirty)? LoadCurrent(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var f = Json.Deserialize<ProfileFile>(File.ReadAllText(path));
            if (f == null || f.Settings == null || !f.Settings.Valid) return null;
            return (string.IsNullOrWhiteSpace(f.Name) ? "?" : f.Name, ProfileRules.Upgrade(f.Settings), f.Notes == "dirty");
        }
        catch { return null; }
    }

    public static void Export(string path, ProfileFile file) => File.WriteAllText(path, Json.Serialize(file));

    /// <summary>Accepts the v2 file format and the raw Profile JSON written by v0.1.x.</summary>
    public static ProfileFile Import(string path)
    {
        var p = ReadFile(path) ?? throw new InvalidDataException("Empty file");
        if (!p.Settings.Valid) throw new InvalidDataException("Invalid profile settings");
        return p;
    }

    /// <summary>A profile file exactly as written, with the calibration earlier versions stored in it (null when unreadable). Only for taking those calibrations over.</summary>
    public static ProfileFile? ReadUnstripped(string path)
    {
        try { return File.Exists(path) && ReadFile(path, false) is { Settings.Valid: true } f ? f : null; }
        catch (Exception e) { Log.Handled("Looking for a calibration in " + Path.GetFileName(path), e); return null; }
    }

    public IEnumerable<ProfileFile> ListUnstripped() => !System.IO.Directory.Exists(Directory) ? []
        : System.IO.Directory.EnumerateFiles(Directory, "*.rlprofile.json").Order(StringComparer.OrdinalIgnoreCase).Select(ReadUnstripped).OfType<ProfileFile>().ToList();

    static ProfileFile? ReadFile(string path, bool upgrade = true)
    {
        var text = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Not a profile");
        bool isV2 = doc.RootElement.EnumerateObject().Any(p => p.Name.Equals("Settings", StringComparison.OrdinalIgnoreCase));
        if (isV2) { var f = Json.Deserialize<ProfileFile>(text); return upgrade ? ProfileRules.Upgrade(f) : f; }
        var legacy = Json.Deserialize<Profile>(text) ?? throw new InvalidDataException("Not a profile");
        var name = Path.GetFileName(path).Replace(".rlprofile.json", "").Replace(".json", "");
        return new ProfileFile(Sanitize(name).Length > 0 ? Sanitize(name) : "Imported", upgrade ? ProfileRules.Upgrade(legacy) : legacy);
    }
}

/// <summary>Single source of truth for the working profile: the profile itself (immutable), its name, a revision that grows with every change, where the
/// last change came from, and "modified" defined as a real difference from the saved profile (so editing a value and putting it back is not "modified").
/// Loading a saved profile and editing the current one are different operations.</summary>
public sealed class ProfileTracker
{
    public Profile Current { get; private set; } = Profile.Default;
    public string Name { get; private set; } = "";
    public int Revision { get; private set; }
    public string Origin { get; private set; } = "";
    Profile? baseline; bool legacyDirty;
    /// <summary>Modified compared with the saved profile of that name; when that profile is unknown (deleted, never saved) the last known flag is kept.</summary>
    public bool Dirty => baseline != null ? Current != baseline : legacyDirty;

    /// <summary>A saved or built-in profile was loaded: it becomes the reference, nothing is modified.</summary>
    public void Load(Profile p, string name, string origin = "load") { Current = p; Name = name; baseline = p; legacyDirty = false; Touch(origin); }

    /// <summary>The user (or a tool such as the calibration) edited the current profile. Returns false and changes nothing when the combination is invalid.</summary>
    public bool Edit(Profile p, string origin)
    {
        if (!p.Valid) return false;
        if (p == Current) return true;
        Current = p; if (baseline == null) legacyDirty = true; Touch(origin); return true;
    }

    /// <summary>The current profile was saved under this name: it is now the reference.</summary>
    public void MarkSaved(string name) { Name = name; baseline = Current; legacyDirty = false; Touch("save"); }

    /// <summary>Start-up: the working profile as it was closed, with the saved profile of that name (when it can be found) as reference.</summary>
    public void Restore(Profile p, string name, bool wasDirty, Profile? savedReference)
    {
        Current = p; Name = name; baseline = savedReference; legacyDirty = wasDirty; Touch("restore");
    }

    public ProfileSnapshot Snapshot() => new(Current, Name, baseline, legacyDirty);

    /// <summary>Goes back to an earlier snapshot (single-level undo of a load or a calibration change).</summary>
    public void Revert(ProfileSnapshot s) { Current = s.Profile; Name = s.Name; baseline = s.Baseline; legacyDirty = s.LegacyDirty; Touch("undo"); }

    void Touch(string origin) { Revision++; Origin = origin; }
}

public sealed record ProfileSnapshot(Profile Profile, string Name, Profile? Baseline, bool LegacyDirty);
