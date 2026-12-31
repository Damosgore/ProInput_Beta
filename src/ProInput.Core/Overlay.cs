using System.Globalization;
using System.Security.Cryptography;
using System.Text;
namespace ProInput;

/// <summary>The controller shown in OBS: which picture, which colour, and which position (what the game gets, or what the pad reads).</summary>
public sealed record OverlaySettings
{
    public bool Enabled { get; init; } = false;
    public string Skin { get; init; } = "";
    /// <summary>Colour of the pressed parts, "#RRGGBB"; "" = the one of the picture.</summary>
    public string Accent { get; init; } = "";
    /// <summary>Show what the pad reads instead of what the game gets.</summary>
    public bool Real { get; init; } = false;
    /// <summary>Secret of the page: without it, another program or a web page cannot read the pad.</summary>
    public string Token { get; init; } = "";

    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    public static bool IsColour(string s) => s.Length == 7 && s[0] == '#' && s.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
}

/// <summary>What goes to the page: short texts, one per change. Independent of the network and of the interface.</summary>
public static class OverlayFeed
{
    /// <summary>First port tried on 127.0.0.1; the next ones are used when it is taken. The page tries them all.</summary>
    public const int Port = 47873, Ports = 4;
    /// <summary>Buttons in the order of the page (that of the browsers), as SDL indexes; -1 = LT, -2 = RT.</summary>
    static readonly int[] Order = [0, 1, 2, 3, 9, 10, -1, -2, 4, 6, 7, 8, 11, 12, 13, 14, 5, 20];

    /// <summary>"lx,ly,rx,ry,lt,rt,buttons": thousandths, Y down as in the browsers; one bit per button in the order of the page.</summary>
    public static string Frame(Vec l, Vec r, double lt, double rt, uint buttons)
    {
        uint b = 0; for (int i = 0; i < Order.Length; i++) if (Order[i] >= 0 && (buttons & 1u << Order[i]) != 0) b |= 1u << i;
        static int N(double v) => (int)Math.Round(Math.Clamp(v, -1, 1) * 1000);
        return string.Create(CultureInfo.InvariantCulture, $"{N(l.X)},{N(-l.Y)},{N(r.X)},{N(-r.Y)},{N(lt)},{N(rt)},{b}");
    }

    /// <summary>The first lines of a request: path, host, and the key when it asks for a WebSocket. null = not something the page would send.</summary>
    public static (string Path, string Key)? Parse(string head, int port)
    {
        var lines = head.Split("\r\n"); var first = lines[0].Split(' '); if (first.Length != 3 || first[0] != "GET" || !first[2].StartsWith("HTTP/1.")) return null;
        string host = "", key = ""; bool upgrade = false;
        foreach (var l in lines.Skip(1))
        {
            int c = l.IndexOf(':'); if (c <= 0) continue; string v = l[(c + 1)..].Trim();
            switch (l[..c].Trim().ToLowerInvariant()) { case "host": host = v; break; case "sec-websocket-key": key = v; break; case "upgrade": upgrade = v.Equals("websocket", StringComparison.OrdinalIgnoreCase); break; }
        }
        // another name for this address = a web page trying to reach the PC through its own domain
        if (host != $"127.0.0.1:{port}" && !host.Equals($"localhost:{port}", StringComparison.OrdinalIgnoreCase)) return null;
        return (first[1], upgrade ? key : "");
    }

    public static string Accept(string key) => Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));

    /// <summary>One text message of the server, framed for a WebSocket.</summary>
    public static byte[] Pack(string text)
    {
        var data = Encoding.UTF8.GetBytes(text); int n = data.Length, at = n < 126 ? 2 : n < 65536 ? 4 : 10; var f = new byte[at + n]; f[0] = 0x81;
        if (at == 2) f[1] = (byte)n; else if (at == 4) { f[1] = 126; f[2] = (byte)(n >> 8); f[3] = (byte)n; } else { f[1] = 127; for (int i = 0; i < 8; i++) f[2 + i] = (byte)((long)n >> 8 * (7 - i)); }
        data.CopyTo(f, at); return f;
    }
}

/// <summary>One picture set: a file "id.json" of the folder "overlays", next to the program, with "id.png" as its picture in the settings.</summary>
/// <param name="Pad">Which controller ("xbox", "ps4", "ps5"), <paramref name="Tone"/> its colour and <paramref name="Style"/> the way it is drawn: what is chosen in the settings.</param>
public sealed record OverlaySkin(string Id, string Name, string Accent, int Width, int Height, string File, string Pad = "", string Tone = "", string Style = "")
{
    /// <summary>The one that looks most like what is asked, for this controller: another one has not always the same colours.</summary>
    public static OverlaySkin? Nearest(IReadOnlyList<OverlaySkin> all, string pad, string tone, string style) => all.Where(s => s.Pad == pad).OrderByDescending(s => (s.Tone == tone ? 1 : 0) + (s.Style == style ? 1 : 0)).FirstOrDefault();

    public string Picture => Path.ChangeExtension(File, ".png");

    public static List<OverlaySkin> LoadAll(string folder, string language)
    {
        var all = new List<(int Order, OverlaySkin Skin)>(); if (!Directory.Exists(folder)) return [];
        foreach (var f in Directory.GetFiles(folder, "*.json"))
            try
            {
                using var d = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllBytes(f)); var r = d.RootElement; var names = r.GetProperty("name"); string accent = r.GetProperty("accent").GetString() ?? "";
                if (!OverlaySettings.IsColour(accent)) throw new FormatException("accent");
                all.Add((r.TryGetProperty("order", out var o) ? o.GetInt32() : 99, new(Path.GetFileNameWithoutExtension(f), names.GetProperty(names.TryGetProperty(language, out _) ? language : "en").GetString()!, accent, r.GetProperty("W").GetInt32(), r.GetProperty("H").GetInt32(), f, Word("pad"), Word("tone"), Word("style"))));
                string Word(string key) => r.TryGetProperty(key, out var w) ? w.GetString() ?? "" : "";
            }
            catch (Exception e) { Log.Warn($"Overlay {Path.GetFileName(f)} not usable: {e.Message}"); }
        return [.. all.OrderBy(a => a.Order).ThenBy(a => a.Skin.Id, StringComparer.Ordinal).Select(a => a.Skin)];
    }
}
