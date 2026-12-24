using System.Runtime.InteropServices;
namespace ProInput;

/// <summary>Minimal SDL3 gamepad bindings (SDL3.dll is shipped next to the executable).</summary>
internal static class SDL
{
    const string D = "SDL3.dll";
    public const uint INIT_GAMEPAD = 0x00002000;
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)][return: MarshalAs(UnmanagedType.I1)] public static extern bool SDL_Init(uint flags);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern void SDL_Quit();
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)][return: MarshalAs(UnmanagedType.I1)] public static extern bool SDL_InitSubSystem(uint flags);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern void SDL_QuitSubSystem(uint flags);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)][return: MarshalAs(UnmanagedType.I1)] public static extern bool SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr SDL_GetError();
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr SDL_GetGamepads(out int count);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern void SDL_free(IntPtr p);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr SDL_GetGamepadNameForID(uint id);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr SDL_GetGamepadPathForID(uint id);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern ushort SDL_GetGamepadVendorForID(uint id);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern ushort SDL_GetGamepadProductForID(uint id);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr SDL_OpenGamepad(uint id);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern void SDL_CloseGamepad(IntPtr p);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern void SDL_UpdateGamepads();
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)][return: MarshalAs(UnmanagedType.I1)] public static extern bool SDL_GamepadConnected(IntPtr p);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern short SDL_GetGamepadAxis(IntPtr p, int axis);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)][return: MarshalAs(UnmanagedType.I1)] public static extern bool SDL_GetGamepadButton(IntPtr p, int button);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr SDL_GetGamepadJoystick(IntPtr p);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr SDL_GetGamepadSerial(IntPtr p);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)][return: MarshalAs(UnmanagedType.I1)] public static extern bool SDL_RumbleJoystick(IntPtr joystick, ushort low, ushort high, uint durationMs);
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)] public static extern int SDL_GetNumGamepadTouchpads(IntPtr p);
    /// <summary>x and y are 0..1 across the touchpad; <paramref name="down"/> is an SDL bool (one byte).</summary>
    [DllImport(D, CallingConvention = CallingConvention.Cdecl)][return: MarshalAs(UnmanagedType.I1)] public static extern bool SDL_GetGamepadTouchpadFinger(IntPtr p, int touchpad, int finger, out byte down, out float x, out float y, out float pressure);
    public static string Str(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p) ?? "";
    public static string Error() => Str(SDL_GetError());
}

internal static class XInputNative
{
    [StructLayout(LayoutKind.Sequential)] public struct Gamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)] public struct XState { public uint Packet; public Gamepad Pad; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint GetState(uint slot, out XState state);
    public static bool TryGet(int slot, out XState s) => GetState((uint)slot, out s) == 0;

    // XInputGetStateEx (ordinal 100) also reports the Guide button; falls back to the public call when not exported.
    [DllImport("xinput1_4.dll", EntryPoint = "#100")] static extern uint GetStateEx(uint slot, out XState state);
    static bool exMissing, capsMissing;

    // XInputGetCapabilitiesEx (ordinal 108): the capabilities plus the real USB VendorId/ProductId of the pad in the slot (the call SDL itself uses).
    [StructLayout(LayoutKind.Sequential)] struct CapsEx
    {
        public byte Type, SubType; public ushort Flags; public Gamepad Pad; public ushort LeftMotor, RightMotor;
        public ushort VendorId, ProductId, ProductVersion, Unknown1; public uint Unknown2;
    }
    [DllImport("xinput1_4.dll", EntryPoint = "#108")] static extern uint GetCapabilitiesEx(uint one, uint slot, uint flags, out CapsEx caps);

    /// <summary>Real VID/PID of the pad in an XInput slot; false when the slot is empty or the call is not available.</summary>
    public static bool TryGetIds(int slot, out ushort vid, out ushort pid)
    {
        vid = pid = 0;
        if (capsMissing || slot is < 0 or > 3) return false;
        try { if (GetCapabilitiesEx(1, (uint)slot, 0, out var c) != 0) return false; vid = c.VendorId; pid = c.ProductId; return true; }
        catch (EntryPointNotFoundException) { capsMissing = true; return false; }
    }
    /// <summary>Fast read for the hot loop. Returns false when the slot is empty / disconnected.</summary>
    public static bool TryGetEx(int slot, out XState s)
    {
        if (!exMissing)
        {
            try { return GetStateEx((uint)slot, out s) == 0; }
            catch (EntryPointNotFoundException) { exMissing = true; }
        }
        return GetState((uint)slot, out s) == 0;
    }
}

