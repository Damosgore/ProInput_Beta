using System.Text.Json;
using System.Text.RegularExpressions;
namespace ProInput;

public sealed record HhDevice(bool Present, bool Gaming, string SymbolicLink, string Vendor, string Product, string Serial,
    string Usage, string Description, string InstancePath, string XusbPath, string ContainerPath, int ContainerCount);

public sealed record HhContainer(string FriendlyName, IReadOnlyList<HhDevice> Devices);

public enum HideLevel { Standard = 1, Enhanced = 2 }

public sealed record HidePlanEntry(string Path, string Why, string Container);

public sealed record HidePlan(IReadOnlyList<HidePlanEntry> Entries, IReadOnlyList<string> RestartTargets, int MatchedDevices)
{
    public bool IsEmpty => Entries.Count == 0;
}

/// <summary>Current HidHide configuration as reported by the CLI list commands.</summary>
public sealed record HidHideState(bool CloakOn, bool InvOn, IReadOnlyList<string> Apps, IReadOnlyList<string> HiddenDevices)
{
    static readonly Regex Quoted = new("\"(.*)\"", RegexOptions.Compiled);

    public static HidHideState Parse(string text)
    {
        bool cloak = false, inv = false; var apps = new List<string>(); var devs = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('$', ' ');
            if (line.StartsWith("--cloak-on", StringComparison.OrdinalIgnoreCase)) cloak = true;
            else if (line.StartsWith("--cloak-off", StringComparison.OrdinalIgnoreCase)) cloak = false;
            else if (line.StartsWith("--inv-on", StringComparison.OrdinalIgnoreCase)) inv = true;
            else if (line.StartsWith("--inv-off", StringComparison.OrdinalIgnoreCase)) inv = false;
            else if (line.StartsWith("--app-reg", StringComparison.OrdinalIgnoreCase)) { var m = Quoted.Match(line); if (m.Success) apps.Add(m.Groups[1].Value); }
            else if (line.StartsWith("--dev-hide", StringComparison.OrdinalIgnoreCase)) { var m = Quoted.Match(line); if (m.Success) devs.Add(m.Groups[1].Value); }
        }
        return new(cloak, inv, apps, devs);
    }

    /// <summary>The CLI lists applications in DOS device form (\Device\HarddiskVolumeN\...), so compare on the path after the drive.</summary>
    public bool IsAppRegistered(string exePath)
    {
        string tail = exePath.Length > 2 && exePath[1] == ':' ? exePath[2..] : exePath;
        return Apps.Any(a => string.Equals(a, exePath, StringComparison.OrdinalIgnoreCase)
            || (a.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) && a.EndsWith(tail, StringComparison.OrdinalIgnoreCase)));
    }
    public bool IsHidden(string path) => HiddenDevices.Any(d => string.Equals(d, path, StringComparison.OrdinalIgnoreCase));
}

/// <summary>What this program changed in HidHide, kept on disk so everything can be undone exactly (even after a crash).</summary>
public sealed record HidHideOwned(string AppPath, List<string> Devices, bool AppWasRegistered, bool CloakWasOn, bool InvWasOn,
    List<string> RestartTargets, DateTime CreatedUtc)
{
    public static HidHideOwned? Load(string path)
    {
        try { return File.Exists(path) ? Json.Deserialize<HidHideOwned>(File.ReadAllText(path)) : null; } catch { return null; }
    }
    public void Save(string path)
    {
        AtomicFile.WriteAllText(path, Json.Serialize(this));
    }
}

