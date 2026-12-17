namespace RLInputLab;

/// <summary>Which pad the games see. Xbox 360 is what ProInput always did (XInput, Xbox button prompts). The PlayStation ones present a DualShock 4 or a DualSense,
/// so a game that supports them natively (Rocket League supports the DualShock 4) shows PlayStation prompts. They are plain HID pads: no XInput, so a game that
/// only speaks XInput would not see them, and Steam Input has to be off for the game, or it turns them back into an Xbox pad.</summary>
public enum VirtualPadKind { Xbox360, DualShock4, DualSense }

/// <summary>What one virtual pad type is: the HIDMaestro profile, its USB identity, and what it can carry.</summary>
public sealed record VirtualPadInfo(VirtualPadKind Kind, string Id, string ProfileId, ushort Vid, ushort Pid, bool XInput, bool HasTouchpad, int TouchW, int TouchH, uint NativeExtras)
{
    public PadSignature Signature => new(Vid, Pid, "");
}

public static class VirtualPads
{
    public static readonly VirtualPadInfo Xbox360 = new(VirtualPadKind.Xbox360, "xbox360", "xbox-360-wired", 0x045E, 0x028E, true, false, 0, 0, 0);
    // 1920 x 942 on a DualShock 4, 1920 x 1080 on a DualSense
    public static readonly VirtualPadInfo DualShock4 = new(VirtualPadKind.DualShock4, "ds4", "dualshock-4-v2", 0x054C, 0x09CC, false, true, 1920, 942, ExtraButtonMap.Touchpad);
    public static readonly VirtualPadInfo DualSense = new(VirtualPadKind.DualSense, "dualsense", "dualsense", 0x054C, 0x0CE6, false, true, 1920, 1080, ExtraButtonMap.Touchpad | ExtraButtonMap.Misc1);

    public static IReadOnlyList<VirtualPadInfo> All { get; } = [Xbox360, DualShock4, DualSense];

    /// <summary>The setting value → the pad type; anything unknown means Xbox 360 (the safe default).</summary>
    public static VirtualPadInfo Parse(string? id) => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Xbox360;

    /// <summary>Output bytes of a PlayStation rumble report → (low-frequency, high-frequency) motor strengths for the source, or null when the report does not drive the motors
    /// (a lightbar-only report must not cut a vibration in progress). DualShock 4: report 0x05, flag byte bit 0 enables the motors. DualSense: report 0x02, same flag.</summary>
    public static (byte Low, byte High)? DecodeRumble(int validFlag0, int leftMotor, int rightMotor)
        => (validFlag0 & 0x01) == 0 ? null : ((byte)Math.Clamp(leftMotor, 0, 255), (byte)Math.Clamp(rightMotor, 0, 255));
}

/// <summary>The buttons beyond the usual 15 that an SDL gamepad reports: the DualSense Edge paddles and Fn keys, the mute button, the touchpad click. Each one can be
/// sent to any of the usual buttons instead (the Xbox pad and the DualShock 4 have no paddles); a source left on "default" is passed on as it is when the virtual pad has the
/// button (touchpad click on a PlayStation pad), and dropped otherwise.</summary>
public sealed record ExtraButtons(int LeftBack = -1, int RightBack = -1, int LeftFn = -1, int RightFn = -1, int Touchpad = -1)
{
    public static readonly ExtraButtons None = new();
    /// <summary>-1 = default, 0..14 = the usual SDL button indexes (A B X Y Back Guide Start L3 R3 LB RB Up Down Left Right).</summary>
    public bool Valid => new[] { LeftBack, RightBack, LeftFn, RightFn, Touchpad }.All(t => t is >= -1 and <= 14);
    public bool Any => LeftBack >= 0 || RightBack >= 0 || LeftFn >= 0 || RightFn >= 0 || Touchpad >= 0;
}

public static class ExtraButtonMap
{
    /// <summary>Bit positions in State.Buttons (the SDL gamepad button index).</summary>
    public const int Misc1Bit = 15, RightBackBit = 16, LeftBackBit = 17, RightFnBit = 18, LeftFnBit = 19, TouchpadBit = 20;
    public const uint Misc1 = 1u << Misc1Bit, RightBack = 1u << RightBackBit, LeftBack = 1u << LeftBackBit, RightFn = 1u << RightFnBit, LeftFn = 1u << LeftFnBit, Touchpad = 1u << TouchpadBit;
    public const uint AllExtras = Misc1 | RightBack | LeftBack | RightFn | LeftFn | Touchpad;
    public const uint Usual = (1u << 15) - 1;

    /// <summary>Applies the mapping: a mapped source sets its target button and disappears; the extras the virtual pad carries natively (<paramref name="native"/>) are kept, the others are dropped.</summary>
    public static uint Apply(uint buttons, ExtraButtons m, uint native)
    {
        if ((buttons & AllExtras) == 0) return buttons;
        uint result = buttons & Usual;
        void Map(uint bit, int target) { if ((buttons & bit) == 0) return; if (target >= 0) result |= 1u << target; else if ((native & bit) != 0) result |= bit; }
        Map(LeftBack, m.LeftBack); Map(RightBack, m.RightBack); Map(LeftFn, m.LeftFn); Map(RightFn, m.RightFn); Map(Touchpad, m.Touchpad);
        if ((buttons & Misc1) != 0 && (native & Misc1) != 0) result |= Misc1;
        return result;
    }
}
