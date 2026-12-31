namespace ProInput;

/// <summary>One virtual pad present in Windows: its name there, and what it presents (0:0 = not readable).</summary>
public sealed record VirtualNode(string Token, ushort Vid, ushort Pid)
{
    public override string ToString() => $"{Token}  {(Vid, Pid) switch { (0x045E, 0x028E) => "Xbox 360", (0x054C, 0x09CC) => "DualShock 4", (0x054C, 0x0CE6) => "DualSense", _ => $"{Vid:X4}:{Pid:X4}" }}";
}

/// <summary>Which Plug-and-Play nodes of a pad may be hidden and restarted, and how to read a node's state.
/// A restart rebuilds a node's driver stack so HidHide's filter applies. It is only safe on nodes that games read through (HID collections, the XInput
/// interface). Restarting other functions of the same pad (the audio of a DualSense or DualShock 4, the USB device itself) is pointless for hiding and,
/// when Windows holds them open, leaves them stopped until a reboot ("problem code 14"), which is how a pad could vanish after ProInput was stopped.</summary>
public static class DeviceRestart
{
    /// <summary>Device classes that games never read a pad through: never hidden, never restarted.</summary>
    static readonly string[] IgnoredClasses = ["MEDIA", "AudioEndpoint", "SoftwareComponent", "SoftwareDevice", "Bluetooth", "Image", "Camera", "Net", "Ports", "Biometric"];