public static class HidHideModel
{
    static readonly Regex UsbId = new(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex BtId = new(@"VID&[0-9A-F]{4}([0-9A-F]{4})_PID&([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<HhContainer> ParseInventory(string output)
    {
        int a = output.IndexOf('['), b = output.LastIndexOf(']');
        if (a < 0 || b <= a) return [];
        using var doc = JsonDocument.Parse(output[a..(b + 1)], new JsonDocumentOptions { AllowTrailingCommas = true });
        var list = new List<HhContainer>();
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            var devices = new List<HhDevice>();
            if (c.TryGetProperty("devices", out var devs) && devs.ValueKind == JsonValueKind.Array)
                foreach (var d in devs.EnumerateArray())
                    devices.Add(new HhDevice(Bool(d, "present"), Bool(d, "gamingDevice"), Str(d, "symbolicLink"), Str(d, "vendor"), Str(d, "product"),
                        Str(d, "serialNumber"), Str(d, "usage"), Str(d, "description"), Str(d, "deviceInstancePath"), Str(d, "xusbDeviceInstancePath"),
                        Str(d, "baseContainerDeviceInstancePath"), Int(d, "baseContainerDeviceCount")));
            list.Add(new HhContainer(c.TryGetProperty("friendlyName", out var fn) ? fn.GetString() ?? "" : "", devices));
        }
        return list;
    }
    static string Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static bool Bool(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind is JsonValueKind.True;
    static int Int(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;

    public static (ushort Vid, ushort Pid)? ExtractIds(string path)
    {
        var m = UsbId.Match(path);
        if (m.Success) return (Convert.ToUInt16(m.Groups[1].Value, 16), Convert.ToUInt16(m.Groups[2].Value, 16));
        m = BtId.Match(path);
        if (m.Success) return (Convert.ToUInt16(m.Groups[1].Value, 16), Convert.ToUInt16(m.Groups[2].Value, 16));
        return null;
    }

    /// <summary>True for devices created by HIDMaestro (our own virtual pad) or other software-enumerated nodes. These must never be hidden.</summary>
    public static bool IsVirtual(HhDevice d) =>
        new[] { d.InstancePath, d.ContainerPath, d.XusbPath, d.SymbolicLink }.Any(p =>
            p.Contains("HIDMAESTRO", StringComparison.OrdinalIgnoreCase) || p.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase));

    static bool Matches(HhContainer c, HhDevice d, PadSignature pad)
    {
        if (!d.Present || IsVirtual(d)) return false;
        if (pad.Vid != 0)
        {
            foreach (var p in new[] { d.InstancePath, d.ContainerPath, d.XusbPath })
                if (ExtractIds(p) is { } ids && ids.Vid == pad.Vid && ids.Pid == pad.Pid) return true;
            return false;
        }
        if (string.IsNullOrWhiteSpace(pad.Name)) return false;
        return c.FriendlyName.Contains(pad.Name, StringComparison.OrdinalIgnoreCase)
            || d.Product.Contains(pad.Name, StringComparison.OrdinalIgnoreCase)
            || d.Description.Contains(pad.Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Paths to hide so games no longer see the physical pad. Standard = HID + XUSB nodes; Enhanced adds the USB parent container
    /// (the documented workaround for XInput pads that bypass the HID cloak).</summary>
    public static HidePlan Plan(IReadOnlyList<HhContainer> inventory, PadSignature pad, HideLevel level)
    {
        var entries = new List<HidePlanEntry>(); var restart = new List<string>(); int matched = 0;
        void Add(string path, string why, string container)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (entries.Any(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase))) return;
            entries.Add(new(path, why, container));
        }
        foreach (var c in inventory)
            foreach (var d in c.Devices)
            {
                if (!Matches(c, d, pad)) continue;
                matched++;
                Add(d.InstancePath, "HID", c.FriendlyName);
                Add(d.XusbPath, "XUSB", c.FriendlyName);
                if (level == HideLevel.Enhanced) Add(d.ContainerPath, "USB", c.FriendlyName);
                // Restart the child nodes (light); restarting the USB parent makes Windows ask for a reboot on composite pads, so only Enhanced does it.
                foreach (var t in new[] { d.InstancePath, d.XusbPath, level == HideLevel.Enhanced ? d.ContainerPath : null })
                    if (!string.IsNullOrWhiteSpace(t) && !restart.Contains(t, StringComparer.OrdinalIgnoreCase)) restart.Add(t!);
            }
        return new(entries, restart, matched);
    }

    static readonly string[] OwnExeNames = ["ProInput.exe", "RLInputLab.exe"];
    static readonly string[] HidHideToolNames = ["HidHideCLI.exe", "HidHideClient.exe"];

    static string ExeName(string a) { int i = a.LastIndexOfAny(['\\', '/']); return i >= 0 ? a[(i + 1)..] : a; }

    /// <summary>Applications other than ProInput and HidHide's own tools that HidHide lets see hidden pads. Each one sees the REAL pad next to the virtual one:
    /// a game listed there (often added for DS4Windows) gets two pads, and Steam listed there re-creates the real pad for games through Steam Input.</summary>
    public static List<string> OtherAllowedApps(HidHideState st) =>
        [.. st.Apps.Where(a => !OwnExeNames.Concat(HidHideToolNames).Any(n => string.Equals(ExeName(a), n, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>File names of those applications, for a short message.</summary>
    public static string AppNames(IEnumerable<string> apps) => string.Join(", ", apps.Select(ExeName).Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>Other copies of this program still allowed to see hidden devices: entries left by earlier versions or other build folders
    /// (ProInput.exe, or RLInputLab.exe for the oldest builds) at a path that is not the running one. Any other application is the user's and is never touched.</summary>
    public static List<string> StaleOwnApps(HidHideState before, string appPath)
    {
        var current = new HidHideState(false, false, [appPath], []);
        string Name(string a) { int i = a.LastIndexOfAny(['\\', '/']); return i >= 0 ? a[(i + 1)..] : a; }
        return [.. before.Apps.Where(a => OwnExeNames.Any(n => string.Equals(Name(a), n, StringComparison.OrdinalIgnoreCase))
            && !string.Equals(a, appPath, StringComparison.OrdinalIgnoreCase) && !SameApp(a, appPath))];
    }

    /// <summary>The CLI may list a path in DOS device form (\Device\HarddiskVolumeN\...): same comparison as HidHideState.IsAppRegistered.</summary>
    static bool SameApp(string listed, string exePath)
    {
        string tail = exePath.Length > 2 && exePath[1] == ':' ? exePath[2..] : exePath;
        return listed.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) && listed.EndsWith(tail, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Script piped to HidHideCLI. Adds this program and the devices, and removes the entries left by older copies of this program (StaleOwnApps);
    /// everything else in the user's lists is kept.</summary>
    public static (string Script, HidHideOwned Owned) BuildApply(HidHideState before, string appPath, HidePlan plan)
    {
        var lines = new List<string>();
        if (before.InvOn) lines.Add("--inv-off");
        foreach (var stale in StaleOwnApps(before, appPath)) lines.Add($"--app-unreg \"{stale}\"");
        lines.Add($"--app-reg \"{appPath}\"");
        var owned = new List<string>();
        foreach (var e in plan.Entries)
        {
            lines.Add($"--dev-hide \"{e.Path}\"");
            if (!before.IsHidden(e.Path)) owned.Add(e.Path);
        }
        lines.Add("--cloak-on");
        return (string.Join("\r\n", lines) + "\r\n",
            new HidHideOwned(appPath, owned, before.IsAppRegistered(appPath), before.CloakOn, before.InvOn, [.. plan.RestartTargets], DateTime.UtcNow));
    }

    /// <summary>True when HidHide hides something that this program did not add (the user's own entries, DS4Windows, another tool, or a device that was
    /// already hidden before): the cloak is global, so switching it off would also reveal those.</summary>
    public static bool HasForeignHides(HidHideState current, HidHideOwned owned) =>
        current.HiddenDevices.Any(d => !owned.Devices.Contains(d, StringComparer.OrdinalIgnoreCase));

    /// <summary>Script that undoes what BuildApply added, decided from the CURRENT state, not from the state at the time of the apply:
    /// only our own device entries are unhidden (and only if still hidden), our app entry is removed only if we added it, the global cloak
    /// is switched off only when nothing foreign is hidden, and a setting somebody changed during the session is left alone.</summary>
    public static HidHideRestorePlan BuildRestore(HidHideOwned owned, HidHideState current)
    {
        var lines = new List<string>(); var notes = new List<string>();
        foreach (var d in owned.Devices) if (current.IsHidden(d)) lines.Add($"--dev-unhide \"{d}\"");
        if (!owned.AppWasRegistered && current.IsAppRegistered(owned.AppPath)) lines.Add($"--app-unreg \"{owned.AppPath}\"");
        bool foreign = HasForeignHides(current, owned);
        if (!owned.CloakWasOn && current.CloakOn)
        {
            if (foreign) notes.Add("cloak-left-on");          // switching it off would reveal devices hidden by someone else
            else lines.Add("--cloak-off");
        }
        if (owned.InvWasOn && !current.InvOn) lines.Add("--inv-on");     // we turned inverse mode off to apply; put it back
        return new(lines.Count == 0 ? "" : string.Join("\r\n", lines) + "\r\n", notes);
    }

    /// <summary>What is still wrong after a restore, read from the real state: empty = fully restored. Nothing is reported as restored on faith.</summary>
    public static List<string> VerifyRestore(HidHideState after, HidHideOwned owned)
    {
        var problems = new List<string>();
        foreach (var d in owned.Devices) if (after.IsHidden(d)) problems.Add("still hidden: " + d);
        if (!owned.AppWasRegistered && after.IsAppRegistered(owned.AppPath)) problems.Add("application still registered");
        if (!owned.CloakWasOn && after.CloakOn && !HasForeignHides(after, owned)) problems.Add("cloak still on");
        return problems;
    }
}

public sealed record HidHideRestorePlan(string Script, List<string> Notes);
public sealed record HidHideRestoreResult(bool Complete, bool Changed, List<string> Notes);

/// <summary>What a process that is NOT on the allow-list (a game) can see.</summary>
public sealed record ProbeXInput(int Slot, uint Packet);
public sealed record ProbeJoystick(int Id, string Name, ushort Vid, ushort Pid);
public sealed record ProbeResult(IReadOnlyList<ProbeXInput> XInput, IReadOnlyList<ProbeJoystick> Joysticks, IReadOnlyList<ProbeRaw>? Raw = null)
{
    public static ProbeResult Parse(string json)
    {
        int a = json.IndexOf('{'), b = json.LastIndexOf('}');
        if (a < 0 || b <= a) throw new InvalidDataException("No JSON in probe output");
        using var doc = JsonDocument.Parse(json[a..(b + 1)]);
        var x = new List<ProbeXInput>(); var j = new List<ProbeJoystick>();
        if (doc.RootElement.TryGetProperty("xinput", out var xs) && xs.ValueKind == JsonValueKind.Array)
            foreach (var e in xs.EnumerateArray()) x.Add(new(e.GetProperty("slot").GetInt32(), e.GetProperty("packet").GetUInt32()));
        if (doc.RootElement.TryGetProperty("joysticks", out var js) && js.ValueKind == JsonValueKind.Array)
            foreach (var e in js.EnumerateArray())
                j.Add(new(e.GetProperty("id").GetInt32(), e.GetProperty("name").GetString() ?? "", (ushort)e.GetProperty("vid").GetInt32(), (ushort)e.GetProperty("pid").GetInt32()));
        List<ProbeRaw>? raw = null; if (doc.RootElement.TryGetProperty("raw", out var rs) && rs.ValueKind == JsonValueKind.Array) { raw = []; foreach (var e in rs.EnumerateArray()) raw.Add(new(e.GetProperty("name").GetString() ?? "", e.GetProperty("count").GetInt32())); }
        return new(x, j, raw);
    }
}

/// <summary>A game controller in the list of Raw Input, and how many of its messages another program received in half a second.</summary>
public sealed record ProbeRaw(string Name, int Count);

/// <summary>Unknown = the check could not be carried out (error, time-out, no data): never shown as a success.</summary>
public enum VisibilityVerdict { Ok, StillVisible, VirtualMissing, Unknown, Leftover }

public static class VisibilityCheck
{
    public const ushort VirtVid = 0x045E, VirtPid = 0x028E;

    /// <summary>Does the real pad still reach other programs through Raw Input? HidHide has no hold on it (its own FAQ says so). Null when it cannot be told: no answer, or a virtual pad with the same numbers.</summary>
    public static bool? RawSees(ProbeResult? r, PadSignature pad, VirtualPadInfo? virt = null)
    {
        virt ??= VirtualPads.Xbox360; if (r?.Raw is not { } raw || pad.Vid == 0 || pad.Vid == virt.Vid && pad.Pid == virt.Pid) return null;
        return raw.Any(x => x.Count > 0 && x.Name.Contains($"VID_{pad.Vid:X4}&PID_{pad.Pid:X4}", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Ok = a single controller is visible. The physical pad is visible if it shows up in XInput slots beyond the virtual one
    /// or in the legacy joystick list with its own VID/PID. A PlayStation virtual pad is no XInput device: it must show up in the joystick list instead,
    /// once, and when the real pad has the same VID/PID (a DualShock 4 behind a virtual DualShock 4) that one entry is the virtual pad, not a leak.</summary>
    /// <param name="ghosts">Virtual pads left by an earlier run: games see them too, and they can carry the real pad's identity. They are taken off the count first, so the real pad is not accused.</param>
    public static VisibilityVerdict Evaluate(ProbeResult? r, PadSignature pad, VirtualPadInfo? virt = null, IReadOnlyCollection<VirtualNode>? ghosts = null)
    {
        if (r is null) return VisibilityVerdict.Unknown;
        virt ??= VirtualPads.Xbox360;
        int Seen(ushort vid, ushort pid) => Math.Max(0, r.Joysticks.Count(j => j.Vid == vid && j.Pid == pid) - (ghosts?.Count(g => g.Vid == vid && g.Pid == pid) ?? 0));
        bool left = ghosts is { Count: > 0 }; int xin = r.XInput.Count, padJoy = Seen(pad.Vid, pad.Pid), virtJoy = Seen(virt.Vid, virt.Pid);
        bool sameIdentity = pad.Vid == virt.Vid && pad.Pid == virt.Pid;
        if (virt.XInput)
        {
            if (xin == 0) return VisibilityVerdict.VirtualMissing;
            if (xin > 1 && !left) return VisibilityVerdict.StillVisible;
        }
        else
        {
            if (virtJoy == 0 && !left) return VisibilityVerdict.VirtualMissing;
            if (xin > 0 && !sameIdentity && pad.Vid == VirtVid) return VisibilityVerdict.StillVisible;      // a real Xbox pad (XInput) behind a PlayStation virtual pad
        }
        if (sameIdentity ? padJoy > 1 : padJoy > 0) return VisibilityVerdict.StillVisible;
        // more copies of the virtual pad than the one that runs, although only one answers as an Xbox pad: older ones too
        return left || virt.XInput && !sameIdentity && virtJoy > 1 ? VisibilityVerdict.Leftover : VisibilityVerdict.Ok;
    }
}
