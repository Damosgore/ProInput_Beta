namespace ProInput;

/// <summary>What a button of the pad does instead of its own work.</summary>
public enum RemapKind { Same, Nothing, Pad, Key, Mouse }

/// <summary>Pad: 0..14 = the usual SDL indexes, 15 = LT, 16 = RT (see PadButtons), 20 = click of the touchpad. Key: the virtual-key code of Windows. Mouse: see <see cref="Remap.MouseButtons"/>.</summary>
public readonly record struct RemapTarget(RemapKind Kind, int Code = 0)
{
    public bool Valid => Kind switch { RemapKind.Same or RemapKind.Nothing => true, RemapKind.Pad => Code is >= 0 and < PadButtons.Outputs or ExtraButtonMap.TouchpadBit, RemapKind.Key => Code is > 7 and < 255, RemapKind.Mouse => Code is >= 0 and < Remap.MouseButtons, _ => false };
    /// <summary>Goes to Windows, not to the virtual pad.</summary>
    public bool Outside => Kind is RemapKind.Key or RemapKind.Mouse;
}

/// <summary>One line of the page, as saved: this button of the pad (SDL index, 26 / 27 = LT / RT) does that.</summary>
public sealed record RemapEntry(int Button, RemapKind Kind, int Code = 0);

/// <summary>The usual buttons of the pad sent as another one, as a key or as a mouse button. One press stays one press: nothing is repeated or timed.</summary>
public sealed record RemapSettings
{
    public bool Enabled { get; init; }
    public List<RemapEntry>? Items { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<RemapEntry> List => Items ?? [];
    public RemapTarget Of(int button) => List.FirstOrDefault(e => e != null && e.Button == button) is { } e && new RemapTarget(e.Kind, e.Code) is { Valid: true } t ? t : default;
    public RemapSettings With(int button, RemapTarget t) => this with { Items = [.. List.Where(e => e != null && e.Button != button), .. t.Kind == RemapKind.Same ? [] : new[] { new RemapEntry(button, t.Kind, t.Code) }] };

    public RemapConfig ToConfig()
    {
        if (!Enabled) return RemapConfig.Off; var all = Enumerable.Range(0, Remap.Sources).Select(i => Remap.IsSource(i) ? Of(i) : default).ToArray();
        // sent to itself = not changed: a trigger keeps its travel
        for (int i = 0; i < all.Length; i++) if (all[i].Kind == RemapKind.Pad && (all[i].Code == i && i < 15 || i == PadButtons.LeftTrigger && all[i].Code == PadButtons.OutLT || i == PadButtons.RightTrigger && all[i].Code == PadButtons.OutRT)) all[i] = default;
        return all.All(t => t.Kind == RemapKind.Same) ? RemapConfig.Off : new(all);
    }
}

public static class Remap
{
    /// <summary>What a pressed button of the pad stands for as a target; null when the virtual pad does not have it.</summary>
    public static RemapTarget? TargetOf(int source) => source switch { >= 0 and < 15 => new(RemapKind.Pad, source), PadButtons.LeftTrigger => new(RemapKind.Pad, PadButtons.OutLT), PadButtons.RightTrigger => new(RemapKind.Pad, PadButtons.OutRT), ExtraButtonMap.TouchpadBit => new(RemapKind.Pad, ExtraButtonMap.TouchpadBit), _ => null };
    /// <summary>The buttons that can be changed: the usual ones and the triggers.</summary>
    public static bool IsSource(int i) => i is >= 0 and < 15 or PadButtons.LeftTrigger or PadButtons.RightTrigger;
    /// <summary>One place per button, as SDL numbers them, then LT and RT.</summary>
    public const int Sources = PadButtons.Count;
    /// <summary>Left, right, middle, back, forward, wheel up, wheel down.</summary>
    public const int MouseButtons = 7, WheelUp = 5, WheelDown = 6;

    /// <summary>Keys that have a twin on the numeric pad or on the other side: Windows must be told which of the two.</summary>
    public static bool Extended(int vk) => vk is >= 0x21 and <= 0x28 or 0x2D or 0x2E or >= 0x5B and <= 0x5D or 0x6F or 0x90 or 0xA3 or 0xA5;

    /// <summary>The keys offered in the list, most used first; any other one can be learnt by pressing it.</summary>
    public static readonly int[] Keys = [0x20, 0x0D, 0x1B, 0x09, 0x08, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x14, 0x26, 0x28, 0x25, 0x27, .. Enumerable.Range(0x41, 26), .. Enumerable.Range(0x30, 10), .. Enumerable.Range(0x70, 24), 0x2D, 0x2E, 0x24, 0x23, 0x21, 0x22,
        .. Enumerable.Range(0x60, 10), 0x6A, 0x6B, 0x6D, 0x6E, 0x6F, 0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0, 0xDB, 0xDC, 0xDD, 0xDE, 0xDF, 0xE2, 0x2C, 0x5B, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB3];
}

/// <summary>The changes ready to use by the input thread: one target per button. Never changed, replaced as a whole.</summary>
public sealed class RemapConfig
{
    public static readonly RemapConfig Off = new([]);
    readonly RemapTarget[] to; readonly uint taken, held; readonly uint[] pad; readonly int left = -1, right = -1;      // left, right: the trigger that LT and RT move, with their travel