    public static bool IgnoredClass(string? cls) => !string.IsNullOrWhiteSpace(cls) && IgnoredClasses.Any(c => string.Equals(c, cls.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The virtual pads among the devices present under ROOT and SWD: HIDMaestro gives every node of one pad the same name, HM_ and four or sixteen hexadecimal digits.
    /// <paramref name="hardwareIds"/> tells what a node presents (the PlayStation ones are only named HIDCLASS).</summary>
    public static List<VirtualNode> VirtualPads(IEnumerable<string> present, Func<string, IEnumerable<string>> hardwareIds)
    {
        var found = new SortedDictionary<string, (ushort Vid, ushort Pid)>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in present)
        {
            int cut = id.LastIndexOf('\\'); if (cut < 0) continue;
            var name = id[(cut + 1)..]; if (!name.StartsWith("HM_", StringComparison.OrdinalIgnoreCase) || name.Length is not (7 or 19) || !name[3..].All(Uri.IsHexDigit)) continue;
            var known = found.GetValueOrDefault(name); if (known.Vid == 0) foreach (var text in hardwareIds(id).Prepend(id)) if (Ids(text) is { } v) { known = v; break; }
            found[name] = known;
        }
        return [.. found.Select(f => new VirtualNode(f.Key, f.Value.Vid, f.Value.Pid))];
        static (ushort, ushort)? Ids(string text) => System.Text.RegularExpressions.Regex.Match(text, "VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? (Convert.ToUInt16(m.Groups[1].Value, 16), Convert.ToUInt16(m.Groups[2].Value, 16)) : null;
    }

    /// <summary>Nodes created by software (ProInput's own virtual pad under ROOT\…, HIDMaestro, software devices): never hidden, never restarted.</summary>
    public static bool IsSoftwareNode(string id) =>
        id.Contains("HIDMAESTRO", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase)
        || id.StartsWith(VirtualHid, StringComparison.OrdinalIgnoreCase);

    /// <summary>HID nodes of a virtual pad that is no Xbox pad (virtual DualShock 4, DualSense): Windows names them after their software parent ROOT\HIDCLASS\….
    /// A real pad's HID node is always named after its VID/PID or its Bluetooth service.</summary>
    public const string VirtualHid = @"HID\HIDCLASS\";

    /// <summary>Device instance id inside an interface path: \\?\HID#A#B#{guid} → HID\A\B. Null for any other path (XInput#0…).</summary>
    public static string? InstanceFromPath(string? path)
    {
        if (path == null || !path.StartsWith(@"\\?\", StringComparison.Ordinal)) return null;
        var parts = path[4..].Split('#');
        return parts.Length >= 3 && parts.Take(3).All(p => p.Length > 0) ? string.Join('\\', parts.Take(3)) : null;
    }

    /// <summary>True for the path of a virtual pad: it must never be offered, or opened by itself, as the real pad.</summary>
    public static bool IsVirtualPath(string? path) =>
        path != null && (path.Contains("HIDMAESTRO", StringComparison.OrdinalIgnoreCase) || (InstanceFromPath(path) is { } id && id.StartsWith(VirtualHid, StringComparison.OrdinalIgnoreCase)));

    /// <summary>True for an ancestor node that makes everything below it a virtual pad: ProInput's own virtual pad (ROOT\VID_xxxx&amp;PID_xxxx… for Xbox, ROOT\HIDCLASS\… for PlayStation, HIDMaestro)
    /// or a ViGEm bus. NOT any ROOT\ node: every real device of the PC also descends from one (ROOT\ACPI_HAL\0000, the machine itself).</summary>
    public static bool IsVirtualAncestor(string id) =>
        id.Contains("HIDMAESTRO", StringComparison.OrdinalIgnoreCase) || id.Contains("VIGEM", StringComparison.OrdinalIgnoreCase)
        || (id.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) && id.Contains("VID_", StringComparison.OrdinalIgnoreCase))
        || id.StartsWith(@"ROOT\HIDCLASS\", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a node whose restart is useful and safe: a HID collection (HID\…) or an interface of the USB pad (USB\…&amp;MI_xx, USB\…&amp;IG_xx).
    /// Never the USB device itself (Windows then asks for a reboot on composite pads), never a Bluetooth link, never a software node, never an ignored class.</summary>
    public static bool IsRestartable(string id, string? cls = null)
    {
        if (string.IsNullOrWhiteSpace(id) || IsSoftwareNode(id) || IgnoredClass(cls)) return false;
        if (id.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase)) return true;
        if (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase))
            return id.Contains("&MI_", StringComparison.OrdinalIgnoreCase) || id.Contains("&IG_", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    /// <summary>Restart targets kept, in order and without duplicates.</summary>
    public static List<string> Filter(IEnumerable<string> ids) =>
        [.. ids.Where(i => IsRestartable(i)).Distinct(StringComparer.OrdinalIgnoreCase)];

    // Device Manager problem codes that matter here (cfg.h)
    public const uint ProblemFailedStart = 10, ProblemNeedRestart = 14, ProblemDisabled = 22, ProblemWillBeRemoved = 21, ProblemHeldForEject = 47;

    /// <summary>A stopped node that ProInput can start again itself (held after a removal, or stuck in a failed start).</summary>
    public static bool Repairable(uint problem) => problem is ProblemHeldForEject or ProblemFailedStart or ProblemWillBeRemoved;

    /// <summary>A stopped node that only a replug or a reboot brings back.</summary>
    public static bool NeedsReplug(uint problem) => problem == ProblemNeedRestart;

    /// <summary>Windows has no driver for this part of the pad: there is nothing to start again, and waiting for it only wastes time.</summary>
    public static bool NoDriver(uint problem) => problem == 28;

    public static string Describe(uint problem) => problem switch
    {
        0 => "ok",
        ProblemFailedStart => "code 10 (failed to start)",
        ProblemNeedRestart => "code 14 (needs a restart)",
        ProblemWillBeRemoved => "code 21 (being removed)",
        ProblemDisabled => "code 22 (disabled)",
        ProblemHeldForEject => "code 47 (held after removal)",
        _ => "code " + problem,
    };
}

/// <summary>What happened to one node asked to restart.</summary>
public enum RestartOutcome { Restarted, Vetoed, Absent, Failed }

/// <summary>State of one Plug-and-Play node: present in the tree, started, its problem code (0 = none), and whether Windows waits for a PC restart
/// (or a replug) to finish an earlier operation on it — pnputil's exit 3010 leaves that mark, and any new restart then fails or stops the device.</summary>
public readonly record struct DevNodeState(bool Present, bool Started, uint Problem, bool PendingReboot = false)
{
    public bool HasProblem => Problem != 0;
    /// <summary>Only a replug (or a PC restart) brings it back to normal: never restart it, tell the user.</summary>
    public bool NeedsReplug => PendingReboot || DeviceRestart.NeedsReplug(Problem);
    public string Describe() => !Present ? "absent" : $"{(Started ? "started" : "stopped")}, {DeviceRestart.Describe(Problem)}{(PendingReboot ? ", waiting for a replug or PC restart" : "")}";
}
