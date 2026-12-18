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
            ctrl = ctx.CreateController(profile);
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

    void StopInternal()
    {
        var c = ctrl; ctrl = null;
        if (c != null) { GcGuard.Exit(); global::ProInput.DriverBoost.Restore(); }
        try { if (joystick != IntPtr.Zero) SDL.SDL_RumbleJoystick(joystick, 0, 0, 0); } catch (Exception e) { Log.Handled("Stopping the rumble", e); }
        rumble.Set(0, 0); rumbleSeen = rumble.Read().Generation; rumbleSent = false;
        try { if (c != null) { c.OutputReceived -= OnOutput; c.OutputDecoded -= OnDecoded; try { c.SubmitState(default); } catch (Exception e) { Log.Handled("Sending a neutral state before removing the virtual pad", e); } c.Dispose(); } } catch (Exception e) { Log.Error("Dispose controller", e); }
        try { ctx?.Dispose(); } catch (Exception e) { Log.Error("Dispose context", e); }
        ctx = null;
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
