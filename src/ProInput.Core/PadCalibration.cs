using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
namespace ProInput;

/// <summary>What was measured on one stick of one physical pad: centre and range of each axis, asymmetry, outer outline. Null = not measured.</summary>
/// <param name="Tremble">The pad's own trembling at the last guided calibration (null = measured before 0.15).</param><param name="Filter">The two optional filters.</param>
public sealed record StickCal(AxisCal? X = null, AxisCal? Y = null, StickAsym? Asym = null, StickRim? Rim = null, double? Tremble = null, StickFilter? Filter = null)
{
    public static StickCal Of(Stick s) => new(s.X, s.Y, s.Asym, s.Rim);
    public Stick ApplyTo(Stick s) => s with { X = X, Y = Y, Asym = Asym, Rim = Rim };
    [JsonIgnore] public bool IsEmpty => X == null && Y == null && Asym == null && Rim == null && Filter == null;
    [JsonIgnore] public bool Valid => (Filter?.Valid ?? true) && Tremble is null or (>= 0 and <= 1);
}

/// <summary>Calibration of both sticks of one pad. It belongs to the pad, not to the way of playing: it is kept apart from the profiles and laid over whichever is active.</summary>
public sealed record PadCal(StickCal Left, StickCal Right)
{
    public static readonly PadCal Empty = new(new(), new());
    public static PadCal Of(Profile p) => new(StickCal.Of(p.Left), StickCal.Of(p.Right));
    public Profile ApplyTo(Profile p) => p with { Left = Left.ApplyTo(p.Left), Right = Right.ApplyTo(p.Right) };
    public StickCal Side(int side) => side == 0 ? Left : Right;
    public PadCal WithSide(int side, StickCal c) => side == 0 ? this with { Left = c } : this with { Right = c };
    [JsonIgnore] public bool IsEmpty => Left.IsEmpty && Right.IsEmpty;
    [JsonIgnore] public bool Valid => Left is { Valid: true } && Right is { Valid: true } && ApplyTo(Profile.Default).Valid;
}

/// <summary>How a connected pad is recognised. With a serial number (Bluetooth address of a DualSense, USB serial…) this very pad is recognised; without one, only its
/// model is. The serial is never stored nor written to a report: the key holds a short hash of it.</summary>
public sealed record PadKey(ushort Vid, ushort Pid, string Name, string? Serial = null)
{
    public bool Unique => Usable(Serial);
    public string Model => $"{Vid:X4}:{Pid:X4}";
    public string Key => Unique ? $"sn:{Model}:{Hash(Clean(Serial!))}" : "id:" + Model;

    static string Clean(string s) => new([.. s.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
    /// <summary>Many cheap pads carry an empty or filler serial, the same on every unit (0000…, 1234…): that identifies nothing.</summary>
    public static bool Usable(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return false;
        var c = Clean(serial);
        return c.Length >= 6 && c.Distinct().Count() >= 3 && !"0123456789ABCDEF0123456789".Contains(c);
    }
    static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("ProInput pad " + s)))[..12];

    /// <summary>The serial inside a USB device's instance id (USB\VID_x&amp;PID_y\SERIAL), or null: without a serial Windows makes one up from the port, with "&amp;" in it.</summary>
    public static string? SerialFromUsbInstance(string id)
    {
        var parts = id.Split('\\');
        return parts.Length == 3 && parts[0].Equals("USB", StringComparison.OrdinalIgnoreCase) && !parts[2].Contains('&') && Usable(parts[2]) ? parts[2] : null;
    }
}

/// <summary>One saved calibration, under the name the user gave it (usually the pad's). PadKey / Vid / Pid: the pad it was measured on (empty = unknown, imported).</summary>
public sealed record CalibrationEntry(string Name, PadCal Cal, string PadKey = "", ushort Vid = 0, ushort Pid = 0, string PadName = "", DateTime? SavedUtc = null);

