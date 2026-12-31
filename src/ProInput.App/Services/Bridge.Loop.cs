using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HIDMaestro;
namespace ProInput;

/// <summary>Bridge, the input loop itself (the input thread): commands, read → engine → send, pacing, and its statistics.</summary>
internal sealed partial class Bridge
{
    /// <summary>Native id of the input thread (0 until it runs): lets the diagnostic report measure that thread's CPU time and priority.</summary>
    public volatile uint NativeThreadId;
    /// <summary>Ask Windows to prefer one core for the input loop (see PreferredCoreState). Off by default; applied by the loop within a second.</summary>
    public volatile bool PreferredCore;
    /// <summary>What the preferred-core setting did, for the log and the diagnostic report.</summary>
    public volatile string PreferredCoreInfo = "off";

    static Vec Filter(StickFilterRun run, double at, Vec v, StickCal c) => c.Filter is { On: true } f ? run.Feed(at, v, f, new(c.X?.Center ?? 0, c.Y?.Center ?? 0)) : v;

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
            RemoveLeftovers();      // before SDL starts: it would open a virtual PlayStation pad left by an earlier run, and an open pad cannot be removed
            if (!SDL.SDL_Init(SDL.INIT_GAMEPAD)) throw new Exception(SDL.Error());
            initialized = true; ScanInternal(); state = BridgeState.Idle;
            Device? slotFor = null; int xslot = -1; bool sdlConnected = true; long lastSdl = 0, lostAt = 0, lastReopen = 0, lastStallLog = 0, allocEpoch = 0; PadSignature? lostSig = null;
            ReadFailureGate gate = default; bool neutralLogged = false; OutputSchedule sched = default; AutoLimiter autoLim = default; Wire lastWire = default; State lastSentState = default; var gcMark = GC.GetTotalPauseDuration();
            using var pacer = new Pacer { Yielding = LoopMode.Yield(appliedMode, appliedPriority) }; Log.Info("Pacer: " + (pacer.HighRes ? "high-resolution timer" : "Sleep fallback") + ", input priority level " + appliedPriority + ", performance mode " + appliedMode);
            long lastPublish = 0, lastWatch = 0; BridgeState lastPublishedState = BridgeState.Init;
            long epoch = Stopwatch.GetTimestamp(), next = epoch, lastLoop = 0, lastRumble = 0;
            int reads = 0, changes = 0, sends = 0; double rateR = 0, rateC = 0, rateS = 0;
            State raw = default, outp = default, previous = default, source = default;      // source = as read, raw = without the buttons taken by a shortcut
            var gate2 = new ShortcutGate(); StickFilterRun filterL = new(), filterR = new(); PadCal? filterFor = null; Vec fedL = default, fedR = default; bool haveRaw = false, haveSent = false;
            Wire curWire = default; bool haveOut = false; Profile? outFor = null; byte lastSentTouch = 0;     // the result for the current input and profile is kept: nothing is recomputed while neither changes
            HMController? previousCtrl = null; bool wasConnected = false;
            while (!quitting)
            {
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
                    long c0 = Stopwatch.GetTimestamp();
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
                        if (readOk) { fastState = FromXInputRemapped(in xs); fast = true; }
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
                            else fastState = source;    // a short hiccup: keep the previous state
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
                        else { connected = true; fast = true; fastState = source; }   // no sample for this pad yet: hold the last state for the few ms the pump needs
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
                            StopInternal(false); ClosePad(); Current = null; state = BridgeState.Disconnected; haveRaw = false; lostAt = 0;
                            Log.Warn("Source disconnected; virtual output removed");
                        }
                    }
                    else if (lostAt != 0) lostAt = 0;
                }
                if (connected)
                {
                    raw = source = fast ? fastState : ReadDirect(); reads++;
                    // a profile shortcut looks at the real buttons, remapped or not; the direction it hides is hidden from the remapping too
                    uint moved = raw.Remaps & ExtraButtonMap.Usual, sentButtons = gate2.Feed(raw.Buttons | moved, shortcuts, out int shortcut); if (sentButtons != (raw.Buttons | moved)) raw = raw with { Buttons = sentButtons & ~moved, Remaps = raw.Remaps & (sentButtons | ~ExtraButtonMap.Usual) };
                    if (shortcut >= 0) RaiseShortcut(shortcuts.Profile(shortcut));
                    bool rawChanged = !haveRaw || raw != previous;
                    if (rawChanged) { changes++; previous = raw; haveRaw = true; Tap.Write(raw.L, raw.R, now); }
                    // the optional filters: the only stage that remembers earlier positions, so it runs once per reading, never again for a mere change of settings
                    var cal = Volatile.Read(ref calibration); bool filterDue = rawChanged || filterL.Busy || filterR.Busy;
                    if (!ReferenceEquals(cal, filterFor)) { filterFor = cal; filterL.Reset(); filterR.Reset(); filterDue = true; }
                    if (filterDue)
                    {
                        double at = now / (double)Stopwatch.Frequency; var (wasL, wasR) = (fedL, fedR); fedL = Filter(filterL, at, raw.L, cal.Left); fedR = Filter(filterR, at, raw.R, cal.Right);
                        if (fedL != wasL || fedR != wasR) haveOut = false;
                    }
                    if (rawChanged || !haveOut || !ReferenceEquals(p, outFor))
                    {   // the engine is a pure function of the filtered input and the profile: while both are the same, the previous result and its wire form are still right
                        long t0 = Stopwatch.GetTimestamp();
                        outp = raw with { L = Engine.Apply(fedL, p.Left), R = Engine.Apply(fedR, p.Right), LT = p.LT.Apply(raw.LT), RT = p.RT.Apply(raw.RT) };
                        curWire = EncodeWire(outp); haveOut = true; outFor = p;
                        CalcUs.Add((Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency);
                    }
                    // remapped buttons: what they press on the virtual pad, and on the keyboard and mouse; the cached engine result is left as it is
                    var sendOut = outp; var sendWire = curWire; var rcfg = Remap; PressKeys(ctrl == null || HoldKeys ? 0 : raw.Remaps, rcfg);
                    if (raw.Remaps != 0 && rcfg.Pressed(raw.Remaps) is var put && put != 0)
                    {
                        sendOut = outp with { Buttons = outp.Buttons | (put & (ExtraButtonMap.Usual | ExtraButtonMap.Touchpad)), LT = (put & 1u << PadButtons.OutLT) != 0 ? 1 : outp.LT, RT = (put & 1u << PadButtons.OutRT) != 0 ? 1 : outp.RT };
                        sendWire = EncodeWire(sendOut);
                    }
                    if (watchers != 0 && now - lastWatch >= Stopwatch.Frequency / 250) { watchBox.Write((source.Remaps == 0 ? source : source with { Buttons = source.Buttons | source.Remaps & ExtraButtonMap.Usual, LT = (source.Remaps & 1u << PadButtons.LeftTrigger) != 0 ? 1 : source.LT, RT = (source.Remaps & 1u << PadButtons.RightTrigger) != 0 ? 1 : source.RT }, sendOut)); lastWatch = now; }      // for the picture in OBS, only while a page asks for it
                    if (ctrl != previousCtrl) { haveSent = false; previousCtrl = ctrl; sched.Reset(); autoLim.Reset(); }
                    if (ctrl != null)
                    {
                        // Auto: a report is sent when what would go on the wire (16-bit sticks, 8-bit triggers, buttons) differs from the last one.
                        // Fixed rate: absolute deadlines, never a burst after a late iteration. With "buttons immediate", a button change does not wait
                        // for the deadline (the analog part of that report stays what the rate limit last let through).
                        var w = sendWire; bool buttonsOnly = false, due;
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
                            var toSend = buttonsOnly ? lastSentState with { Buttons = sendOut.Buttons } : sendOut;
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
                else { PressKeys(0, RemapConfig.Off); raw = source = outp = default; haveSent = false; haveOut = false; previousCtrl = null; }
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
            keySender.Dispose();
            try { StopInternal(false); } catch (Exception e) { Log.Error("StopInternal", e); }
            pumpPad = IntPtr.Zero; pumpQuit = true; try { pumpThread?.Join(1000); } catch (Exception e) { Log.Handled("Stopping the SDL pump thread", e); }
            try { if (initialized) { ClosePad(); SDL.SDL_Quit(); } } catch (Exception e) { Log.Error("SDL shutdown", e); }
            // Coherent final state for the UI, then refuse and cancel every command: nobody can wait on this thread any more.
            bool faulted = state == BridgeState.Error;
            snapBox.Write(new Snapshot(faulted ? BridgeState.Error : BridgeState.Idle, false, false, default, default, 0, 0, 0, error, rumbleOk));
            closedReason = error; closed = true; Thread.MemoryBarrier();
            DrainCommands();
        }
    }
}