    public RemapConfig(RemapTarget[] targets)
    {
        to = targets; pad = new uint[to.Length];
        for (int i = 0; i < to.Length; i++)
        {
            if (to[i].Kind == RemapKind.Same) continue; taken |= 1u << i;
            if (i >= PadButtons.LeftTrigger && to[i] is { Kind: RemapKind.Pad, Code: PadButtons.OutLT or PadButtons.OutRT }) { if (i == PadButtons.LeftTrigger) left = to[i].Code; else right = to[i].Code; continue; }
            held |= 1u << i; if (to[i].Kind == RemapKind.Pad) pad[i] = 1u << to[i].Code; if (to[i].Outside) Outside |= 1u << i;
        }
    }

    public bool Active => taken != 0;
    /// <summary>The buttons that press a key or a mouse button.</summary>
    public uint Outside { get; }
    public RemapTarget this[int source] => source < to.Length ? to[source] : default;

    /// <summary>Takes the changed buttons out of what was read. Returns those that are held, one bit per button. A trigger sent to a trigger keeps its travel; elsewhere it counts as pressed from half way
    /// (<paramref name="pulled"/> remembers it between calls).</summary>
    public uint Take(ref uint buttons, ref double lt, ref double rt, ref uint pulled)
    {
        if (taken == 0) return 0; pulled = PadButtons.Pulled(lt, 1, pulled) | PadButtons.Pulled(rt, 2, pulled); uint all = buttons & AllButtons | (pulled & 1) << PadButtons.LeftTrigger | (pulled >> 1) << PadButtons.RightTrigger;
        buttons &= ~(taken & AllButtons); double l = lt, r = rt; if ((taken & 1u << PadButtons.LeftTrigger) != 0) lt = 0; if ((taken & 1u << PadButtons.RightTrigger) != 0) rt = 0;
        if (left == PadButtons.OutLT || right == PadButtons.OutLT) lt = Math.Max(lt, Math.Max(left == PadButtons.OutLT ? l : 0, right == PadButtons.OutLT ? r : 0));
        if (left == PadButtons.OutRT || right == PadButtons.OutRT) rt = Math.Max(rt, Math.Max(left == PadButtons.OutRT ? l : 0, right == PadButtons.OutRT ? r : 0));
        return all & held;
    }
    const uint AllButtons = (1u << PadButtons.LeftTrigger) - 1;

    /// <summary>What the held buttons press on the virtual pad: usual buttons and touchpad as in State.Buttons, and bits 15 and 16 = LT and RT fully pulled.</summary>
    public uint Pressed(uint sources) { uint b = 0; for (uint s = sources; s != 0; s &= s - 1) { int i = System.Numerics.BitOperations.TrailingZeroCount(s); if (i < pad.Length) b |= pad[i]; } return b; }
}

/// <summary>Which keys and mouse buttons go down and up when the held buttons of the pad change. A key pressed by two buttons goes up with the last one, and always goes up as it went down, even if the settings changed meanwhile.</summary>
public sealed class RemapKeys
{
    readonly RemapTarget[] down = new RemapTarget[Remap.Sources]; uint before;
    /// <summary>The buttons of the pad whose key is down.</summary>
    public uint Held => before;

    /// <summary>Released first, then pressed.</summary>
    public void Update(uint sources, RemapConfig config, Action<RemapTarget, bool> send)
    {
        sources &= config.Outside; uint gone = before & ~sources, fresh = sources & ~before;
        for (uint s = before & sources; s != 0; s &= s - 1) { int i = System.Numerics.BitOperations.TrailingZeroCount(s); if (config[i] != down[i]) { gone |= 1u << i; fresh |= 1u << i; } }      // held while its target changed
        for (uint s = gone; s != 0; s &= s - 1) { int i = System.Numerics.BitOperations.TrailingZeroCount(s); var t = down[i]; down[i] = default; if (Array.IndexOf(down, t) < 0) send(t, false); }
        for (uint s = fresh; s != 0; s &= s - 1) { int i = System.Numerics.BitOperations.TrailingZeroCount(s); var t = config[i]; bool first = Array.IndexOf(down, t) < 0; down[i] = t; if (first) send(t, true); }
        before = sources;
    }
}
