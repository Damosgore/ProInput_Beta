using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
namespace ProInput;

/// <summary>Presses keys and mouse buttons for the remapped buttons of the pad. On its own thread: a program that watches the keyboard can hold Windows up for a moment, and the input loop must not wait for it.</summary>
internal sealed class KeySender : IDisposable
{
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public int Dx; [FieldOffset(12)] public int Dy; [FieldOffset(16)] public int Data; [FieldOffset(20)] public uint MouseFlags; [FieldOffset(24)] public uint MouseTime; [FieldOffset(32)] public IntPtr MouseExtra;
        [FieldOffset(8)] public ushort Vk; [FieldOffset(10)] public ushort Scan; [FieldOffset(12)] public uint KeyFlags; [FieldOffset(16)] public uint KeyTime; [FieldOffset(24)] public IntPtr KeyExtra;
    }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, [In] Input[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameText(int code, StringBuilder text, int size);
    /// <summary>Written on every key sent here, so that KeyCatcher can tell them from those of the user.</summary>
    internal static readonly IntPtr Signature = 0x50524F49;
    const uint Mouse = 0, Keyboard = 1, Extended = 1, Up = 2, ByScan = 8, Wheel = 0x800;
    // left, right, middle, back, forward: down, up, and which of the two side buttons
    static readonly (uint Down, uint Up, int Data)[] Clicks = [(2, 4, 0), (8, 16, 0), (32, 64, 0), (128, 256, 1), (128, 256, 2)];

    readonly ConcurrentQueue<(uint Held, RemapConfig Config)> work = new(); readonly AutoResetEvent wake = new(false); readonly RemapKeys keys = new(); readonly Input[] one = new Input[1]; Thread? thread; volatile bool quit; bool warned;

    /// <summary>From the input thread, when the held buttons change: never waits.</summary>
    public void Set(uint held, RemapConfig config)
    {
        work.Enqueue((held, config));
        if (thread == null) { thread = new Thread(Run) { IsBackground = true, Name = "ProInput keys", Priority = ThreadPriority.AboveNormal }; thread.Start(); }
        wake.Set();
    }

    void Run()
    {
        while (true)
        {
            wake.WaitOne(); while (work.TryDequeue(out var w)) keys.Update(w.Held, w.Config, Send);
            if (quit) { keys.Update(0, RemapConfig.Off, Send); return; }
        }
    }

    void Send(RemapTarget t, bool down)
    {
        // one notch per press, held or not: nothing here repeats itself
        if (t is { Kind: RemapKind.Mouse, Code: Remap.WheelUp or Remap.WheelDown }) { if (down) Turn(t.Code == Remap.WheelUp ? 1 : -1); return; }
        if (t.Kind == RemapKind.Mouse) { var c = Clicks[t.Code]; Push(new Input { Type = Mouse, Data = c.Data, MouseFlags = down ? c.Down : c.Up }); return; }
        // by the place of the key, as a real keyboard says it: many games only look at that
        uint scan = Scan(t.Code), flags = (down ? 0 : Up) | (Remap.Extended(t.Code) ? Extended : 0);
        Push(scan != 0 ? new Input { Type = Keyboard, Scan = (ushort)scan, KeyFlags = flags | ByScan, KeyExtra = Signature } : new Input { Type = Keyboard, Vk = (ushort)t.Code, KeyFlags = flags, KeyExtra = Signature });
    }
    void Turn(int way) => Push(new Input { Type = Mouse, Data = 120 * way, MouseFlags = Wheel });
    void Push(Input i) { one[0] = i; if (SendInput(1, one, Marshal.SizeOf<Input>()) == 0 && !warned) { warned = true; Log.Warn("Remap: Windows refused a key or a click, error " + Marshal.GetLastWin32Error()); } }

    /// <summary>The place of a key on the keyboard; 0 for those only known by their code (media keys, Print Screen).</summary>
    static uint Scan(int vk) => vk is 0x2C or 0x13 or >= 0xA6 and <= 0xB7 ? 0 : MapVirtualKey((uint)vk, 0);

    /// <summary>The name Windows gives this key, for the keyboard in use.</summary>
    public static string NameOf(int vk)
    {
        if (Scan(vk) is var scan && scan != 0) { var b = new StringBuilder(40); if (GetKeyNameText((int)scan << 16 | (Remap.Extended(vk) ? 1 << 24 : 0), b, b.Capacity) > 0) return b.Length > 1 ? b.ToString()[..1] + b.ToString()[1..].ToLowerInvariant() : b.ToString(); }
        return System.Windows.Input.KeyInterop.KeyFromVirtualKey(vk) is var k && k != System.Windows.Input.Key.None ? k.ToString() : "0x" + vk.ToString("X2");
    }

    /// <summary>Everything goes up before the program ends.</summary>
    public void Dispose() { quit = true; wake.Set(); thread?.Join(500); }
}
