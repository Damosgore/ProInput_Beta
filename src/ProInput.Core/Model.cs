using System.Text.Json;
using System.Text.Json.Serialization;
namespace ProInput;

public enum Inner { Radial, Square, Axial }
/// <summary>SquircleSquare = progressive circle-to-square that keeps every angle (FG-squircular mapping). EllipticalSquare is the 0.9.2 name of an angle-shifting
/// variant: profiles saved with it still load and now use SquircleSquare.</summary>
public enum Outer { Native, Circle, Square, SquircleSquare, EllipticalSquare }

public readonly record struct Vec(double X, double Y);

/// <summary>Calibration of one axis: minimum, centre and maximum as read from the device (-1..1).</summary>
public record AxisCal(double Min = -1, double Center = 0, double Max = 1)
{
    [JsonIgnore] public bool Valid => double.IsFinite(Min) && double.IsFinite(Center) && double.IsFinite(Max)
        && Min >= -1 && Max <= 1 && Center - Min > .05 && Max - Center > .05;
    public double Apply(double v) =>
        Math.Clamp(v >= Center ? (v - Center) / (Max - Center) : (v - Center) / (Center - Min), -1, 1);
}

public record Stick(
    bool Bypass = false, Inner Shape = Inner.Radial, Outer Gate = Outer.Native,
    double Dead = 0, double Anti = 0, double OuterDead = 0,
    double GainX = 1, double GainY = 1, int Bits = 0,
    AxisCal? X = null, AxisCal? Y = null, double Curve = 1,
    CurveKind CurveType = CurveKind.Power, double SineAmount = 1, CurvePoints? CurvePoints = null, double CurveSmooth = .5,
    StickAsym? Asym = null, StickRim? Rim = null)
{
    /// <summary>The settings alone, without what was measured on one physical pad (centre, range, asymmetry): for graphs and comparisons.</summary>
    public Stick WithoutCalibration() => this with { X = null, Y = null, Asym = null, Rim = null };
    /// <summary>True when the response stage changes anything.</summary>
    [JsonIgnore] public bool HasCurve => CurveType != CurveKind.Power || Curve != 1;
    public double ApplyCurve(double t) => ResponseCurve.Eval(this, CurveType, Curve, SineAmount, CurvePoints, CurveSmooth, t);
    static readonly AxisCal Identity = new();        // shared: creating one per call allocated on every stick read
    [JsonIgnore] public AxisCal CalX => X ?? Identity;
    [JsonIgnore] public AxisCal CalY => Y ?? Identity;
    [JsonIgnore] public bool Valid => Enum.IsDefined(Shape) && Enum.IsDefined(Gate)
        && Dead >= 0 && Dead < .9 && Anti >= 0 && Anti <= 1 && OuterDead >= 0 && OuterDead < .9 && Dead + OuterDead < .95
        && GainX >= .1 && GainX <= 4 && GainY >= .1 && GainY <= 4
        && (Bits == 0 || Bits is >= 6 and <= 16) && double.IsFinite(Curve) && Curve >= .4 && Curve <= 3
        && Enum.IsDefined(CurveType) && double.IsFinite(SineAmount) && SineAmount >= -1 && SineAmount <= 1
        && double.IsFinite(CurveSmooth) && CurveSmooth >= 0 && CurveSmooth <= 1 && (CurvePoints?.Valid ?? true)
        && CalX.Valid && CalY.Valid && (Asym?.Valid ?? true) && (Rim?.Valid ?? true);
}

public record TriggerSettings(double Dead = 0, double Max = 1, double Curve = 1,
    CurveKind CurveType = CurveKind.Power, double SineAmount = 1, CurvePoints? CurvePoints = null, double CurveSmooth = .5)
{
    [JsonIgnore] public bool Valid => double.IsFinite(Dead) && double.IsFinite(Max) && double.IsFinite(Curve)
        && Dead >= 0 && Dead < .9 && Max > Dead + .05 && Max <= 1 && Curve >= .4 && Curve <= 3
        && Enum.IsDefined(CurveType) && double.IsFinite(SineAmount) && SineAmount >= -1 && SineAmount <= 1
        && double.IsFinite(CurveSmooth) && CurveSmooth >= 0 && CurveSmooth <= 1 && (CurvePoints?.Valid ?? true);
    /// <summary>Start/end remap, then power curve (&lt; 1 reacts earlier, &gt; 1 is finer at the start of the travel).</summary>
    public double Apply(double v)
    {
        if (v <= Dead) return 0;
        double t = Math.Clamp((v - Dead) / (Max - Dead), 0, 1);
        return ResponseCurve.Eval(this, CurveType, Curve, SineAmount, CurvePoints, CurveSmooth, t);
    }
}

