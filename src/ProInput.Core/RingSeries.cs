namespace ProInput;

/// <summary>What became of a measurement given to a RingSeries.</summary>
public enum RingOutcome
{
    /// <summary>Kept, it counts in the average.</summary>
    Kept,
    /// <summary>Not usable (see AsymResult.Verdict): nothing changes.</summary>
    Refused,
    /// <summary>The circle is clearly larger or smaller than the ones before: another ring, whose average with them would mean nothing. Nothing changes.</summary>
    OtherRing,
    /// <summary>The correction is already applied: this one only tells what is left, it does not join the average.</summary>
    Check,
}

/// <summary>The measurements of one stick with the spacer ring taken off and put back between them, from the first one until the correction is applied and checked.</summary>
public sealed class RingSeries
{
    /// <summary>Measurements asked for: one alone mixes the stick's own shape with the way the ring sits.</summary>
    public const int Wanted = 3;
    /// <summary>Largest change of the mean radius, in share of the full travel, that putting the same ring back can explain.</summary>
    public const double SameRing = .06;

    readonly List<StickAsym> items = []; readonly List<double[]> traces = [];
    public IReadOnlyList<StickAsym> Items => items;
    /// <summary>Outline of each kept measurement, in the same order, for the drawing.</summary>
    public IReadOnlyList<double[]> Traces => traces;
    public int Count => items.Count;
    public bool Complete => Count >= Wanted;
    /// <summary>The average is in use on the pad.</summary>
    public bool Applied { get; private set; }
    public StickAsym? Mean { get; private set; }
    public double Disagreement => StickAsym.Disagreement(items);
    /// <summary>The measurements contradict each other nearly as much as the asymmetry they found.</summary>
    public bool Doubtful => Count > 1 && Disagreement > Mean!.Asymmetry * .6;
    public bool CanApply => !Applied && Mean is { Valid: true };

    /// <summary><paramref name="corrected"/>: a correction is acting on this stick now.</summary>
    public RingOutcome Add(AsymResult r, bool corrected)
    {
        if (!r.Usable) return RingOutcome.Refused;
        if (Applied && corrected) return RingOutcome.Check;
        if (Mean != null && Math.Abs(r.Fit.R - Mean.R) > SameRing) return RingOutcome.OtherRing;
        Applied = false;      // the correction was switched off or deleted since: the series goes on
        items.Add(r.Fit); traces.Add(r.Fit.Outline(72)); Mean = StickAsym.Average(items);
        return RingOutcome.Kept;
    }

    public void MarkApplied() => Applied = Count > 0;
    public void Clear() { items.Clear(); traces.Clear(); Mean = null; Applied = false; }
}
