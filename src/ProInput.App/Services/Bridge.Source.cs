using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HIDMaestro;
namespace ProInput;

/// <summary>Bridge, the source side: finding and opening the physical pad (SDL / XInput), reading it, its touchpad, and the optional SDL pump thread.</summary>
internal sealed partial class Bridge
{
    public Task Scan() => Post(() => { ScanInternal(); return 0; });

    void ScanInternal()
    {
        if (sdlDown)
        {
            if (!SDL.SDL_InitSubSystem(SDL.INIT_GAMEPAD)) { Log.Warn("SDL gamepad subsystem did not start again: " + SDL.Error()); return; }
            sdlDown = false; Log.Info("SDL gamepad subsystem started again");
        }
        SDL.SDL_UpdateGamepads();
        var list = SDL.SDL_GetGamepads(out int count);
        try
        {
            var arr = new List<Device>();
            for (int i = 0; i < count; i++)
            {
                uint id = unchecked((uint)Marshal.ReadInt32(list, i * 4));
                var d = new Device(id, SDL.Str(SDL.SDL_GetGamepadNameForID(id)), SDL.Str(SDL.SDL_GetGamepadPathForID(id)),
                    SDL.SDL_GetGamepadVendorForID(id), SDL.SDL_GetGamepadProductForID(id));
                seenIds[id] = d.Path;
                if (d.LooksVirtual || UnderVirtualParent(d.Path)) continue;   // never offer our own virtual pad as a source
                // a virtual PlayStation pad shares the real pad's VID/PID when the source is a PlayStation pad: while it runs, only the opened source stays
                if (ctrl != null && !activePad.XInput && d.Vid == activePad.Vid && d.Pid == activePad.Pid && Current != null && !string.Equals(d.Path, Current.Path, StringComparison.OrdinalIgnoreCase)) continue;
                arr.Add(d);
            }
            devices = arr.ToArray();
        }
        finally { if (list != IntPtr.Zero) SDL.SDL_free(list); }
    }

    bool UnderVirtualParent(string path)
    {
        if (virtualPaths.TryGetValue(path, out bool v)) return v;
        return virtualPaths[path] = DeviceRestart.InstanceFromPath(path) is { } inst && DevNode.IsUnderSoftwareRoot(inst);
    }

