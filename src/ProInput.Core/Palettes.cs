namespace ProInput;

/// <summary>The colours that carry a meaning: states (ok, warning, error) and zones of the stick map. The rest of the interface keeps the same colours in every palette.
/// The colour-blind palettes were chosen with a simulation of each deficiency (see ColorVision): any two colours that must be told apart stay far from each other.</summary>
/// <param name="Names">What the four zone colours are called in words (dead zone, anti dead zone, perfect axis, full tilt), then the colour of "all is well", as keys of the texts.</param>
public sealed record Palette(string Id, string Ok, string Warn, string Err, string Dead, string Anti, string Axis, string Max, string DeadLine, string MaxLine, string[] Traces, string[] Names)
{
    public const string Low = "#02061E", High = "#294485";       // the map's background, from no output to full output: the same everywhere
}

public static class Palettes
{
    public static readonly IReadOnlyList<Palette> All =
    [
        new("standard", "#10E878", "#FEC53C", "#FD7676", "#B2254E", "#B384FF", "#2273E9", "#079579", "#FD8FA2", "#1DE4B4", ["#7AA2F7", "#FBBF24", "#C084FC"], ["color.red", "color.violet", "color.blue", "color.green", "color.green"]),
        new("redgreen", "#4DB2FF", "#FFE14D", "#FF7A1F", "#C24E00", "#F4F4F4", "#3D8BFF", "#E8CF1A", "#FFB37A", "#FFF09A", ["#4DB2FF", "#FFE14D", "#F4F4F4"], ["color.orange", "color.white", "color.blue", "color.yellow", "color.blue"]),
        new("blueyellow", "#1FD6C4", "#FFD9DE", "#FF5A5A", "#C4153A", "#FFFFFF", "#00B4C4", "#FFA3B5", "#FF8FA0", "#FFE3E8", ["#1FD6C4", "#FF5A5A", "#FFFFFF"], ["color.red", "color.white", "color.turquoise", "color.pink", "color.turquoise"]),
    ];
    /// <summary>An unknown name (a newer or damaged settings file) gives the usual colours.</summary>
    public static Palette Parse(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];
}

/// <summary>Text sizes offered, in percent.</summary>
public static class TextSizes
{
    public static readonly int[] All = [90, 100, 115, 130, 150];
    public static int Clamp(int percent) => All.OrderBy(a => Math.Abs(a - percent)).First();
}

public enum Vision { Usual, Protan, Deutan, Tritan }

/// <summary>How far apart two colours look, for the usual vision or a complete colour deficiency (matrices of Machado, Oliveira and Fernandes, 2009; distance in OKLab × 100).</summary>
public static class ColorVision
{
    static readonly double[][] Protan = [[.152286, 1.052583, -.204868], [.114503, .786281, .099216], [-.003882, -.048116, 1.051998]],
        Deutan = [[.367322, .860646, -.227968], [.280085, .672501, .047413], [-.011820, .042940, .968881]],
        Tritan = [[1.255528, -.076749, -.178779], [-.078411, .930809, .147602], [.004733, .691367, .303900]];

    static double[] Linear(string hex)
    {
        double C(int i) { double c = Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0; return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
        return [C(1), C(3), C(5)];
    }

    static double[] Lab(string hex, Vision v)
    {
        var c = Linear(hex);
        if (v != Vision.Usual) { var m = v switch { Vision.Protan => Protan, Vision.Deutan => Deutan, _ => Tritan }; c = [.. m.Select(r => Math.Clamp(r[0] * c[0] + r[1] * c[1] + r[2] * c[2], 0, 1))]; }
        double l = Math.Cbrt(.4122214708 * c[0] + .5363325363 * c[1] + .0514459929 * c[2]), a = Math.Cbrt(.2119034982 * c[0] + .6806995451 * c[1] + .1073969566 * c[2]), s = Math.Cbrt(.0883024619 * c[0] + .2817188376 * c[1] + .6299787005 * c[2]);
        return [.2104542553 * l + .7936177850 * a - .0040720468 * s, 1.9779984951 * l - 2.4285922050 * a + .4505937099 * s, .0259040371 * l + .7827717662 * a - .8086757660 * s];
    }

    public static double Distance(string a, string b, Vision v) { var x = Lab(a, v); var y = Lab(b, v); return 100 * Math.Sqrt(x.Zip(y, (p, q) => (p - q) * (p - q)).Sum()); }

    /// <summary>WCAG contrast ratio.</summary>
    public static double Contrast(string a, string b)
    {
        static double Y(string h) { var c = Linear(h); return .2126 * c[0] + .7152 * c[1] + .0722 * c[2]; }
        double p = Y(a), q = Y(b); return (Math.Max(p, q) + .05) / (Math.Min(p, q) + .05);
    }
}
