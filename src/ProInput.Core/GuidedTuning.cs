namespace ProInput;

/// <summary>The answers of the guided tuning, and the cautious values of "I don't know". Chosen by ProInput: starting points, not measures.</summary>
public static class GuidedTuning
{
    public const double Precise = 1.35, Reactive = .8, SafeDead = .05, SafeAnti = .03;

    /// <summary>Smallest dead zone, in steps of 0.5 %, that hides what a released stick still reads, with room for the next time it comes back a little further.</summary>
    public static double DeadFor(double rest) => rest < .001 ? 0 : Math.Min(.3, Math.Ceiling((rest * 1.3 + .005) * 200 - 1e-9) / 200);

    /// <summary>0 = precise (gentle near the centre), 1 = neutral, 2 = reactive.</summary>
    public static Stick WithFeel(Stick s, int feel) => s with { CurveType = CurveKind.Power, Curve = feel switch { 0 => Precise, 2 => Reactive, _ => 1 } };

    /// <summary>0 = circular, 1 = hybrid, 2 = square, 3 = cross.</summary>
    public static Stick WithShape(Stick s, int shape) => shape switch
    {
        1 => s with { Shape = Inner.Radial, Gate = Outer.SquircleSquare }, 2 => ShapePresets.With(s, ShapePreset.Square), 3 => ShapePresets.With(s, ShapePreset.Cross), _ => ShapePresets.With(s, ShapePreset.Circular),
    };
    public static int ShapeOf(Stick s) => s is { Shape: Inner.Radial, Gate: Outer.SquircleSquare or Outer.EllipticalSquare } ? 1 : ShapePresets.Of(s) switch { ShapePreset.Circular => 0, ShapePreset.Square => 2, ShapePreset.Cross => 3, _ => -1 };
}
