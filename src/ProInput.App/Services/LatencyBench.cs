using System.Diagnostics;
using HIDMaestro;
namespace ProInput;

public sealed record LatencyResult(int Count, Dist Direct, Dist Via, Dist Added, double[] AddedUs, int SlotDirect, int SlotVia, int Gc0 = 0, int Gc1 = 0, int Gc2 = 0, double GcPauseMs = 0, int Stalls = 0, double MaxStallMs = 0, int BoostedHosts = 0)
{
    /// <summary>Time between two iterations of the input loop during the test only.</summary>
    public Dist? Loop { get; init; }
    /// <summary>The settings and power state the test ran with, for the exported file.</summary>
    public string Conditions { get; init; } = "";
}

/// <summary>
/// Loopback latency test. A virtual "test pad" A (HIDMaestro) is driven by us; the app reads A as if it were the physical pad and produces its usual
/// virtual pad B. A tight XInput polling loop in another process (what a game is, see LatencyObserver) timestamps when A changes and when B changes:
///   Direct = A change visible via XInput, Via = B change visible, Added = Via − Direct = what this software adds for a game.
/// Not included: the physical pad's USB polling, the game's own processing, display latency.
/// </summary>
internal static class LatencyBench
{
    const int Warmup = 20;

    static HMGamepadState State(HMController c, float lx) => new()
    {
        Axes = HMGamepadStateHelpers.StandardAxes(c.Profile, leftStickX: lx, leftStickY: .5f, rightStickX: .5f, rightStickY: .5f, leftTrigger: 0f, rightTrigger: 0f),
        Buttons = HMButton.None, Hat = HMHat.None,
    };

    static double Us(long ticks) => ticks * 1e6 / Stopwatch.Frequency;

    static int Lx(int slot) => XInputNative.TryGet(slot, out var s) ? s.Pad.LX : 0;

