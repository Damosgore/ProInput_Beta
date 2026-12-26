using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HIDMaestro;
namespace ProInput;

/// <summary>Bridge, rumble: forwarding what the game asks the virtual pad to the physical pad, and stopping it.</summary>
internal sealed partial class Bridge
{
    /// <summary>Tells the source to stop vibrating (source lost, virtual pad stopped, forwarding switched off) and forgets any pending request.</summary>
    void StopRumble()
    {
        rumble.Set(0, 0); rumbleSeen = rumble.Read().Generation;
        if ((rumbleSent || pulses.Active) && joystick != IntPtr.Zero) { try { SDL.SDL_RumbleJoystick(joystick, 0, 0, 0); } catch (Exception e) { Log.Handled("Stopping the rumble", e); } }
        rumbleSent = false; pulses.Stop(); pulseWanted = 0;
    }

    readonly PulseTrain pulses = new(Stopwatch.Frequency);
    void PumpRumble(long now, ref long lastRumble)
    {
        if (joystick == IntPtr.Zero) return;
        var (lo, hi, gen) = rumble.Read();
        if (pulseWanted is > 0 and var times) { pulseWanted = 0; if (rumbleSent || pulses.Active) SDL.SDL_RumbleJoystick(joystick, 0, 0, 0); pulses.Start(rumbleOk ? times : 0, now, rumbleSent); }
        if (pulses.Active)
        {   // SDL is not polled for an XInput pad, so its own time limit would never stop it: stopped here
            if (pulses.Step(now) is not { } on) return;
            if (on) { if (!SDL.SDL_RumbleJoystick(joystick, 0x7000, 0x9000, 1000)) pulses.Stop(); else return; }
            else SDL.SDL_RumbleJoystick(joystick, 0, 0, 0);
            if (pulses.Active) return;
            rumbleSent = false; rumbleSeen = gen - 1;      // then what the game asks for, if anything
        }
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
}
