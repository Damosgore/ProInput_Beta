namespace ProInput;

/// <summary>A button that loads a profile while the modifier is held. Button: SDL gamepad index (11..14 = the D-pad). Profile: "preset:id" or "user:name".</summary>
public sealed record ProfileShortcut(int Button, string Profile);
/// <summary>A game (file name of its program) and the profile it gets.</summary>
public sealed record GameProfile(string Exe, string Profile);

/// <summary>Changing profile without the window: from the pad, or with the game.</summary>
public sealed record SwitchSettings
{
    public int Modifier { get; init; } = 4;      // Select / View / Share
    public List<ProfileShortcut> Shortcuts { get; init; } = [];
    public bool Rumble { get; init; } = true;
    /// <summary>The button of each line, in order: the line is the number of the profile, felt as that many vibrations.</summary>
    public List<int> Lines { get; init; } = [];
    static readonly int[] Usual4 = [11, 12, 13, 14];
    /// <summary>The four lines, whatever was saved: every shortcut has one, no button is there twice.</summary>
    public int[] Rows()
    {
        var used = (Shortcuts ?? []).Select(s => s.Button).ToList(); int[] rows = Lines is { Count: 4 } l && l.Distinct().Count() == 4 && l.All(b => b is >= 0 and <= 14) ? [.. l] : [.. Usual4];
        foreach (int b in used.Where(b => !rows.Contains(b)).Take(4)) { int free = Array.FindIndex(rows, r => !used.Contains(r)); if (free >= 0) rows[free] = b; }
        return rows;
    }
    /// <summary>1 to 4, 0 = no shortcut leads to this profile.</summary>
    public int NumberOf(string profile) => (Shortcuts ?? []).FirstOrDefault(s => string.Equals(s.Profile, profile, StringComparison.OrdinalIgnoreCase)) is { } k ? Array.IndexOf(Rows(), k.Button) + 1 : 0;
    public bool Games { get; init; } = false;
    public List<GameProfile> GameList { get; init; } = [];
    /// <summary>The game that changed the profile and the usual profile to go back to, kept so that closing ProInput meanwhile loses nothing.</summary>
    public string Game { get; init; } = "";
    public string Usual { get; init; } = "";
    public bool Equals(SwitchSettings? o) => o is not null && Modifier == o.Modifier && Rumble == o.Rumble && Games == o.Games && Game == o.Game && Usual == o.Usual
        && (Lines ?? []).SequenceEqual(o.Lines ?? []) && (Shortcuts ?? []).SequenceEqual(o.Shortcuts ?? []) && (GameList ?? []).SequenceEqual(o.GameList ?? []);
    public override int GetHashCode() => HashCode.Combine(Modifier, Rumble, Games, Game, Usual, Shortcuts?.Count, GameList?.Count);
    public SwitchSettings WithShortcut(int button, string profile) => this with { Shortcuts = [.. (Shortcuts ?? []).Where(s => s.Button != button && s.Profile != profile), .. profile == "" ? Array.Empty<ProfileShortcut>() : [new(button, profile)]] };
    public SwitchSettings WithGame(string exe, string profile) => this with { GameList = [.. (GameList ?? []).Where(g => !g.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)), .. profile == "" ? Array.Empty<GameProfile>() : [new(exe, profile)]] };
}

/// <summary>What the input thread needs of the shortcuts: masks only.</summary>
public sealed class ShortcutMap
{
    public readonly uint Modifier, Buttons; readonly string[] profiles = new string[32];
    public static readonly ShortcutMap Empty = new(new() { Shortcuts = [] });
    public ShortcutMap(SwitchSettings s)
    {
        if (s.Modifier is < 0 or > 14) return;
        foreach (var k in s.Shortcuts ?? []) if (k.Button is >= 0 and <= 14 && k.Button != s.Modifier && !string.IsNullOrEmpty(k.Profile)) { Buttons |= 1u << k.Button; profiles[k.Button] = k.Profile; }
        if (Buttons != 0) Modifier = 1u << s.Modifier;
    }
    public string Profile(int button) => profiles[button] ?? "";
}

/// <summary>Watches the buttons on the input thread. The modifier always goes to the game, at once. Only a button of a shortcut pressed while the modifier is held is kept from the game,
/// until it is released. Nothing is delayed.</summary>
public struct ShortcutGate
{
    uint previous, hidden;
    /// <summary>Returns the buttons to send; <paramref name="hit"/> = the button of the shortcut just pressed, or -1.</summary>
    public uint Feed(uint buttons, ShortcutMap map, out int hit)
    {
        hit = -1; uint pressed = buttons & ~previous; previous = buttons; hidden &= buttons;
        if (map.Buttons == 0 && hidden == 0) return buttons;
        // both within the same reading counts too
        if ((buttons & map.Modifier) != 0 && (pressed & map.Buttons) is var now and not 0) { hidden |= now; hit = System.Numerics.BitOperations.TrailingZeroCount(now); }
        return buttons & ~hidden;
    }
}

/// <summary>Which profile goes with the program in front. Looked at about once a second; knows nothing of Windows.</summary>
public sealed class GameWatch(string game, string usual)
{
    /// <summary>The game that chose the profile, "" = none; and the profile in use before it.</summary>
    public string Game { get; private set; } = game; public string Usual { get; private set; } = usual;

    /// <summary>Returns the profile to load now, or null. Leaving the game for another window changes nothing; a profile chosen by hand meanwhile stays until the game closes.</summary>
    /// <param name="running">Is the current game still running?</param>
    public string? Step(IEnumerable<GameProfile> rules, string? front, bool running, string active)
    {
        string? load = null;
        if (Game != "" && !running) { load = Usual; Game = Usual = ""; }
        if (string.IsNullOrEmpty(front) || rules.FirstOrDefault(r => r.Exe.Equals(front, StringComparison.OrdinalIgnoreCase)) is not { } rule || Game.Equals(rule.Exe, StringComparison.OrdinalIgnoreCase)) return load;
        if (Game == "") Usual = load ?? active;
        Game = rule.Exe; return rule.Profile;
    }
    /// <summary>The option was switched off: the usual profile, if a game had changed it.</summary>
    public string? Stop() { string? back = Game != "" ? Usual : null; Game = Usual = ""; return back; }
}
