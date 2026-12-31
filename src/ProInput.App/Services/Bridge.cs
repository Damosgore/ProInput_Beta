using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HIDMaestro;
namespace ProInput;

public readonly record struct State(Vec L, Vec R, double LT, double RT, uint Buttons, uint Remaps = 0);      // Remaps: the remapped buttons that are held, by the place of the real button (never sent)
public record Device(uint Id, string Name, string Path, ushort Vid, ushort Pid)
{
    public PadSignature Signature => new(Vid, Pid, Name);
    public bool LooksVirtual => DeviceRestart.IsVirtualPath(Path);
    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? $"{Vid:X4}:{Pid:X4}" : $"{Name}  ({Vid:X4}:{Pid:X4})";
}

public enum BridgeState { Init, Idle, Preview, Starting, Active, Disconnected, Error }

public readonly record struct Snapshot(BridgeState State, bool Connected, bool Virtual, State Raw, State Output,
    double Reads, double Changes, double Submits, string Error, bool RumbleAvailable);

/// <summary>Owns the input thread: SDL3 read → Engine → HIDMaestro virtual pad. All SDL and driver calls happen on that thread, except with the expert option
/// "SDL read in a separate thread" (SdlPumpThread): then a second thread updates and reads an HID source while a virtual pad runs, under the lock sdlGate.
/// Split by theme: this file (state, commands), Bridge.Source.cs, Bridge.Virtual.cs, Bridge.Rumble.cs, Bridge.Loop.cs.</summary>
internal sealed partial class Bridge : IDisposable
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
    /// <summary>SDL's gamepad subsystem was shut down by CloseAll or by the end of a virtual PlayStation pad; the next scan starts it again.</summary>
    bool sdlDown;
    // SDL gives new ids each time it starts again: the path of every id ever listed lets an older one still be opened. And which HID paths belong to a virtual pad.
    readonly Dictionary<uint, string> seenIds = []; readonly Dictionary<string, bool> virtualPaths = new(StringComparer.OrdinalIgnoreCase);
    volatile bool forwardRumble = true;
    // which pad the games see (set before StartVirtual) and where the extra buttons go
    volatile VirtualPadInfo wantedPad = VirtualPads.Xbox360; VirtualPadInfo activePad = VirtualPads.Xbox360;
    volatile ExtraButtons extras = ExtraButtons.None;
    public VirtualPadInfo VirtualPad { get => wantedPad; set => wantedPad = value ?? VirtualPads.Xbox360; }
    public ExtraButtons Extras { get => extras; set => extras = value ?? ExtraButtons.None; }
    /// <summary>The pad type the running virtual pad presents (the wanted one when none is running).</summary>
    public VirtualPadInfo ActivePad => ctrl != null ? activePad : wantedPad;
    // a profile chosen from the pad (see ShortcutGate): the loop only knows which button stands for which profile
    volatile ShortcutMap shortcuts = ShortcutMap.Empty;
    public ShortcutMap Shortcuts { get => shortcuts; set => shortcuts = value ?? ShortcutMap.Empty; }
    /// <summary>A profile shortcut was pressed on the pad (raised on a pool thread, with the profile's id).</summary>
    public event Action<string>? ShortcutPressed;
    void RaiseShortcut(string profile) => ThreadPool.QueueUserWorkItem(_ => { try { ShortcutPressed?.Invoke(profile); } catch (Exception e) { Log.Handled("Profile shortcut", e); } });
    /// <summary>Short vibrations of the real pad, as many as the number of the profile (while the virtual pad runs).</summary>
    public void Pulse(int times) => pulseWanted = times;
    volatile int pulseWanted;
    /// <summary>All positions of the sticks for a measurement on screen; one at a time.</summary>
    public StickFeed Feed => feed ??= new(this);
    StickFeed? feed;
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

    public Bridge(string sourceMode = "auto") { this.sourceMode = sourceMode; thread = new Thread(Run) { IsBackground = true, Name = "ProInput input", Priority = ThreadPriority.AboveNormal }; thread.Start(); }

    public Snapshot Snapshot => snapBox.Read();
    public Device[] Devices => devices;
    readonly object profileGate = new(); Profile profile = Profile.Default; PadCal calibration = PadCal.Empty;
    /// <summary>The working profile, without any calibration. The loop runs on "settings": this profile with the pad's calibration laid over it.</summary>
    public Profile Settings { get => Volatile.Read(ref profile); set { lock (profileGate) { profile = value; Combine(); } } }
    /// <summary>What was measured on the connected pad (centre, range, asymmetry), whatever the profile.</summary>
    public PadCal Calibration { get => Volatile.Read(ref calibration); set { lock (profileGate) { calibration = value; Combine(); } } }
    void Combine() { var p = calibration.ApplyTo(profile); settings = p.Valid ? p : profile; }
    /// <summary>Raised on the input thread right after a pad was opened, before it is read, with the serial number SDL knows (often none).</summary>
    public event Action<Device, string?>? SourceOpened;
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

    public void Dispose() { quitting = true; if (!thread.Join(10000)) Log.Warn("Engine thread did not stop within 10 s"); }
}
