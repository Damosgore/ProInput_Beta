using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HIDMaestro;
namespace ProInput;

/// <summary>Bridge, the virtual pad side: starting and stopping the HIDMaestro pad, what the game sends back to it, and submitting states to it.</summary>
internal sealed partial class Bridge
{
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
            ctrl = ctx.CreateController(profile); ownToken = $"HM_{ctrl.TransportIndex:D4}";
            activePad = want; lock (sdlGate) { touch = default; touchCounter = 0; } sendTouch = default; sendTouchCounter = 0;
            ctrl.OutputReceived += OnOutput;
            if (!want.XInput) ctrl.OutputDecoded += OnDecoded;
            rumbleOk = true; rumble.Set(0, 0); rumbleSeen = rumble.Read().Generation; rumbleSent = false;
            Warmup();
            Send(default);
            state = BridgeState.Active; error = "";
            GcGuard.Enter();
            if (DriverBoost) global::ProInput.DriverBoost.ApplyWithRetry();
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

    /// <summary>The virtual pad that runs now, as Windows names it ("" = none).</summary>
    volatile string ownToken = "";
    /// <summary>Virtual pads present besides the one that runs: left by an earlier run, or another program's (see OtherOwner).</summary>
    public List<VirtualNode> Ghosts() { string own = ownToken; return [.. DevNode.VirtualPads().Where(v => !v.Token.Equals(own, StringComparison.OrdinalIgnoreCase))]; }
    /// <summary>Another running program that makes virtual pads with the same driver, seen at the last cleanup: nothing is removed by force then, its pads would go too. "" = none.</summary>
    public static string OtherOwner { get; private set; } = "";

    /// <summary>Removes the virtual pads left by earlier runs: games still see them, and ProInput could take one for the real pad. The driver's own cleanup only takes those whose program it can still name.
    /// A pad left when the PC is switched off, or by a crash followed by a restart, comes back with Windows without that name, and stayed for ever: one more each time. When no other program uses the driver,
    /// whatever is left is ours to remove. Never call it while a virtual pad runs. Returns how many are left.</summary>
    public static int RemoveLeftovers()
    {
        try
        {
            if (!Components.IsHidMaestroDriverInstalled()) return 0;
            var before = DevNode.VirtualPads(); var sw = Stopwatch.StartNew(); OtherOwner = "";
            HMContext.RemoveAllVirtualControllers(HMCleanupScope.Orphaned, preserveInstall: true);
            var left = DevNode.VirtualPads();
            if (left.Count > 0)
            {
                var others = HMUninstall.Preview().RunningPrograms.Where(p => p.ProcessId != Environment.ProcessId).ToList();
                if (others.Count > 0) OtherOwner = string.Join(", ", others.Select(p => p.ImagePath is { } f ? Path.GetFileName(f) : "PID " + p.ProcessId));
                else { HMContext.RemoveAllVirtualControllers(HMCleanupScope.Everything, preserveInstall: true); left = DevNode.VirtualPads(); }
            }
            if (before.Count > 0) Log.Warn($"Virtual pads left by an earlier run: {before.Count} found, {left.Count} still there after the cleanup ({sw.ElapsedMilliseconds} ms){(OtherOwner == "" ? "" : ", in use by " + OtherOwner)}" + string.Concat(before.Select(i => "\n    " + i)));
            return left.Count;
        }
        catch (Exception e) { Log.Handled("Removing virtual pads left by an earlier run", e); return DevNode.VirtualPads().Count; }
    }

    /// <summary>The same, during a run: the virtual pad and everything SDL holds are let go first (SDL opens every PlayStation pad, the ones left behind too).</summary>
    public async Task<int> RemoveLeftoversNow() { await CloseAll(); return await Post(RemoveLeftovers); }

    /// <summary>Stops and removes the virtual pad. <paramref name="reopen"/>: the source is still wanted afterwards (preview).
    /// SDL opens every PlayStation pad it sees, ProInput's own virtual one included, and Windows does not remove a device that a program holds open: the removal
    /// waited 5 s for this very thread to let go, gave up, left the pad behind and the next activation added another one. So SDL lets go of everything first.</summary>
    void StopInternal(bool reopen = true)
    {
        var c = ctrl; ctrl = null;
        bool letGo = c != null && !activePad.XInput && initialized && !sdlDown; var source = pad != IntPtr.Zero ? Current : null;
        if (letGo)
        {
            try { ClosePad(); lock (sdlGate) SDL.SDL_QuitSubSystem(SDL.INIT_GAMEPAD); sdlDown = true; } catch (Exception e) { Log.Handled("Closing SDL before removing the virtual pad", e); }
        }
        if (c != null) { GcGuard.Exit(); global::ProInput.DriverBoost.Restore(); }
        try { if (joystick != IntPtr.Zero) SDL.SDL_RumbleJoystick(joystick, 0, 0, 0); } catch (Exception e) { Log.Handled("Stopping the rumble", e); }
        rumble.Set(0, 0); rumbleSeen = rumble.Read().Generation; rumbleSent = false;
        try { if (c != null) { c.OutputReceived -= OnOutput; c.OutputDecoded -= OnDecoded; try { c.SubmitState(default); } catch (Exception e) { Log.Handled("Sending a neutral state before removing the virtual pad", e); } c.Dispose(); } } catch (Exception e) { Log.Error("Dispose controller", e); }
        try { ctx?.Dispose(); } catch (Exception e) { Log.Error("Dispose context", e); }
        ctx = null; ownToken = "";
        if (c != null && DevNode.VirtualPads() is { Count: > 0 } left) Log.Warn("The virtual pad is still there after its removal, another program (Steam, a game) holds it open; it goes at the next start of ProInput, or with \"Fix automatically\":" + string.Concat(left.Select(i => "\n    " + i)));
        if (!letGo) return;
        if (!reopen || quitting || source == null) return;
        Device? again = null;
        for (int i = 0; i < 6 && again == null; i++)
        {
            if (i > 0) Thread.Sleep(100);      // SDL may need a moment to list everything again
            ScanInternal(); again = devices.FirstOrDefault(d => string.Equals(d.Path, source.Path, StringComparison.OrdinalIgnoreCase));
        }
        if (again == null) { Log.Info("The source is not back after the virtual pad was removed"); Current = null; return; }
        pad = SDL.SDL_OpenGamepad(again.Id);
        if (pad == IntPtr.Zero) { Log.Warn("Source not reopened: " + SDL.Error()); Current = null; return; }
        joystick = SDL.SDL_GetGamepadJoystick(pad); Current = again;
    }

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
}
