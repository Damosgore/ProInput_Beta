namespace ProInput;

/// <summary>The numbers of the buttons, shared by what reads the pad and what changes it.</summary>
public static class PadButtons
{
    /// <summary>The triggers counted as buttons, after the 26 buttons that SDL knows.</summary>
    public const int LeftTrigger = 26, RightTrigger = 27, Count = 28;
    /// <summary>What can be pressed on the virtual pad: 0..14 as SDL numbers them, then LT and RT.</summary>
    public const int Outputs = 17, OutLT = 15, OutRT = 16;
    /// <summary>A trigger counts as pressed from half way, and as released under a third: no trembling in between.</summary>
    public static uint Pulled(double v, uint bit, uint before) => v >= .5 || (v > .33 && (before & bit) != 0) ? bit : 0;
}