internal static class SystemTuning
{
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    [StructLayout(LayoutKind.Sequential)] struct PowerThrottling { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(IntPtr process, int cls, ref PowerThrottling info, uint size);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

    static bool timerRaised;
    /// <summary>1 ms timer resolution (accurate Sleep) and no Windows 11 power throttling when the window is in the background.</summary>
    public static void Begin()
    {
        try { if (timeBeginPeriod(1) == 0) timerRaised = true; } catch (Exception e) { Log.Handled("Raising the timer resolution", e); }
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal; } catch (Exception e) { Log.Handled("Raising the process priority", e); }
        try
        {
            var t = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = 0 };
            SetProcessInformation(GetCurrentProcess(), 4, ref t, (uint)Marshal.SizeOf<PowerThrottling>());
        }
        catch (Exception e) { Log.Handled("Turning power throttling off", e); }
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenThread(uint access, bool inherit, uint tid);

    /// <summary>Raises every thread of another process to the given priority (e.g. 15 = TIME_CRITICAL). Returns the number of threads changed.</summary>
    public static int BoostThreads(int pid, int priority)
    {
        int n = 0;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            foreach (System.Diagnostics.ProcessThread t in p.Threads)
            {
                IntPtr h = OpenThread(0x0020 /*SET_INFORMATION*/, false, (uint)t.Id);
                if (h == IntPtr.Zero) continue;
                try { if (SetThreadPriority(h, priority)) n++; } finally { CloseHandle(h); }
            }
        }
        catch (Exception e) { Log.Handled("Raising the driver threads' priority", e); }
        return n;
    }

    /// <summary>Turns off EcoQoS / power throttling for another process (e.g. the driver host), so its threads are not parked on slow cores.</summary>
    public static bool DisableThrottling(int pid)
    {
        IntPtr h = OpenProcess(0x0200 /*PROCESS_SET_INFORMATION*/, false, pid);
        if (h == IntPtr.Zero) return false;
        try { var t = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = 0 }; return SetProcessInformation(h, 4, ref t, (uint)Marshal.SizeOf<PowerThrottling>()); }
        finally { CloseHandle(h); }
    }

    /// <summary>Gives power-throttling control back to the system for another process (undoes <see cref="DisableThrottling"/>).</summary>
    public static bool ResetThrottling(int pid)
    {
        IntPtr h = OpenProcess(0x0200 /*PROCESS_SET_INFORMATION*/, false, pid);
        if (h == IntPtr.Zero) return false;
        try { var t = new PowerThrottling { Version = 1, ControlMask = 0, StateMask = 0 }; return SetProcessInformation(h, 4, ref t, (uint)Marshal.SizeOf<PowerThrottling>()); }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool SetThreadPriority(IntPtr thread, int priority);

    /// <summary>For the input thread: TIME_CRITICAL within the normal priority classes. No MMCSS "Pro Audio" registration any more: it put the thread in the
    /// real-time range (ahead of the game and the stream encoder) and Windows demotes a thread that never sleeps.</summary>
    public static void BoostCurrentThread() => ApplyLoopPriority(0);

    /// <summary>Priority of the calling (input) thread and of the process. 0 = maximum: AboveNormal class + TIME_CRITICAL. 1 = high: AboveNormal class,
    /// normal thread. 2 = normal: Normal class, normal thread, so the game and the stream encoder are never kept off a core by the input loop.</summary>
    public static void ApplyLoopPriority(int level)
    {
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = level >= 2 ? System.Diagnostics.ProcessPriorityClass.Normal : System.Diagnostics.ProcessPriorityClass.AboveNormal; } catch (Exception e) { Log.Handled("Setting the process priority", e); }
        try { SetThreadPriority(GetCurrentThread(), level <= 0 ? 15 : 0); } catch (Exception e) { Log.Handled("Setting the input thread priority", e); }
    }

    public static void End() { try { if (timerRaised) timeEndPeriod(1); } catch (Exception e) { Log.Handled("Restoring the timer resolution", e); } }
}