/// <summary>How fast the input loop actually runs for a chosen read rate (the pad's polling rate).</summary>
public static class ReadRate
{
    /// <summary>
    /// Up to 2000 Hz the loop runs at twice the chosen rate, so a pad report is never read a whole period late
    /// (the delay stays under half a period). At 4000 and 8000 Hz it runs at the chosen rate: a report can then wait at most
    /// 0.25 ms / 0.125 ms, and a faster loop would only burn CPU. A value above 8000 is taken literally (used by the rate test,
    /// which has to oversample to count every distinct report).
    /// </summary>
    public static readonly int[] Allowed = [250, 500, 1000, 2000, 4000, 8000];
    /// <summary>The default read rate: almost every pad sends 1000 reports a second at most (XInput pads are limited to that), so 1000 Hz (a 2000 Hz loop) loses nothing and
    /// leaves the loop time to sleep. 8000 Hz keeps a core at 100 % and only pays off for a pad that really sends 8000 reports a second.</summary>
    public const int DefaultHz = 1000;
    /// <summary>The read rate that fits a pad measured at <paramref name="measuredPeakHz"/> distinct reports per second: the smallest allowed rate that covers it
    /// (a 5 % margin absorbs the jitter of a 1000 Hz pad measured at 1030). Null when the measure says nothing (a pad that was not moved reads about 0).</summary>
    public static int? Recommend(double measuredPeakHz)
    {
        if (!double.IsFinite(measuredPeakHz) || measuredPeakHz < 100) return null;
        foreach (int r in Allowed) if (r >= measuredPeakHz * 0.95) return r;
        return Allowed[^1];
    }
    public static int LoopHz(int readHz) => readHz > 8000 ? readHz : readHz <= 2000 ? readHz * 2 : readHz;
}

public record Profile(Stick Left, Stick Right, int OutputHz = 0, int ReadHz = ReadRate.DefaultHz,
                      TriggerSettings? LeftTrigger = null, TriggerSettings? RightTrigger = null)
{
    public static Profile Default => new(new(), new());
    [JsonIgnore] public TriggerSettings LT => LeftTrigger ?? DefaultTrigger;
    [JsonIgnore] public TriggerSettings RT => RightTrigger ?? DefaultTrigger;
    static readonly TriggerSettings DefaultTrigger = new();       // shared: the hot loop must not allocate
    [JsonIgnore] public bool Valid => Left is not null && Right is not null && Left.Valid && Right.Valid
        && LT.Valid && RT.Valid
        && (OutputHz == 0 || OutputHz is 125 or 250 or 500 or 1000 or 2000 or 4000 or 8000)
        && ReadHz is 250 or 500 or 1000 or 2000 or 4000 or 8000;
    public Profile WithBits(int bits) => this with { Left = Left with { Bits = bits }, Right = Right with { Bits = bits } };
}

/// <summary>Named profile as stored on disk (format v2). The raw Profile JSON of v0.1.x stays importable.</summary>
/// <summary>Rules applied to a profile read from disk (saved, current or imported).</summary>
public static class ProfileRules
{
    /// <summary>The highest resolution offered (6 to 12 bits, or native). A stick saved at 13 to 16 bits, from an earlier version, is loaded as native:
    /// at that resolution the steps are already finer than what the pad reports, so native behaves the same.</summary>
    public const int MaxOfferedBits = 12;
    public static Stick WithOfferedBits(Stick s) => s.Bits > MaxOfferedBits ? s with { Bits = 0 } : s;
    /// <summary>Calibrations are kept apart from the profiles now (see CalibrationBook): one found in a file belongs to the pad it was measured on, maybe a friend's.</summary>
    static Stick Clean(Stick s) { s = WithOfferedBits(s); return s.X == null && s.Y == null && s.Asym == null && s.Rim == null ? s : s.WithoutCalibration(); }
    public static Profile Upgrade(Profile p)
    {
        var l = Clean(p.Left); var r = Clean(p.Right);
        return ReferenceEquals(l, p.Left) && ReferenceEquals(r, p.Right) ? p : p with { Left = l, Right = r };
    }
    public static ProfileFile? Upgrade(ProfileFile? f) => f?.Settings == null ? f : f with { Settings = Upgrade(f.Settings) };
}

public sealed record ProfileFile(string Name, Profile Settings, string? Notes = null, int Version = 2, DateTime? SavedUtc = null);

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