public enum CalReason
{
    /// <summary>Nothing saved, or nothing that fits.</summary>
    None,
    /// <summary>This very pad was recognised.</summary>
    ThisPad,
    /// <summary>Last choice made for this model (the pad gives no serial of its own).</summary>
    SameModel,
    /// <summary>The last calibration used, for lack of anything better.</summary>
    LastUsed,
    /// <summary>The user chose "none" for this pad.</summary>
    ChosenNone,
    /// <summary>Automatic application is off and nothing was picked yet.</summary>
    AutoOff,
    /// <summary>Calibrations exist but the last one used belongs to another pad.</summary>
    OtherPad,
}

public readonly record struct CalPick(CalibrationEntry? Entry, CalReason Reason);

/// <summary>All saved calibrations and which one goes with which pad. Immutable: each change gives a new book, so undo is keeping the previous one.</summary>
public sealed record CalibrationBook
{
    public int Version { get; init; } = 1;
    /// <summary>Apply a calibration by itself when a pad is opened.</summary>
    public bool Auto { get; init; } = true;
    public string? LastUsed { get; init; }
    public List<CalibrationEntry> Entries { get; init; } = [];
    /// <summary>Pad key → calibration name ("" = none wanted for that pad).</summary>
    public Dictionary<string, string> Choices { get; init; } = [];

    static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    public CalibrationEntry? Find(string? name) => string.IsNullOrEmpty(name) ? null : Entries.FirstOrDefault(e => Same(e.Name, name));

    /// <summary>The calibration for a pad: what was picked in this run, then this very pad (or its model) as last chosen, then the last one used, unless it clearly
    /// belongs to another pad.</summary>
    public CalPick Resolve(PadKey? pad, IReadOnlyDictionary<string, string>? picked = null)
    {
        string key = pad?.Key ?? "";
        if (picked != null && picked.TryGetValue(key, out var now)) return Choice(now);
        if (!Auto) return new(null, CalReason.AutoOff);
        if (pad != null && Choices.TryGetValue(key, out var saved) && (saved.Length == 0 || Find(saved) != null)) return Choice(saved);
        if (Find(LastUsed) is not { } last) return new(null, CalReason.None);
        return pad != null && OtherPad(last, pad) ? new(null, CalReason.OtherPad) : new(last, CalReason.LastUsed);

        CalPick Choice(string name) => Find(name) is { } e ? new(e, pad == null ? CalReason.LastUsed : pad.Unique ? CalReason.ThisPad : CalReason.SameModel) : new(null, CalReason.ChosenNone);
    }

    /// <summary>Certainly not the pad the calibration was measured on: another maker, or the same model with another serial. A different product id of the same maker is
    /// not enough: many pads change it between cable and dongle. 045E is not enough either: it is what any pad in Xbox mode may report.</summary>
    static bool OtherPad(CalibrationEntry e, PadKey pad)
    {
        if (e.Vid == 0 || pad.Vid == 0) return false;
        if (e.Vid != pad.Vid) return e.Vid != 0x045E && pad.Vid != 0x045E;
        return e.Pid == pad.Pid && pad.Unique && e.PadKey.StartsWith("sn:", StringComparison.Ordinal) && e.PadKey != pad.Key;
    }

    /// <summary>The user picked a calibration (null = none) for the connected pad: remembered for that pad, and as the last one used.</summary>
    public CalibrationBook Choose(string? name, PadKey? pad)
    {
        var e = Find(name); var c = new Dictionary<string, string>(Choices);
        if (pad != null) c[pad.Key] = e?.Name ?? "";
        return this with { Choices = c, LastUsed = e?.Name ?? (pad == null ? null : LastUsed) };
    }