/// <summary>The "preferred core" option of the input loop. It sets the thread's ideal processor: a hint, not a lock. Windows keeps the thread there when it can and
/// moves it when that core is busy, so the loop is never stuck behind another thread. The core comes from CorePicker (a performance core that is not core 0,
/// which Windows loads with interrupts by default). Used from the input thread only; turning the option off puts the previous ideal processor back.</summary>
internal sealed class PreferredCoreState
{
    [StructLayout(LayoutKind.Sequential)] struct ProcessorNumber { public ushort Group; public byte Number; public byte Reserved; }
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetThreadIdealProcessorEx(IntPtr thread, ref ProcessorNumber ideal, out ProcessorNumber previous);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetSystemCpuSetInformation(IntPtr info, uint length, out uint returned, IntPtr process, uint flags);

    ProcessorNumber previous; bool haveOwn;

    /// <summary>The logical processors as the OS lists them (CPU sets): group, index in the group, physical core, efficiency class.</summary>
    static List<CpuEntry> ReadTopology()
    {
        var list = new List<CpuEntry>();
        GetSystemCpuSetInformation(IntPtr.Zero, 0, out uint len, GetCurrentProcess(), 0);
        if (len == 0) return list;
        IntPtr buf = Marshal.AllocHGlobal((int)len);
        try
        {
            if (!GetSystemCpuSetInformation(buf, len, out len, GetCurrentProcess(), 0)) return list;
            int off = 0;
            // SYSTEM_CPU_SET_INFORMATION: Size @0, Type @4 (0 = cpu set), then Id @8, Group @12 (WORD), LogicalProcessorIndex @14, CoreIndex @15, ..., EfficiencyClass @18
            while (off + 24 <= len)
            {
                int size = Marshal.ReadInt32(buf, off); if (size < 24) break;
                if (Marshal.ReadInt32(buf, off + 4) == 0)
                    list.Add(new CpuEntry(Marshal.ReadInt16(buf, off + 12) & 0xFFFF, Marshal.ReadByte(buf, off + 14), Marshal.ReadByte(buf, off + 15), Marshal.ReadByte(buf, off + 18)));
                off += size;
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    /// <summary>Turns the preference on or off. Returns a short description for the log and the report. Never throws.</summary>
    public string Apply(bool on)
    {
        try
        {
            if (!on)
            {
                if (!haveOwn) return "off";
                var prev = previous; SetThreadIdealProcessorEx(GetCurrentThread(), ref prev, out _); haveOwn = false; return "off (previous ideal processor restored)";
            }
            var pick = CorePicker.Choose(ReadTopology());
            if (pick is not { } c) return "not applied (too few logical processors, or the topology could not be read)";
            var n = new ProcessorNumber { Group = (ushort)c.Group, Number = (byte)c.Logical };
            if (!SetThreadIdealProcessorEx(GetCurrentThread(), ref n, out var old)) return "not applied (Windows refused: error " + Marshal.GetLastWin32Error() + ")";
            if (!haveOwn) { previous = old; haveOwn = true; }
            return $"on: logical processor {c.Logical} (core {c.Core}, group {c.Group})";
        }
        catch (Exception e) { return "not applied (" + e.Message + ")"; }
    }
}
