using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HIDMaestro;
namespace RLInputLab;

public readonly record struct State(Vec L, Vec R, double LT, double RT, uint Buttons);
public record Device(uint Id, string Name, string Path, ushort Vid, ushort Pid)
{
    public PadSignature Signature => new(Vid, Pid, Name);
    public bool LooksVirtual => Path.Contains("HIDMAESTRO", StringComparison.OrdinalIgnoreCase);
    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? $"{Vid:X4}:{Pid:X4}" : $"{Name}  ({Vid:X4}:{Pid:X4})";
}

public enum BridgeState { Init, Idle, Preview, Starting, Active, Disconnected, Error }

public readonly record struct Snapshot(BridgeState State, bool Connected, bool Virtual, State Raw, State Output,
    double Reads, double Changes, double Submits, string Error, bool RumbleAvailable);

/// <summary>Owns the input thread: SDL3 read → Engine → HIDMaestro virtual pad. All SDL and driver calls happen on that thread, except with the expert option
/// "SDL read in a separate thread" (SdlPumpThread): then a second thread updates and reads an HID source while a virtual pad runs, under the lock sdlGate.</summary>
internal sealed class Bridge : IDisposable
{
    interface ICommand { void Run(); void Cancel(Exception e); }
    sealed class Command<T>(Func<T> f) : ICommand
    {
        public readonly TaskCompletionSource<T> Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Run() { try { Tcs.SetResult(f()); } catch (Exception e) { Tcs.SetException(e); } }
        public void Cancel(Exception e) => Tcs.TrySetException(e);
    }
    readonly ConcurrentQueue<ICommand> commands = new();
    /// <summary>Set once the input thread has finished (normally or after a crash): no command can run any more, so every command is refused or cancelled.</summary>
    volatile bool closed; string closedReason = "";
    readonly Thread thread;
    volatile bool quitting;
    volatile Profile settings = Profile.Default;
    // Published to the interface about 60 times a second. A sequence lock instead of a new object each time: the input thread allocates nothing for it.
    readonly SeqBox<Snapshot> snapBox = new(new Snapshot(BridgeState.Init, false, false, default, default, 0, 0, 0, "", false));
    volatile Device[] devices = [];
    IntPtr pad, joystick; HMContext? ctx; HMController? ctrl; BridgeState state = BridgeState.Init; string error = "";
    bool initialized, rumbleOk = true;
    volatile bool forwardRumble = true;
    // which pad the games see (set before StartVirtual) and where the extra buttons go
    volatile VirtualPadInfo wantedPad = VirtualPads.Xbox360; VirtualPadInfo activePad = VirtualPads.Xbox360;
    volatile ExtraButtons extras = ExtraButtons.None;
    public VirtualPadInfo VirtualPad { get => wantedPad; set => wantedPad = value ?? VirtualPads.Xbox360; }
    public ExtraButtons Extras { get => extras; set => extras = value ?? ExtraButtons.None; }
    /// <summary>The pad type the running virtual pad presents (the wanted one when none is running).</summary>
    public VirtualPadInfo ActivePad => ctrl != null ? activePad : wantedPad;
    /// <summary>The window is hidden (notification area): the preview loop drops to a trickle.</summary>
    public volatile bool Background;
    public volatile bool DriverBoost;
    /// <summary>0 maximum, 1 high, 2 normal (see SystemTuning.ApplyLoopPriority). Applied by the loop within a second.</summary>
    public volatile int InputPriority;
    // Temporary read-rate override used by the pad-rate test: not part of any profile, never saved, expires by itself.
    volatile int readOverride; long overrideUntil;
    public void BeginReadOverride(int hz, double seconds) { Volatile.Write(ref overrideUntil, Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency)); readOverride = hz; }
    public void EndReadOverride() => readOverride = 0;
    /// <summary>Bytes allocated by the input thread during the last second (should stay at zero).</summary>
    public long AllocBytesPerSec { get; private set; }
    long allocBase;
    /// <summary>How long the virtual pad is kept alive (neutral) after the source is lost, hoping it comes back (ReadFailureGate decides when it is lost).</summary>
    const double GraceSeconds = 8;
    readonly RumbleCell rumble = new(); long rumbleSeen; bool rumbleSent;
    /// <summary>Raised (on a pool thread) when the virtual pad had to be dropped because of a driver failure, so that the cloak on the real pad can be lifted.</summary>
    public event Action<string>? Faulted;
    void RaiseFaulted(string why) => ThreadPool.QueueUserWorkItem(_ => { try { Faulted?.Invoke(why); } catch (Exception e) { Log.Warn("Faulted handler: " + e.Message); } });
    /// <summary>Performance mode (see LoopMode) and "buttons bypass the output rate limit". Applied by the loop within a second.</summary>
    public volatile int PerfModeLevel; public volatile bool ButtonsImmediate;

    public readonly TimingRing CalcUs = new(), SubmitUs = new(), LoopUs = new();

    readonly string sourceMode;
    int stallCount, stallCmd, stallGc, stallOther, stallSdl, stallSubmit, stallRumble; double maxStallUs;
    double iterUpdUs, iterSubmitUs, iterRumbleUs;      // time spent in each call during the iteration that just ended (used to name the cause of a stall)
    long xinputFailures, neutralizations;
    /// <summary>Input-loop pauses longer than 3 ms while the virtual pad is active (diagnostic for latency spikes), all causes included.</summary>
    public (int Count, double MaxUs) Stalls => (Volatile.Read(ref stallCount), maxStallUs);
    /// <summary>The same stalls split by probable cause: a command from the UI ran, a garbage-collection pause happened, or something else (scheduler, driver, SDL).</summary>
    public (int Command, int Gc, int Other) StallCauses => (Volatile.Read(ref stallCmd), Volatile.Read(ref stallGc), Volatile.Read(ref stallOther));
    /// <summary>Stalls whose time was spent inside one call of the loop: the SDL device update, the submit to the virtual pad, or the rumble call (counted apart from Other).</summary>
    public (int SdlUpdate, int Submit, int Rumble) StallCallCauses => (Volatile.Read(ref stallSdl), Volatile.Read(ref stallSubmit), Volatile.Read(ref stallRumble));
    /// <summary>Failed XInput reads and the number of times the output was neutralised because of them (since start).</summary>
    public (long Failures, long Neutralizations) ReadFaults => (Interlocked.Read(ref xinputFailures), Interlocked.Read(ref neutralizations));
    public void ResetStalls() { Volatile.Write(ref stallCount, 0); stallCmd = stallGc = stallOther = 0; maxStallUs = 0; }
    public readonly TimingRing UpdateUs = new();

    public Bridge(string sourceMode = "auto") { this.sourceMode = sourceMode; thread = new Thread(Run) { IsBackground = true, Name = "RLInputLab input", Priority = ThreadPriority.AboveNormal }; thread.Start(); }

    public Snapshot Snapshot => snapBox.Read();
    public Device[] Devices => devices;
    public Profile Settings { get => settings; set => settings = value; }
    public bool ForwardRumble { get => forwardRumble; set => forwardRumble = value; }
    public Device? Current { get; private set; }

    Exception Closed() => new InvalidOperationException(closedReason.Length > 0 ? "The input engine has stopped: " + closedReason : "The input engine is not running");

    void DrainCommands() { while (commands.TryDequeue(out var c)) c.Cancel(Closed()); }

    /// <summary>Queues a command for the input thread. Once that thread is gone the command is refused, and a command that slipped in while it was exiting
    /// is cancelled by whichever side sees it: the returned task always completes.</summary>
    Task<T> Post<T>(Func<T> f)
    {
        var c = new Command<T>(f);
        if (closed) { c.Cancel(Closed()); return c.Tcs.Task; }
        commands.Enqueue(c);
        if (closed) DrainCommands();
        return c.Tcs.Task;
    }

    public Task Scan() => Post(() => { ScanInternal(); return 0; });

    void ScanInternal()
    {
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
                if (d.LooksVirtual) continue;   // never offer our own virtual pad as a source
                // a virtual PlayStation pad shares the real pad's VID/PID when the source is a PlayStation pad: while it runs, only the opened source stays
                if (ctrl != null && !activePad.XInput && d.Vid == activePad.Vid && d.Pid == activePad.Pid && Current != null && !string.Equals(d.Path, Current.Path, StringComparison.OrdinalIgnoreCase)) continue;
                arr.Add(d);
            }
            devices = arr.ToArray();
        }
        finally { if (list != IntPtr.Zero) SDL.SDL_free(list); }
    }

    public Task<bool> Open(uint id) => Post(() =>
    {
        ClosePad();
        pad = SDL.SDL_OpenGamepad(id);
        if (pad == IntPtr.Zero) { error = SDL.Error(); Log.Warn("SDL_OpenGamepad failed: " + error); state = BridgeState.Error; return false; }
        joystick = SDL.SDL_GetGamepadJoystick(pad);
        Current = devices.FirstOrDefault(d => d.Id == id);
        error = ""; state = ctrl != null ? BridgeState.Active : BridgeState.Preview;
        Log.Info($"Source opened: {Current}");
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

    public Task Close() => Post(() => { StopInternal(); ClosePad(); Current = null; state = BridgeState.Idle; return 0; });

    public Task StartVirtual() => Post(() =>
    {
        if (ctrl != null) return 0;
        if (pad == IntPtr.Zero || !SDL.SDL_GamepadConnected(pad)) throw new InvalidOperationException("No connected source pad");
        state = BridgeState.Starting;
        try
        {
            ctx = new HMContext(); ctx.LoadDefaultProfiles(); ctx.InstallDriver();
            var want = wantedPad;
            var profile = ctx.GetProfile(want.ProfileId) ?? throw new InvalidOperationException(want.ProfileId + " profile missing in SDK");
            ctrl = ctx.CreateController(profile);
            activePad = want; lock (sdlGate) { touch = default; touchCounter = 0; } sendTouch = default; sendTouchCounter = 0;
            ctrl.OutputReceived += OnOutput;
            if (!want.XInput) ctrl.OutputDecoded += OnDecoded;
            rumbleOk = true; rumble.Set(0, 0); rumbleSeen = rumble.Read().Generation; rumbleSent = false;
            Warmup();
            Send(default);
            state = BridgeState.Active; error = "";
            GcGuard.Enter();
            if (DriverBoost) global::RLInputLab.DriverBoost.ApplyWithRetry();
            Log.Info($"Virtual {(activePad.Kind switch { VirtualPadKind.DualShock4 => "DualShock 4", VirtualPadKind.DualSense => "DualSense", _ => "Xbox 360" })} active ({activePad.Vid:X4}:{activePad.Pid:X4})");
        }
        catch (Exception e) { Log.Error("StartVirtual failed", e); StopInternal(); state = BridgeState.Error; error = e.Message; throw; }
        return 0;
    });

    public Task StopVirtual() => Post(() => { StopInternal(); if (state != BridgeState.Disconnected) state = pad != IntPtr.Zero ? BridgeState.Preview : BridgeState.Idle; return 0; });

    void OnOutput(HMController c, HMOutputPacket p)
    {
        // XInput rumble packet = [0, 0, low, high, 0]
        if (p.Source != HMOutputSource.XInput || p.Data.Length < 5) return;
        var d = p.Data.Span; rumble.Set(d[2], d[3]);
    }

    /// <summary>PlayStation rumble: the game sends a decoded output report; the motors are driven only when its flags say the report carries rumble.</summary>
    void OnDecoded(object? sender, HMOutputDecodedEventArgs e)
    {
        try
        {
            var f = e.Fields; if (f == null) return;
            static int I(IReadOnlyDictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : 0;
            if (VirtualPads.DecodeRumble(I(f, "validFlag0"), I(f, "leftMotor"), I(f, "rightMotor")) is { } m) rumble.Set(m.Low, m.High);
        }
        catch (Exception ex) { Log.WarnOnce("ps-rumble-decode", "PlayStation rumble report could not be read: " + ex.Message); }
    }

    /// <summary>Runs the per-iteration code a few dozen times before the pad goes live, so the JIT has compiled it and the first real iterations are not slow.</summary>
    void Warmup()
    {
        var p = settings; var s = new State(new(.3, -.2), new(-.5, .1), .2, .4, 5);
        for (int i = 0; i < 64; i++) { _ = Engine.Apply(s.L, p.Left); _ = Engine.Apply(s.R, p.Right); _ = p.LT.Apply(s.LT); _ = p.RT.Apply(s.RT); _ = EncodeWire(s); }
    }

    static Wire EncodeWire(in State s) => Wire.From(s.L.X, s.L.Y, s.R.X, s.R.Y, s.LT, s.RT, s.Buttons);

    /// <summary>Tells the source to stop vibrating (source lost, virtual pad stopped, forwarding switched off) and forgets any pending request.</summary>
    void StopRumble()
    {
        rumble.Set(0, 0); rumbleSeen = rumble.Read().Generation;
        if (rumbleSent && joystick != IntPtr.Zero) { try { SDL.SDL_RumbleJoystick(joystick, 0, 0, 0); } catch (Exception e) { Log.Handled("Stopping the rumble", e); } }
        rumbleSent = false;
    }

    void StopInternal()
    {
        var c = ctrl; ctrl = null;
        if (c != null) { GcGuard.Exit(); global::RLInputLab.DriverBoost.Restore(); }
        try { if (joystick != IntPtr.Zero) SDL.SDL_RumbleJoystick(joystick, 0, 0, 0); } catch (Exception e) { Log.Handled("Stopping the rumble", e); }
        rumble.Set(0, 0); rumbleSeen = rumble.Read().Generation; rumbleSent = false;
        try { if (c != null) { c.OutputReceived -= OnOutput; c.OutputDecoded -= OnDecoded; try { c.SubmitState(default); } catch (Exception e) { Log.Handled("Sending a neutral state before removing the virtual pad", e); } c.Dispose(); } } catch (Exception e) { Log.Error("Dispose controller", e); }
        try { ctx?.Dispose(); } catch (Exception e) { Log.Error("Dispose context", e); }
        ctx = null;
    }

    void ClosePad() { if (pad != IntPtr.Zero) { StopRumble(); lock (sdlGate) { pumpPad = IntPtr.Zero; SDL.SDL_CloseGamepad(pad); pad = IntPtr.Zero; joystick = IntPtr.Zero; } } }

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
        var v = ActivePad;
        b = ExtraButtonMap.Apply(b, extras, v.NativeExtras);
        if (v.HasTouchpad) ReadTouch(); else touch = default;
        return new(new(A(0), -A(1)), new(A(2), -A(3)), Math.Max(0, A(4)), Math.Max(0, A(5)), b);   // engine convention: Y positive = up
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

    static readonly HMButton[] map = [HMButton.A, HMButton.B, HMButton.X, HMButton.Y, HMButton.Back, HMButton.Guide, HMButton.Start,
        HMButton.LeftStick, HMButton.RightStick, HMButton.LeftBumper, HMButton.RightBumper];

    void Send(State s)
    {
        var c = ctrl; if (c == null) return;
        bool B(int n) => (s.Buttons & (1u << n)) != 0;
        var buttons = HMButton.None;
        for (int i = 0; i < map.Length; i++) if (B(i)) buttons |= map[i];
        var v = activePad;
        if (v.HasTouchpad)
        {
            if (B(ExtraButtonMap.TouchpadBit)) buttons |= HMButton.Touchpad;
            if (B(ExtraButtonMap.Misc1Bit) && (v.NativeExtras & ExtraButtonMap.Misc1) != 0) buttons |= HMButton.Misc1;
            // a PlayStation pad also reports its triggers as buttons (L2 / R2)
            if (s.LT > .12) buttons |= HMButton.LeftTriggerClick;
            if (s.RT > .12) buttons |= HMButton.RightTriggerClick;
        }
        int dx = (B(14) ? 1 : 0) - (B(13) ? 1 : 0), dy = (B(11) ? 1 : 0) - (B(12) ? 1 : 0);
        HMHat hat = (dx, dy) switch
        {
            (0, 1) => HMHat.North, (1, 1) => HMHat.NorthEast, (1, 0) => HMHat.East, (1, -1) => HMHat.SouthEast,
            (0, -1) => HMHat.South, (-1, -1) => HMHat.SouthWest, (-1, 0) => HMHat.West, (-1, 1) => HMHat.NorthWest, _ => HMHat.None,
        };
        // Engine Y is positive up; the SDK's normalized Y is positive down (verified with the v0.1.2 XInput trace).
        var state = new HMGamepadState { Axes = Axes(c, s), Buttons = buttons, Hat = hat };
        if (v.HasTouchpad)
        {
            var t = sendTouch;
            state.TouchpadFinger0Active = t.A0; state.TouchpadFinger0X = t.X0; state.TouchpadFinger0Y = t.Y0; state.TouchpadFinger0Id = t.Id0;
            state.TouchpadFinger1Active = t.A1; state.TouchpadFinger1X = t.X1; state.TouchpadFinger1Y = t.Y1; state.TouchpadFinger1Id = t.Id1;
            state.TouchpadPacketCounter = sendTouchCounter;
        }
        c.SubmitState(in state);
    }

    // StandardAxes allocates a Dictionary per call. The keys are found once by probing it with distinct values, then one dictionary is reused
    // (the SDK copies the entries on submit). If the probe does not give a clean one-to-one mapping, it simply falls back to StandardAxes.
    Dictionary<HMAxis, float>? axes; HMAxis[]? axisKeys; HMProfile? axesProfile;

    Dictionary<HMAxis, float> Axes(HMController c, State s)
    {
        float lx = U(s.L.X), ly = U(-s.L.Y), rx = U(s.R.X), ry = U(-s.R.Y), lt = (float)s.LT, rt = (float)s.RT;
        if (!ReferenceEquals(axesProfile, c.Profile)) ProbeAxes(c);
        if (axes == null || axisKeys == null) return HMGamepadStateHelpers.StandardAxes(c.Profile, lx, ly, rx, ry, lt, rt);
        axes[axisKeys[0]] = lx; axes[axisKeys[1]] = ly; axes[axisKeys[2]] = rx; axes[axisKeys[3]] = ry; axes[axisKeys[4]] = lt; axes[axisKeys[5]] = rt;
        return axes;
    }

    static float U(double x) => (float)((x + 1) * .5);

    void ProbeAxes(HMController c)
    {
        axesProfile = c.Profile; axes = null; axisKeys = null;
        try
        {
            float[] probe = [.11f, .23f, .37f, .53f, .71f, .89f];
            var d = HMGamepadStateHelpers.StandardAxes(c.Profile, probe[0], probe[1], probe[2], probe[3], probe[4], probe[5]);
            var keys = new HMAxis[6];
            for (int i = 0; i < 6; i++)
            {
                var hit = d.Where(kv => kv.Value == probe[i]).Select(kv => kv.Key).ToArray();
                if (hit.Length != 1) return;
                keys[i] = hit[0];
            }
            if (d.Count != 6 || keys.Distinct().Count() != 6) return;
            axes = d; axisKeys = keys;
        }
        catch { axes = null; axisKeys = null; }
    }

    void PumpRumble(long now, ref long lastRumble)
    {
        if (joystick == IntPtr.Zero) return;
        var (lo, hi, gen) = rumble.Read();
        if (!forwardRumble)
        {   // forwarding switched off while the pad was vibrating: stop it (the request itself is kept, so switching back on resumes it)
            if (rumbleSent) { try { SDL.SDL_RumbleJoystick(joystick, 0, 0, 0); } catch (Exception e) { Log.Handled("Stopping the rumble", e); } rumbleSent = false; }
            rumbleSeen = gen; return;
        }
        bool active = lo != 0 || hi != 0;
        if (gen == rumbleSeen && !(active && now - lastRumble > Stopwatch.Frequency * 2)) return;
        rumbleSeen = gen; lastRumble = now;
        if (!rumbleOk) return;
        bool ok = SDL.SDL_RumbleJoystick(joystick, (ushort)(lo * 257), (ushort)(hi * 257), active ? 3000u : 0u);
        if (ok) rumbleSent = active;
        else if (active) { rumbleOk = false; Log.Warn("Rumble not supported by the source: " + SDL.Error()); }
    }

    /// <summary>Native id of the input thread (0 until it runs): lets the diagnostic report measure that thread's CPU time and priority.</summary>
    public volatile uint NativeThreadId;
    /// <summary>Ask Windows to prefer one core for the input loop (see PreferredCoreState). Off by default; applied by the loop within a second.</summary>
    public volatile bool PreferredCore;
    /// <summary>What the preferred-core setting did, for the log and the diagnostic report.</summary>
    public volatile string PreferredCoreInfo = "off";

    void Run()
    {
        NativeThreadId = LoopDiagnostics.CurrentThreadId();
        var coreState = new PreferredCoreState(); bool appliedCore = false;
        int appliedPriority = InputPriority, appliedMode = LoopMode.Clamp(PerfModeLevel); SystemTuning.ApplyLoopPriority(appliedPriority);
        try
        {
            SDL.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            // Reading backend: Windows.Gaming.Input and (to a lesser degree) RawInput deliver pad states at a low, fixed rate; HIDAPI/DirectInput give every report.
            if (sourceMode == "hid") { SDL.SDL_SetHint("SDL_JOYSTICK_WGI", "0"); SDL.SDL_SetHint("SDL_JOYSTICK_RAWINPUT", "0"); }
            else if (sourceMode == "raw") { SDL.SDL_SetHint("SDL_JOYSTICK_WGI", "0"); SDL.SDL_SetHint("SDL_JOYSTICK_RAWINPUT", "1"); }
            Log.Info("SDL source mode: " + sourceMode);
            if (!SDL.SDL_Init(SDL.INIT_GAMEPAD)) throw new Exception(SDL.Error());
            initialized = true; ScanInternal(); state = BridgeState.Idle;
            Device? slotFor = null; int xslot = -1; bool sdlConnected = true; long lastSdl = 0, lostAt = 0, lastReopen = 0, lastStallLog = 0, allocEpoch = 0; PadSignature? lostSig = null;
            ReadFailureGate gate = default; bool neutralLogged = false; OutputSchedule sched = default; AutoLimiter autoLim = default; Wire lastWire = default; State lastSentState = default; var gcMark = GC.GetTotalPauseDuration();
            using var pacer = new Pacer { Yielding = LoopMode.Yield(appliedMode, appliedPriority) }; Log.Info("Pacer: " + (pacer.HighRes ? "high-resolution timer" : "Sleep fallback") + ", input priority level " + appliedPriority + ", performance mode " + appliedMode);
            long lastPublish = 0; BridgeState lastPublishedState = BridgeState.Init;
            long epoch = Stopwatch.GetTimestamp(), next = epoch, lastLoop = 0, lastRumble = 0;
            int reads = 0, changes = 0, sends = 0; double rateR = 0, rateC = 0, rateS = 0;
            State raw = default, outp = default, previous = default; bool haveRaw = false, haveSent = false;
            Wire curWire = default; bool haveOut = false; Profile? outFor = null; byte lastSentTouch = 0;     // the result for the current input and profile is kept: nothing is recomputed while neither changes
            HMController? previousCtrl = null; bool wasConnected = false;
            while (!quitting)
            {
                bool ranCommand = false;
                if (InputPriority != appliedPriority || LoopMode.Clamp(PerfModeLevel) != appliedMode)
                {
                    if (InputPriority != appliedPriority) { appliedPriority = InputPriority; SystemTuning.ApplyLoopPriority(appliedPriority); }
                    appliedMode = LoopMode.Clamp(PerfModeLevel); pacer.Yielding = LoopMode.Yield(appliedMode, appliedPriority);
                    Log.Info("Input priority level " + appliedPriority + ", performance mode " + appliedMode);
                }
                if (PreferredCore != appliedCore)
                {
                    appliedCore = PreferredCore; PreferredCoreInfo = coreState.Apply(appliedCore); Log.Info("Preferred core: " + PreferredCoreInfo);
                }
                double cmdUs = 0;
                while (commands.TryDequeue(out var cmd))
                {
                    ranCommand = true; long c0 = Stopwatch.GetTimestamp();
                    try { cmd.Run(); } catch (Exception ex) { Log.Error("command", ex); }
                    cmdUs += (Stopwatch.GetTimestamp() - c0) * 1e6 / Stopwatch.Frequency;
                    if (ctrl != null && cmdUs > 1000) break;      // active session: about 1 ms of commands per iteration, the rest waits for the next one
                }
                long now = Stopwatch.GetTimestamp(); var p = settings; bool connected = false;
                if (lastLoop != 0)
                {
                    double gap = (now - lastLoop) * 1e6 / Stopwatch.Frequency; LoopUs.Add(gap);
                    if (gap > 3000 && wasConnected && ctrl != null)
                    {
                        Interlocked.Increment(ref stallCount); if (gap > maxStallUs) maxStallUs = gap;
                        double gcMs = (GC.GetTotalPauseDuration() - gcMark).TotalMilliseconds; string cause;
                        if (cmdUs >= gap * 0.5) { Interlocked.Increment(ref stallCmd); cause = "command"; }
                        else if (gcMs * 1000 >= gap * 0.5) { Interlocked.Increment(ref stallGc); cause = "GC"; }
                        else if (iterUpdUs >= gap * 0.5) { Interlocked.Increment(ref stallSdl); cause = "SDL device update"; }
                        else if (iterSubmitUs >= gap * 0.5) { Interlocked.Increment(ref stallSubmit); cause = "submit to the virtual pad"; }
                        else if (iterRumbleUs >= gap * 0.5) { Interlocked.Increment(ref stallRumble); cause = "rumble call"; }
                        else { Interlocked.Increment(ref stallOther); cause = "other (scheduler, driver)"; }
                        if (now - lastStallLog >= Stopwatch.Frequency) { lastStallLog = now; Log.Warn($"Input loop stalled {gap / 1000:0.0} ms, cause: {cause} (commands {cmdUs / 1000:0.0} ms, SDL update {iterUpdUs / 1000:0.0} ms, submit {iterSubmitUs / 1000:0.0} ms, rumble {iterRumbleUs / 1000:0.0} ms, GC pauses in the last second {gcMs:0.0} ms, gen2 count {GC.CollectionCount(2)})"); }
                    }
                }
                lastLoop = now; iterUpdUs = iterSubmitUs = iterRumbleUs = 0;
                bool fast = false; State fastState = default;
                if (pad != IntPtr.Zero || lostAt != 0)
                {
                    if (pad != IntPtr.Zero)
                    {
                    if (!ReferenceEquals(Current, slotFor)) { slotFor = Current; xslot = XSlot(Current); gate = default; neutralLogged = false; sdlConnected = true; lastSdl = 0; }
                    if (xslot >= 0)
                    {   // XInput source: read the slot directly (µs). SDL's per-call device detection can stall the loop for milliseconds, so SDL is only polled at 4 Hz.
                        if (ctrl == null && now - lastSdl >= Stopwatch.Frequency / 4)    // never call SDL from the hot loop while the virtual pad is active: its device detection can stall for tens of ms
                        {
                            long u0 = Stopwatch.GetTimestamp();
                            SDL.SDL_UpdateGamepads(); sdlConnected = SDL.SDL_GamepadConnected(pad); lastSdl = now;
                            UpdateUs.Add(iterUpdUs = (Stopwatch.GetTimestamp() - u0) * 1e6 / Stopwatch.Frequency);
                        }
                        bool readOk = XInputNative.TryGetEx(xslot, out var xs);
                        if (readOk) { fastState = FromXInput(in xs); fast = true; }
                        else Interlocked.Increment(ref xinputFailures);
                        // Time criteria on an uninterrupted run of failures (see ReadFailureGate): hold the last state for a very short time, then neutral, then the source is lost.
                        var verdict = gate.Update(readOk, now, Stopwatch.Frequency);
                        connected = sdlConnected && verdict != ReadVerdict.Lost;
                        if (connected && !fast)
                        {
                            fast = true;
                            if (verdict == ReadVerdict.Neutral)
                            {
                                fastState = default;
                                if (!neutralLogged) { neutralLogged = true; Interlocked.Increment(ref neutralizations); Log.Warn($"XInput reads failing for more than {ReadFailureGate.NeutralAfterMs:0} ms: output neutralised until they come back"); }
                            }
                            else fastState = raw;    // a short hiccup: keep the previous state
                        }
                        if (readOk && neutralLogged) { neutralLogged = false; Log.Info("XInput reads are back"); }
                    }
                    else if (SdlPumpThread && ctrl != null)
                    {   // HID source, virtual pad running, pump option on: the pump thread updates and reads SDL; the loop only takes its latest sample
                        EnsurePump();
                        if (pumpPad != pad) pumpPad = pad;
                        pumpLoopHz = ReadRate.LoopHz(p.ReadHz); pumpMode = appliedMode;
                        var smp = pumpBox.Read();
                        if (smp.Pad == pad && smp.Seq != 0)
                        {
                            connected = smp.Connected; fast = true; fastState = smp.Raw;
                            sendTouch = smp.Touch; sendTouchCounter = smp.TouchCounter;
                        }
                        else { connected = true; fast = true; fastState = raw; }   // no sample for this pad yet: hold the last state for the few ms the pump needs
                    }
                    else
                    {
                        if (pumpPad != IntPtr.Zero) pumpPad = IntPtr.Zero;
                        long u0 = Stopwatch.GetTimestamp();
                        lock (sdlGate) { SDL.SDL_UpdateGamepads(); connected = SDL.SDL_GamepadConnected(pad); }
                        UpdateUs.Add(iterUpdUs = (Stopwatch.GetTimestamp() - u0) * 1e6 / Stopwatch.Frequency);
                    }
                    }
                    if (!connected)
                    {
                        if (ctrl != null && (lostAt == 0 || (now - lostAt) / (double)Stopwatch.Frequency < GraceSeconds))
                        {   // keep the virtual pad alive (neutral) for a few seconds and try to get the source back: the game never sees a disconnect
                            if (lostAt == 0)
                            {
                                lostAt = now; lastReopen = now; lostSig = Current?.Signature; StopRumble();
                                Log.Warn("Source lost; virtual pad kept alive for " + GraceSeconds + " s");
                                try { Send(default); } catch (Exception e) { Log.Handled("Neutral state after losing the source", e); }
                            }
                            else if (lostSig != null && now - lastReopen >= Stopwatch.Frequency / 2)
                            {
                                lastReopen = now;
                                try
                                {
                                    ClosePad(); ScanInternal();
                                    var best = devices.Where(d => d.Signature.Score(lostSig) >= 10).OrderByDescending(d => d.Signature.Score(lostSig)).FirstOrDefault();
                                    if (best != null)
                                    {
                                        pad = SDL.SDL_OpenGamepad(best.Id);
                                        if (pad != IntPtr.Zero) { joystick = SDL.SDL_GetGamepadJoystick(pad); Current = best; lostAt = 0; Log.Info("Source back: " + best); }
                                    }
                                }
                                catch (Exception ex) { Log.Warn("Reopen: " + ex.Message); }
                            }
                            haveRaw = false;
                        }
                        else
                        {
                            StopInternal(); ClosePad(); Current = null; state = BridgeState.Disconnected; haveRaw = false; lostAt = 0;
                            Log.Warn("Source disconnected; virtual output removed");
                        }
                    }
                    else if (lostAt != 0) lostAt = 0;
                }
                if (connected)
                {
                    raw = fast ? fastState : ReadDirect(); reads++;
                    bool rawChanged = !haveRaw || raw != previous;
                    if (rawChanged) { changes++; previous = raw; haveRaw = true; }
                    if (rawChanged || !haveOut || !ReferenceEquals(p, outFor))
                    {   // the engine is a pure function of the input and the profile: while both are the same, the previous result and its wire form are still right
                        long t0 = Stopwatch.GetTimestamp();
                        outp = raw with { L = Engine.Apply(raw.L, p.Left), R = Engine.Apply(raw.R, p.Right), LT = p.LT.Apply(raw.LT), RT = p.RT.Apply(raw.RT) };
                        curWire = EncodeWire(outp); haveOut = true; outFor = p;
                        CalcUs.Add((Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency);
                    }
                    if (ctrl != previousCtrl) { haveSent = false; previousCtrl = ctrl; sched.Reset(); autoLim.Reset(); }
                    if (ctrl != null)
                    {
                        // Auto: a report is sent when what would go on the wire (16-bit sticks, 8-bit triggers, buttons) differs from the last one.
                        // Fixed rate: absolute deadlines, never a burst after a late iteration. With "buttons immediate", a button change does not wait
                        // for the deadline (the analog part of that report stays what the rate limit last let through).
                        var w = curWire; bool buttonsOnly = false, due;
                        // the touchpad is not part of the wire form: a finger that moves counts as a change on its own (otherwise it would only go out with the next stick or button change)
                        bool touchChanged = activePad.HasTouchpad && sendTouchCounter != lastSentTouch;
                        if (p.OutputHz == 0)
                        {   // automatic: on change, at most OutputPolicy.AutoCap reports a second at high read rates; a button change always goes at once
                            int cap = OutputPolicy.AutoCap(p.ReadHz); long minTicks = cap > 0 ? Stopwatch.Frequency / cap : 0;
                            due = !haveSent || ((w != lastWire || touchChanged) && (autoLim.Allows(now, minTicks) || w.Buttons != lastWire.Buttons));
                        }
                        else
                        {
                            due = sched.Due(now, p.OutputHz) || !haveSent;
                            if (!due && ButtonsImmediate && w.Buttons != lastWire.Buttons) { due = true; buttonsOnly = true; }
                        }
                        if (due)
                        {
                            var toSend = buttonsOnly ? lastSentState with { Buttons = outp.Buttons } : outp;
                            long t = Stopwatch.GetTimestamp();
                            try
                            {
                                Send(toSend); SubmitUs.Add(iterSubmitUs = (Stopwatch.GetTimestamp() - t) * 1e6 / Stopwatch.Frequency); sends++;
                                if (!buttonsOnly && p.OutputHz != 0) sched.Sent(now, Stopwatch.Frequency);
                                if (p.OutputHz == 0) autoLim.Sent(now);
                                lastSentState = toSend; lastWire = buttonsOnly ? lastWire with { Buttons = w.Buttons } : w; haveSent = true; lastSentTouch = sendTouchCounter;
                            }
                            catch (Exception e) { Log.Error("Submit failed", e); StopInternal(); state = BridgeState.Error; error = e.Message; RaiseFaulted(e.Message); }
                        }
                        long r0 = Stopwatch.GetTimestamp(); PumpRumble(now, ref lastRumble); iterRumbleUs = (Stopwatch.GetTimestamp() - r0) * 1e6 / Stopwatch.Frequency;
                    }
                }
                else { raw = outp = default; haveSent = false; haveOut = false; previousCtrl = null; }
                wasConnected = connected;
                double elapsed = (now - epoch) / (double)Stopwatch.Frequency;
                if (elapsed >= 1) { rateR = reads / elapsed; rateC = changes / elapsed; rateS = sends / elapsed; reads = changes = sends = 0; epoch = now; gcMark = GC.GetTotalPauseDuration(); }
                var st = state == BridgeState.Active && ctrl == null ? BridgeState.Preview : state;
                if (now - lastPublish >= Stopwatch.Frequency / 60 || st != lastPublishedState)   // ≤ 60 snapshots/s: no allocation per loop at 8 kHz
                { snapBox.Write(new Snapshot(st, connected, ctrl != null, raw, outp, rateR, rateC, rateS, error, rumbleOk)); lastPublish = now; lastPublishedState = st; }
                if (!connected) { Thread.Sleep(15); next = Stopwatch.GetTimestamp(); continue; }
                // Effective read rate (see ReadRate.LoopHz): twice the chosen rate up to 2000 Hz, the chosen rate at 4000/8000 Hz (no cap: an 8 kHz
                // pad can deliver 8000 distinct XInput states per second). A preview (no virtual pad yet) or a hidden window only needs a trickle.
                int ro = readOverride; bool overriding = ro > 0 && now < Volatile.Read(ref overrideUntil);
                int hz = overriding ? ReadRate.LoopHz(ro) : ctrl == null ? (Background ? 60 : 250) : ReadRate.LoopHz(p.ReadHz);
                long period = Stopwatch.Frequency / hz; next += period; long cur = Stopwatch.GetTimestamp(); if (next < cur) next = cur;     // a late loop restarts from now: no catch-up burst
                pacer.SpinTicks = LoopMode.SpinTicks(appliedMode, period);
                if (!quitting) pacer.WaitUntil(next);
                if (now - allocEpoch >= Stopwatch.Frequency) { AllocBytesPerSec = GC.GetAllocatedBytesForCurrentThread() - allocBase; allocBase = GC.GetAllocatedBytesForCurrentThread(); allocEpoch = now; }
            }
            _ = wasConnected;
        }
        catch (Exception e) { Log.Error("Engine thread crashed", e); error = e.Message; state = BridgeState.Error; RaiseFaulted("The input engine crashed: " + e.Message); }
        finally
        {
            try { StopInternal(); } catch (Exception e) { Log.Error("StopInternal", e); }
            pumpPad = IntPtr.Zero; pumpQuit = true; try { pumpThread?.Join(1000); } catch (Exception e) { Log.Handled("Stopping the SDL pump thread", e); }
            try { if (initialized) { ClosePad(); SDL.SDL_Quit(); } } catch (Exception e) { Log.Error("SDL shutdown", e); }
            // Coherent final state for the UI, then refuse and cancel every command: nobody can wait on this thread any more.
            bool faulted = state == BridgeState.Error;
            snapBox.Write(new Snapshot(faulted ? BridgeState.Error : BridgeState.Idle, false, false, default, default, 0, 0, 0, error, rumbleOk));
            closedReason = error; closed = true; Thread.MemoryBarrier();
            DrainCommands();
        }
    }

    public void Dispose() { quitting = true; if (!thread.Join(3000)) Log.Warn("Engine thread did not stop within 3 s"); }
}