    public Task<bool> Open(uint id) => Post(() =>
    {
        ClosePad();
        if (sdlDown) ScanInternal();
        if (devices.All(d => d.Id != id) && seenIds.TryGetValue(id, out var path) && devices.FirstOrDefault(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase)) is { } same) id = same.Id;
        pad = SDL.SDL_OpenGamepad(id);
        if (pad == IntPtr.Zero) { error = SDL.Error(); Log.Warn("SDL_OpenGamepad failed: " + error); state = BridgeState.Error; return false; }
        joystick = SDL.SDL_GetGamepadJoystick(pad);
        Current = devices.FirstOrDefault(d => d.Id == id);
        error = ""; state = ctrl != null ? BridgeState.Active : BridgeState.Preview;
        Log.Info($"Source opened: {Current}");
        if (Current != null) try { SourceOpened?.Invoke(Current, SDL.Str(SDL.SDL_GetGamepadSerial(pad))); } catch (Exception e) { Log.Handled("Choosing the pad's calibration", e); }
        return true;
    });

    /// <summary>Re-opens the best matching pad after it re-enumerated (e.g. after HidHide re-initialised it). Polls until found or timeout.</summary>
    public async Task<bool> OpenBest(PadSignature sig, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            await Scan();
            var best = devices.Select(d => (d, s: sig.Score(d.Signature))).Where(x => x.s > 0).OrderByDescending(x => x.s).FirstOrDefault();
            if (best.d != null && await Open(best.d.Id)) return true;
            await Task.Delay(250);
        } while (sw.ElapsedMilliseconds < timeoutMs);
        return false;
    }

    public Task Close() => Post(() => { StopInternal(false); ClosePad(); Current = null; state = BridgeState.Idle; return 0; });

    /// <summary>Closes the pad AND every device SDL keeps open on its own (it holds PlayStation and other HIDAPI pads open even when no gamepad is opened).
    /// Used before restarting the pad's device nodes: otherwise Windows refuses the restart because of ProInput itself. The next scan starts SDL again.</summary>
    public Task CloseAll() => Post(() =>
    {
        StopInternal(false); ClosePad(); Current = null; state = BridgeState.Idle;
        if (initialized && !sdlDown) { lock (sdlGate) SDL.SDL_QuitSubSystem(SDL.INIT_GAMEPAD); sdlDown = true; Log.Info("SDL gamepad subsystem closed for the device restart"); }
        return 0;
    });

    void ClosePad() { if (pad != IntPtr.Zero) { StopRumble(); lock (sdlGate) { pumpPad = IntPtr.Zero; SDL.SDL_CloseGamepad(pad); pad = IntPtr.Zero; joystick = IntPtr.Zero; } } }

    /// <summary>The pad as read and what the game gets, up to 250 times a second, for the picture in OBS. Published only while someone watches.</summary>
    readonly SeqBox<(State Real, State Sent)> watchBox = new(); volatile int watchers;
    public void Watch(int more) => Interlocked.Add(ref watchers, more);
    public (State Real, State Sent) Watched => watchBox.Read();
    /// <summary>All stick positions, for the turns of the guided calibration.</summary>
    public readonly StickTap Tap = new();

    // ---- Remapped buttons ----
    /// <summary>The buttons of the source as read, before any change (usual ones and touchpad as SDL numbers them, then LT and RT): what the Remapping tab shows.</summary>
    public volatile uint RawButtons;
    /// <summary>The buttons sent as something else (see RemapConfig), and what presses the keys.</summary>
    public volatile RemapConfig Remap = RemapConfig.Off;
    /// <summary>While a button is being chosen, the remapped ones press no key and no mouse button.</summary>
    public volatile bool HoldKeys;
    readonly KeySender keySender = new(); uint keysHeld, pulledRaw, pulledRemap; RemapConfig keysFor = RemapConfig.Off;
    /// <summary>Input thread: the held buttons that press a key; only a change goes to the thread that presses it.</summary>
    void PressKeys(uint held, RemapConfig config) { held &= config.Outside; if (held == keysHeld && (held == 0 || ReferenceEquals(config, keysFor))) return; keysHeld = held; keysFor = config; keySender.Set(held, config); }
    void PublishRaw(uint b, double lt, double rt)
    {
        pulledRaw = PadButtons.Pulled(lt, 1, pulledRaw) | PadButtons.Pulled(rt, 2, pulledRaw);
        RawButtons = b & (ExtraButtonMap.Usual | ExtraButtonMap.Touchpad) | (pulledRaw & 1) << PadButtons.LeftTrigger | (pulledRaw >> 1) << PadButtons.RightTrigger;
    }
    State FromXInputRemapped(in XInputNative.XState x)
    {
        var s = FromXInput(in x); PublishRaw(s.Buttons, s.LT, s.RT); var k = Remap; if (!k.Active) return s;
        uint b = s.Buttons; double lt = s.LT, rt = s.RT; uint held = k.Take(ref b, ref lt, ref rt, ref pulledRemap); return s with { Buttons = b, LT = lt, RT = rt, Remaps = held };
    }

    static State FromXInput(in XInputNative.XState x)
    {
        ushort w = x.Pad.Buttons; uint b = 0;
        void F(ushort mask, int bit) { if ((w & mask) != 0) b |= 1u << bit; }
        F(0x1000, 0); F(0x2000, 1); F(0x4000, 2); F(0x8000, 3); F(0x0020, 4); F(0x0400, 5); F(0x0010, 6); F(0x0040, 7); F(0x0080, 8);
        F(0x0100, 9); F(0x0200, 10); F(0x0001, 11); F(0x0002, 12); F(0x0004, 13); F(0x0008, 14);
        return new(new(Norm(x.Pad.LX), Norm(x.Pad.LY)), new(Norm(x.Pad.RX), Norm(x.Pad.RY)), x.Pad.LT / 255.0, x.Pad.RT / 255.0, b);   // XInput Y is already positive-up
    }

    /// <summary>The XInput slot (0..3) a source is read from, or -1 when it is not an XInput source.</summary>
    public static int XSlotOf(Device? d) => XSlot(d);
    static int XSlot(Device? d)
    {
        var p = d?.Path; if (p == null || !p.StartsWith("XInput#", StringComparison.OrdinalIgnoreCase)) return -1;
        return int.TryParse(p.AsSpan(7), out int n) && n is >= 0 and < 4 ? n : -1;
    }

    static double Norm(short n) => n < 0 ? n / 32768.0 : n / 32767.0;

    // SDL button indexes: 0 A,1 B,2 X,3 Y,4 Back,5 Guide,6 Start,7 LS,8 RS,9 LB,10 RB,11 Up,12 Down,13 Left,14 Right
    // ---- Optional SDL pump thread (expert option, off by default) ----
    /// <summary>Update and read an HID source (SDL) in a separate thread while a virtual pad runs, so a slow SDL call (device detection, reported up to ~56 ms
    /// with a DualSense) no longer holds up the input loop. XInput sources are not concerned. The pump paces itself like the loop (same rate and mode).</summary>
    public volatile bool SdlPumpThread;
    readonly object sdlGate = new();
    struct SdlSample { public IntPtr Pad; public long Seq; public bool Connected; public State Raw; public Touch Touch; public byte TouchCounter; }
    readonly SeqBox<SdlSample> pumpBox = new();
    volatile IntPtr pumpPad; volatile int pumpLoopHz = 2000, pumpMode; volatile bool pumpQuit; Thread? pumpThread;

    void EnsurePump()
    {
        if (pumpThread != null) return;
        pumpThread = new Thread(PumpRun) { IsBackground = true, Name = "ProInput SDL pump", Priority = ThreadPriority.Highest };
        pumpThread.Start(); Log.Info("SDL pump thread started");
    }

    void PumpRun()
    {
        try
        {
            using var pacer = new Pacer { Yielding = true };
            long next = Stopwatch.GetTimestamp(), seq = 0;
            while (!pumpQuit)
            {
                IntPtr want = pumpPad;
                if (want == IntPtr.Zero) { Thread.Sleep(5); next = Stopwatch.GetTimestamp(); continue; }
                var smp = new SdlSample { Pad = want };
                lock (sdlGate)
                {
                    if (pad == want)
                    {
                        long u0 = Stopwatch.GetTimestamp();
                        SDL.SDL_UpdateGamepads(); smp.Connected = SDL.SDL_GamepadConnected(want);
                        UpdateUs.Add((Stopwatch.GetTimestamp() - u0) * 1e6 / Stopwatch.Frequency);
                        if (smp.Connected) { smp.Raw = Read(); smp.Touch = touch; smp.TouchCounter = touchCounter; }
                    }
                    else smp.Pad = IntPtr.Zero;
                }
                if (smp.Pad != IntPtr.Zero) { smp.Seq = ++seq; pumpBox.Write(smp); }
                long period = Stopwatch.Frequency / Math.Max(250, pumpLoopHz); next += period; long cur = Stopwatch.GetTimestamp(); if (next < cur) next = cur;
                pacer.SpinTicks = LoopMode.SpinTicks(pumpMode, period);
                pacer.WaitUntil(next);
            }
        }
        catch (Exception e) { Log.Error("SDL pump thread crashed; the input loop reads SDL itself again", e); pumpPad = IntPtr.Zero; SdlPumpThread = false; }
    }

    /// <summary>Direct read on the input thread (no pump): under the same lock, and the touch state handed to Send.</summary>
    State ReadDirect()
    {
        lock (sdlGate) { var r = Read(); sendTouch = touch; sendTouchCounter = touchCounter; return r; }
    }

    State Read()
    {
        double A(int i) => Norm(SDL.SDL_GetGamepadAxis(pad, i));
        uint b = 0; for (int i = 0; i < 21; i++) if (SDL.SDL_GetGamepadButton(pad, i)) b |= 1u << i;
        double lt = Math.Max(0, A(4)), rt = Math.Max(0, A(5)); PublishRaw(b, lt, rt); uint held = Remap.Take(ref b, ref lt, ref rt, ref pulledRemap);
        var v = ActivePad;
        b = ExtraButtonMap.Apply(b, extras, v.NativeExtras);
        if (v.HasTouchpad) ReadTouch(); else touch = default;
        return new(new(A(0), -A(1)), new(A(2), -A(3)), lt, rt, b, held);   // engine convention: Y positive = up
    }

    // Touchpad fingers of the source (SDL: 0..1 across the pad) → the virtual pad's own coordinates
    struct Touch { public bool A0, A1; public ushort X0, Y0, X1, Y1; public byte Id0, Id1; }
    Touch touch; byte touchCounter;
    // what Send uses: copied from touch/touchCounter by the thread that read the source (the input thread, or the SDL pump thread through its sample)
    Touch sendTouch; byte sendTouchCounter; bool prevDown0, prevDown1; byte id0, id1; bool hasTouchpad; IntPtr touchPadFor;

    void ReadTouch()
    {
        if (touchPadFor != pad) { touchPadFor = pad; hasTouchpad = false; try { hasTouchpad = SDL.SDL_GetNumGamepadTouchpads(pad) > 0; } catch (Exception e) { Log.Handled("Reading the touchpad count", e); } prevDown0 = prevDown1 = false; }
        if (!hasTouchpad) { touch = default; return; }
        var v = activePad; var t = new Touch();
        try
        {
            if (SDL.SDL_GetGamepadTouchpadFinger(pad, 0, 0, out byte d0, out float x0, out float y0, out _) && d0 != 0)
            { t.A0 = true; t.X0 = Scale(x0, v.TouchW); t.Y0 = Scale(y0, v.TouchH); }
            if (SDL.SDL_GetGamepadTouchpadFinger(pad, 0, 1, out byte d1, out float x1, out float y1, out _) && d1 != 0)
            { t.A1 = true; t.X1 = Scale(x1, v.TouchW); t.Y1 = Scale(y1, v.TouchH); }
        }
        catch { touch = default; return; }
        // every new contact gets a new 7-bit id, as the pad does
        if (t.A0 && !prevDown0) id0 = (byte)(++idSeq & 0x7F);
        if (t.A1 && !prevDown1) id1 = (byte)(++idSeq & 0x7F);
        t.Id0 = id0; t.Id1 = id1;
        bool changed = t.A0 != touch.A0 || t.A1 != touch.A1 || t.X0 != touch.X0 || t.Y0 != touch.Y0 || t.X1 != touch.X1 || t.Y1 != touch.Y1;
        prevDown0 = t.A0; prevDown1 = t.A1;
        if (changed) touchCounter++;
        touch = t;
    }
    int idSeq;
    static ushort Scale(float v, int size) => (ushort)Math.Clamp((int)MathF.Round(Math.Clamp(v, 0f, 1f) * (size - 1)), 0, size - 1);
}