    /// <summary>Which XInput slot reacts when A jumps? Slots in <paramref name="exclude"/> are ignored.</summary>
    static int FindSlot(HMController a, HMGamepadState neutral, HMGamepadState pressed, params int[] exclude)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            a.SubmitState(in neutral); Thread.Sleep(150);
            var before = new int[4]; for (int i = 0; i < 4; i++) before[i] = Lx(i);
            a.SubmitState(in pressed); Thread.Sleep(250);
            for (int i = 0; i < 4; i++) if (!exclude.Contains(i) && Math.Abs(Lx(i) - before[i]) > 16000) { a.SubmitState(in neutral); Thread.Sleep(100); return i; }
        }
        return -1;
    }

    /// <summary>Runs the whole test. <paramref name="startOutput"/> must open the test pad as the source and start the app's virtual output.</summary>
    public static async Task<LatencyResult> RunAsync(Bridge bridge, int samples, IProgress<(int Done, int Total)>? progress, Func<Task> startOutput,
        Func<Device, Task<bool>> openSource, CancellationToken ct)
    {
        HMContext? ctx = null; HMController? a = null;
        try
        {
            await bridge.Scan();
            var known = bridge.Devices.Select(d => d.Id).ToHashSet();

            ctx = new HMContext(); ctx.LoadDefaultProfiles(); ctx.InstallDriver();
            var profile = ctx.GetProfile("xbox-360-wired") ?? throw new InvalidOperationException("xbox-360-wired profile missing");
            a = ctx.CreateController(profile);
            var neutral = State(a, .5f); var pressed = State(a, 1f);
            a.SubmitState(in neutral);

            // the test pad appears as a new device for SDL
            Device? src = null;
            for (int i = 0; i < 40 && src == null; i++)
            {
                await Task.Delay(250, ct); await bridge.Scan();
                src = bridge.Devices.FirstOrDefault(d => !known.Contains(d.Id));
            }
            if (src == null) throw new InvalidOperationException("Test pad not seen by the input layer");
            if (!await openSource(src)) throw new InvalidOperationException("Cannot open the test pad");
            await startOutput();      // creates B
            await Task.Delay(800, ct);

            int slotA = -1, slotB = -1;
            // both pads move when A does (B follows it): the source's own slot tells which is A, not the order of the slots, which Windows gives out as it likes
            slotA = Bridge.XSlotOf(src); if (slotA < 0) slotA = await Task.Run(() => FindSlot(a, neutral, pressed), ct);
            if (slotA < 0) throw new InvalidOperationException("XInput slot of the test pad not found");
            slotB = await Task.Run(() => FindSlot(a, neutral, pressed, slotA), ct);
            if (slotB < 0) throw new InvalidOperationException("XInput slot of the emulated pad not found");
            Log.Info($"Latency test: direct slot {slotA}, emulated slot {slotB}");

            int boosted = bridge.DriverBoost ? DriverBoost.Apply() : 0;       // same conditions as real use
            bridge.ResetStalls();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); var pause0 = GC.GetTotalPauseDuration();
            var direct = new List<double>(); var via = new List<double>(); var added = new List<double>();
            using var observer = await Task.Run(() => new LatencyObserver(slotA, slotB), ct);
            if (!await Task.Run(() => observer.WaitReady(15000), ct)) throw new InvalidOperationException("The latency observer did not start");
            bridge.LoopUs.Clear();
            var tcs = new TaskCompletionSource();
            var th = new Thread(() =>
            {
                try
                {
                    var rnd = new Random(1234);
                    int total = samples + Warmup, ok = 0;
                    for (int n = 0; n < total && !ct.IsCancellationRequested; n++)
                    {
                        a.SubmitState(in neutral);
                        long limit = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 5;
                        while (!observer.Neutral && Stopwatch.GetTimestamp() < limit) Thread.Sleep(1);
                        // random idle gap so the test does not lock onto the software's loop phase; mostly slept (this process must stay as quiet as in a game), the end
                        // is spun because a sleep always ends on the system's own clock
                        Thread.Sleep(3 + rnd.Next(8));
                        long until = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * rnd.NextDouble() * 0.0015);
                        while (Stopwatch.GetTimestamp() < until) { }

                        long t0 = Stopwatch.GetTimestamp(), stop = t0 + Stopwatch.Frequency / 10; (long A, long B)? seen = null;
                        a.SubmitState(in pressed);
                        while ((seen = observer.Pressed) == null && Stopwatch.GetTimestamp() < stop) Thread.Sleep(1);
                        if (seen is { } t && n >= Warmup)
                        {
                            direct.Add(Us(t.A - t0)); via.Add(Us(t.B - t0)); added.Add(Us(t.B - t.A)); ok++;
                            if (ok % 10 == 0) progress?.Report((ok, samples));
                        }
                    }
                    tcs.SetResult();
                }
                catch (Exception e) { tcs.SetException(e); }
            }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "ProInput latency" };
            th.Start();
            await tcs.Task;
            var loopGaps = Stats.Summarize(bridge.LoopUs.Snapshot());
            if (LatencyPairs.Reversed(added))
            {   // B cannot change before A, which it copies
                Log.Warn($"Latency test: the two pads were taken for each other (slots {slotA} and {slotB}), result put the right way round");
                (direct, via) = (via, direct); added = [.. added.Select(x => -x)]; (slotA, slotB) = (slotB, slotA);
            }
            if (added.Count < 20) throw new InvalidOperationException("Too few valid samples (" + added.Count + ")");
            return new LatencyResult(added.Count, Stats.Summarize(direct), Stats.Summarize(via), Stats.Summarize(added), [.. added], slotA, slotB,
                GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2, (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds,
                bridge.Stalls.Count, bridge.Stalls.MaxUs / 1000, boosted) { Loop = loopGaps };
        }
        finally
        {
            try { a?.SubmitState(default); } catch (Exception e) { Log.Handled("Latency test: neutral state", e); }
            try { a?.Dispose(); } catch (Exception e) { Log.Handled("Latency test: removing its pad", e); }
            try { ctx?.Dispose(); } catch (Exception e) { Log.Handled("Latency test: closing HIDMaestro", e); }
        }
    }
}
