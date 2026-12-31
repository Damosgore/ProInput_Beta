using System.Runtime.InteropServices;
namespace ProInput;

/// <summary>Tells which key is pressed while the user chooses one in the Remapping tab, and keeps it from doing anything else, so that Space or the Windows key can be chosen too.
/// It listens for those few seconds only: the rest of the time there is no keyboard hook at all.</summary>
internal sealed class KeyCatcher : IDisposable
{
    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct KbdLL { public uint Vk, Scan, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out Msg m, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);
    const int Keyboard = 13; const uint Down = 0x100, Up = 0x101, SysDown = 0x104, SysUp = 0x105, Quit = 0x12;

    readonly HookProc proc; Thread? thread; uint threadId; volatile Action<int>? pressed;
    // keys already held when it began: they still belong to the other programs. Those whose press was kept: their release must be too.
    readonly bool[] stale = new bool[256], hidden = new bool[256];
    public KeyCatcher() { proc = Hook; }

    readonly object gate = new();

    /// <summary>Tells every key pressed from now on (its virtual-key code, on another thread); null ends it, once the chosen key is released: held, it would repeat in the window.</summary>
    public void Grab(Action<int>? told)
    {
        lock (gate)
        {
            if (told == null) { pressed = null; if (thread != null && !Array.Exists(hidden, h => h)) Leave(); return; }
            if (thread != null) { pressed = told; return; }
        }
        for (int i = 1; i < 256; i++) stale[i] = (GetAsyncKeyState(i) & 0x8000) != 0; pressed = told; var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            Volatile.Write(ref threadId, GetCurrentThreadId()); var hook = SetWindowsHookEx(Keyboard, proc, GetModuleHandle(null), 0); if (hook == IntPtr.Zero) Log.Warn("Remap: the keyboard cannot be listened to, error " + Marshal.GetLastWin32Error());
            ready.Set(); while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "ProInput key choice" };
        thread.Start(); ready.Wait(2000);
    }

    IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KbdLL>(l); uint m = (uint)w; bool press = m is Down or SysDown, up = m is Up or SysUp; int vk = (int)k.Vk;
            if (vk is > 0 and < 256 && k.Extra != KeySender.Signature)      // our own key is not what the user pressed
            {
                if (press && !stale[vk] && pressed is { } told) { hidden[vk] = true; told(vk); }
                if (up) stale[vk] = false;
                if ((press || up) && hidden[vk]) { if (up) { hidden[vk] = false; if (pressed == null) lock (gate) if (thread != null && pressed == null && !Array.Exists(hidden, h => h)) Leave(); } return 1; }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    /// <summary>Under the lock: the thread ends by itself, and the next choice starts another one.</summary>
    void Leave() { PostThreadMessage(threadId, Quit, IntPtr.Zero, IntPtr.Zero); thread = null; }
    public void Dispose() { lock (gate) { pressed = null; if (thread != null) Leave(); } }
}