    /// <summary>Adds a calibration or replaces the one of the same name, and uses it for the connected pad.</summary>
    public CalibrationBook Save(string name, PadCal cal, PadKey? pad, DateTime? now = null)
    {
        name = CleanName(name);
        if (name.Length == 0) throw new ArgumentException("Empty calibration name");
        if (!cal.Valid) throw new ArgumentException("Invalid calibration");
        var old = Find(name);
        var e = new CalibrationEntry(old?.Name ?? name, cal, pad?.Key ?? old?.PadKey ?? "", pad?.Vid ?? old?.Vid ?? 0, pad?.Pid ?? old?.Pid ?? 0, pad?.Name ?? old?.PadName ?? "", now ?? DateTime.UtcNow);
        var list = Entries.ToList(); int i = old == null ? -1 : list.IndexOf(old);
        if (i >= 0) list[i] = e; else list.Add(e);
        list.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        return (this with { Entries = list }).Choose(e.Name, pad);
    }

    public CalibrationBook Rename(string from, string to)
    {
        to = CleanName(to); var e = Find(from);
        if (e == null || to.Length == 0 || (!Same(from, to) && Find(to) != null)) return this;
        return this with
        {
            Entries = [.. Entries.Select(x => ReferenceEquals(x, e) ? x with { Name = to } : x).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)],
            Choices = Choices.ToDictionary(k => k.Key, k => Same(k.Value, from) ? to : k.Value), LastUsed = Same(LastUsed, from) ? to : LastUsed,
        };
    }

    public CalibrationBook Delete(string name) => this with
    {
        Entries = [.. Entries.Where(e => !Same(e.Name, name))],
        Choices = Choices.Where(k => !Same(k.Value, name)).ToDictionary(k => k.Key, k => k.Value), LastUsed = Same(LastUsed, name) ? null : LastUsed,
    };

    public static string CleanName(string? s)
    {
        var t = new string([.. (s ?? "").Where(c => !char.IsControl(c))]).Trim();
        return t.Length > 60 ? t[..60].TrimEnd() : t;
    }

    /// <summary>First start of a version that keeps calibrations apart: those stored inside the profiles become named calibrations. The first source is the working
    /// profile: the calibration in use stays in use. Identical ones are taken once.</summary>
    public static CalibrationBook FromProfiles(IEnumerable<(string Name, Profile Profile)> sources, PadSignature? lastPad)
    {
        var book = new CalibrationBook(); bool first = true;
        foreach (var (name, p) in sources)
        {
            var cal = PadCal.Of(p); bool working = first; first = false;
            if (cal.IsEmpty || !cal.Valid || book.Entries.Any(e => e.Cal == cal)) continue;
            string n = CleanName(name), unique = n.Length == 0 ? "Calibration" : n;
            for (int i = 2; book.Find(unique) != null; i++) unique = $"{n} {i}";
            book.Entries.Add(new CalibrationEntry(unique, cal, "", lastPad?.Vid ?? 0, lastPad?.Pid ?? 0, lastPad?.Name ?? "", DateTime.UtcNow));
            if (working) book = book with { LastUsed = unique };
        }
        return book;
    }

    /// <summary>Null when the file does not exist. A damaged file is set aside (.bad) rather than overwritten, and entries that do not hold together are skipped.</summary>
    public static CalibrationBook? Load(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var b = Json.Deserialize<CalibrationBook>(File.ReadAllText(path)) ?? new();
            return b with { Entries = [.. (b.Entries ?? []).Where(e => e is { Cal.Valid: true } && CleanName(e.Name).Length > 0)], Choices = b.Choices ?? [] };
        }
        catch (Exception e)
        {
            Log.Warn("Calibrations not readable, starting without them (kept as .bad): " + e.Message);
            try { File.Copy(path, path + ".bad", true); } catch (Exception e2) { Log.Handled("Keeping the damaged calibration file", e2); }
            return new();
        }
    }

    /// <summary>Null on success, otherwise the reason.</summary>
    public string? SaveTo(string path)
    {
        try { AtomicFile.WriteAllText(path, Json.Serialize(this)); return null; } catch (Exception e) { return e.Message; }
    }
}
