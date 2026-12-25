using System.Runtime.InteropServices;
namespace ProInput;

/// <summary>Plug-and-Play nodes through the Configuration Manager (cfgmgr32): state, parents, and a restart that Windows may refuse without harm.
/// pnputil /restart-device is NOT used first any more: when something holds the device open it still stops it and leaves it waiting for a reboot
/// (exit 3010, problem code 14), so the pad disappears until the PC restarts. Here the removal is asked first; if anyone refuses ("veto"), nothing is
/// stopped and the pad keeps working, and the log says who refused.</summary>
internal static class DevNode
{
    const string Cm = "cfgmgr32.dll";
    const int CR_SUCCESS = 0, CR_NO_SUCH_DEVNODE = 0x0D, CR_REMOVE_VETOED = 0x17;
    const uint LOCATE_NORMAL = 0, LOCATE_PHANTOM = 1;
    const uint REMOVE_UI_NOT_OK = 0x1, REMOVE_NO_RESTART = 0x2;
    const uint SETUP_READY = 0, REENUMERATE_SYNCHRONOUS = 0x1;
    const uint DN_STARTED = 0x8, DN_NEED_RESTART = 0x100, DN_HAS_PROBLEM = 0x400;

    [DllImport(Cm, CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);
    [DllImport(Cm)] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);
    [DllImport(Cm, CharSet = CharSet.Unicode)] static extern int CM_Query_And_Remove_SubTreeW(uint devInst, out int vetoType, [Out] char[] vetoName, int nameLength, uint flags);
    [DllImport(Cm)] static extern int CM_Setup_DevNode(uint devInst, uint flags);
    [DllImport(Cm)] static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);
    [DllImport(Cm, CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint devInst, [Out] char[] buffer, int length, uint flags);
    [DllImport(Cm)] static extern int CM_Reenumerate_DevNode(uint devInst, uint flags);
    [DllImport(Cm, CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DevPropKey key, out uint type, [Out] byte[]? buffer, ref int size, uint flags);

    [DllImport(Cm, CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, uint flags);
    [DllImport(Cm, CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int length, uint flags);
    const uint FILTER_ENUMERATOR = 0x1, FILTER_PRESENT = 0x100;

    /// <summary>Instance ids of the devices present under "ENUMERATOR\DEVICE" (for instance USB\VID_054C&amp;PID_09CC).</summary>
    public static string[] Present(string enumeratorAndDevice)
    {
        try
        {
            if (CM_Get_Device_ID_List_SizeW(out int len, enumeratorAndDevice, FILTER_ENUMERATOR | FILTER_PRESENT) != CR_SUCCESS || len <= 1) return [];
            var buf = new char[len];
            return CM_Get_Device_ID_ListW(enumeratorAndDevice, buf, len, FILTER_ENUMERATOR | FILTER_PRESENT) == CR_SUCCESS ? new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
        }
        catch (Exception e) { Log.WarnOnce("cfgmgr32-list", "Device list not readable: " + e.Message); return []; }
    }

    /// <summary>HID nodes of the virtual PlayStation pads present now, running or left behind.</summary>
    public static string[] VirtualHidPads() => Present(DeviceRestart.VirtualHid.TrimEnd('\\'));

    /// <summary>Every virtual pad present now, Xbox ones included, running or left behind.</summary>
    public static List<VirtualNode> VirtualPads() => DeviceRestart.VirtualPads(Present("ROOT").Concat(Present("SWD")), id =>
    {
        try { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + id); return k?.GetValue("HardwareID") as string[] ?? []; }
        catch (Exception e) { Log.WarnOnce("hardware-id", "Hardware ids not readable: " + e.Message); return []; }
    });

    /// <summary>USB serial number of the only connected device with this VID/PID; null when it has none, or when several are connected (which one is being read is then unknown).</summary>
    public static string? UsbSerial(ushort vid, ushort pid) =>
        vid != 0 && Present($@"USB\VID_{vid:X4}&PID_{pid:X4}") is [var only] ? PadKey.SerialFromUsbInstance(only) : null;

    [StructLayout(LayoutKind.Sequential)] struct DevPropKey { public Guid Fmtid; public uint Pid; }
    static DevPropKey ParentKey = new() { Fmtid = new Guid("4340a6c5-93fa-4706-972c-7b648008a5a7"), Pid = 8 };      // DEVPKEY_Device_Parent

    static readonly string[] VetoNames = ["unknown", "legacy device", "pending close", "application", "service", "open handle", "device", "driver",
        "illegal request", "insufficient power", "not removable", "legacy driver", "insufficient rights", "already removed"];

    public static DevNodeState State(string id)
    {
        try
        {
            if (CM_Locate_DevNodeW(out uint dn, id, LOCATE_NORMAL) != CR_SUCCESS) return new(false, false, 0);
            if (CM_Get_DevNode_Status(out uint st, out uint pb, dn, 0) != CR_SUCCESS) return new(false, false, 0);
            return new(true, (st & DN_STARTED) != 0, (st & DN_HAS_PROBLEM) != 0 ? pb : 0, (st & DN_NEED_RESTART) != 0);
        }
        catch (Exception e) { Log.WarnOnce("cfgmgr32-state", "Device state not readable: " + e.Message); return new(false, false, 0); }
    }

    /// <summary>The parent node's id, also for a node that is not connected now (from its stored property).</summary>
    public static string? Parent(string id)
    {
        try
        {
            if (CM_Locate_DevNodeW(out uint dn, id, LOCATE_PHANTOM) != CR_SUCCESS) return null;
            int size = 0;
            CM_Get_DevNode_PropertyW(dn, ref ParentKey, out _, null, ref size, 0);
            if (size > 2)
            {
                var buf = new byte[size];
                if (CM_Get_DevNode_PropertyW(dn, ref ParentKey, out _, buf, ref size, 0) == CR_SUCCESS)
                    return System.Text.Encoding.Unicode.GetString(buf, 0, size).TrimEnd('\0');
            }
            if (CM_Get_Parent(out uint p, dn, 0) == CR_SUCCESS) return IdOf(p);
        }
        catch (Exception e) { Log.WarnOnce("cfgmgr32-parent", "Device parent not readable: " + e.Message); }
        return null;
    }

    static string? IdOf(uint dn)
    {
        var b = new char[400];
        return CM_Get_Device_IDW(dn, b, b.Length, 0) == CR_SUCCESS ? new string(b).TrimEnd('\0') : null;
    }

    /// <summary>True when the node descends from a software-created node (ProInput's virtual pad under ROOT\…, HIDMaestro, ViGEm…). A virtual PlayStation pad
    /// has the same VID/PID as a real one, so its HID node looks like the real pad's: it must never be hidden or restarted.</summary>
    public static bool IsUnderSoftwareRoot(string id)
    {
        string? cur = id;
        for (int i = 0; i < 24 && cur != null; i++)
        {
            cur = Parent(cur);
            if (cur == null || cur.StartsWith(@"HTREE\", StringComparison.OrdinalIgnoreCase)) return false;
            if (DeviceRestart.IsVirtualAncestor(cur)) return true;     // not "any ROOT\ node": real devices descend from ROOT\ACPI_HAL\0000
        }
        return false;
    }

    /// <summary>Rebuilds a node's driver stack: asks Windows to remove it (refused without harm when it is in use), then starts it again.
    /// detail says who refused, or what failed.</summary>
    public static RestartOutcome Restart(string id, out string detail)
    {
        detail = "";
        try
        {
            if (CM_Locate_DevNodeW(out uint dn, id, LOCATE_NORMAL) != CR_SUCCESS) return RestartOutcome.Absent;
            // already waiting for a PC restart (an earlier pnputil exit 3010): a new restart would fail or stop it for good — leave it running
            if (State(id) is { NeedsReplug: true } pending) { detail = "waiting for a replug or PC restart (" + pending.Describe() + ")"; return RestartOutcome.Vetoed; }
            var name = new char[400];
            int cr = CM_Query_And_Remove_SubTreeW(dn, out int veto, name, name.Length, REMOVE_UI_NOT_OK | REMOVE_NO_RESTART);
            if (cr == CR_REMOVE_VETOED)
            {
                detail = $"{(veto >= 0 && veto < VetoNames.Length ? VetoNames[veto] : "veto " + veto)}: {new string(name).TrimEnd('\0')}";
                return RestartOutcome.Vetoed;
            }
            if (cr == CR_NO_SUCH_DEVNODE) return RestartOutcome.Absent;
            if (cr != CR_SUCCESS) { detail = $"removal refused, CONFIGRET 0x{cr:X2}"; return RestartOutcome.Failed; }
            cr = CM_Setup_DevNode(dn, SETUP_READY);
            if (cr != CR_SUCCESS && cr != CR_NO_SUCH_DEVNODE) Log.Warn($"CM_Setup_DevNode {id}: 0x{cr:X2}");
            if (WaitStarted(id, 4000)) return RestartOutcome.Restarted;
            // not back yet: ask its parent to enumerate its children again (what a "scan for hardware changes" does)
            if (Parent(id) is { } parent && CM_Locate_DevNodeW(out uint pdn, parent, LOCATE_NORMAL) == CR_SUCCESS) CM_Reenumerate_DevNode(pdn, REENUMERATE_SYNCHRONOUS);
            if (CM_Locate_DevNodeW(out uint again, id, LOCATE_NORMAL) == CR_SUCCESS) CM_Setup_DevNode(again, SETUP_READY);
            if (WaitStarted(id, 4000)) return RestartOutcome.Restarted;
            var s = State(id);
            detail = s.Present ? "did not start again, " + DeviceRestart.Describe(s.Problem) : "did not come back";
            return RestartOutcome.Failed;
        }
        catch (Exception e) { detail = e.Message; return RestartOutcome.Failed; }
    }

    static bool WaitStarted(string id, int ms)
    {
        var until = Environment.TickCount64 + ms;
        do
        {
            var s = State(id);
            if (s.Present && s.Started && !s.HasProblem) return true;
            Thread.Sleep(100);
        } while (Environment.TickCount64 < until);
        return false;
    }

    /// <summary>Starts again a node of the pad that is stuck stopped (see DeviceRestart.Repairable). Returns its state afterwards.</summary>
    public static DevNodeState Repair(string id)
    {
        var s = State(id);
        if (!s.Present || !DeviceRestart.Repairable(s.Problem)) return s;
        try
        {
            if (CM_Locate_DevNodeW(out uint dn, id, LOCATE_NORMAL) == CR_SUCCESS) CM_Setup_DevNode(dn, SETUP_READY);
            if (!WaitStarted(id, 3000) && Parent(id) is { } parent && CM_Locate_DevNodeW(out uint pdn, parent, LOCATE_NORMAL) == CR_SUCCESS)
            { CM_Reenumerate_DevNode(pdn, REENUMERATE_SYNCHRONOUS); WaitStarted(id, 3000); }
        }
        catch (Exception e) { Log.Handled("Starting a stopped device node again", e); }
        return State(id);
    }
}
