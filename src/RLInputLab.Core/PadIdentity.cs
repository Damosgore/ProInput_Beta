namespace RLInputLab;

/// <summary>Which USB identity to hide. SDL sometimes reports a pad read through XInput as the generic "Xbox One Controller" 045E:02FF when it cannot get the
/// real VID/PID; no device of the pad carries that identity, so nothing would be hidden and the real pad would stay visible next to the virtual one.
/// XInput itself can give the real VID/PID of a slot (XInputGetCapabilitiesEx), which is then used instead.</summary>
public static class PadIdentity
{
    public const ushort GenericVid = 0x045E, GenericPid = 0x02FF;
    public static bool IsGenericXInput(PadSignature s) => s.Vid == GenericVid && s.Pid == GenericPid;

    /// <summary>The identity XInput reports for the slot, when it is usable: not empty, not the generic one again, not ProInput's own virtual Xbox 360 pad.</summary>
    public static PadSignature? FromXInput(PadSignature sdl, ushort vid, ushort pid)
    {
        if (vid == 0 || pid == 0) return null;
        if (vid == GenericVid && pid == GenericPid) return null;
        if (vid == VirtualPads.Xbox360.Vid && pid == VirtualPads.Xbox360.Pid) return null;
        return new PadSignature(vid, pid, sdl.Name);
    }

    /// <summary>pnputil's exit code when the device is not connected: expected for devices of a pad that was hidden in an earlier session and is unplugged now.</summary>
    public const int NotConnectedExit = 1167;
}
