using System.Text;
namespace ProInput;

public enum ShareError { None, NotACode, Incomplete, Newer, Invalid }

/// <summary>A profile as a short text to copy: name, sticks, curves, triggers. No calibration (it belongs to a pad), no rates (they belong to a PC). Everything is in the code: no server.
/// Layout: "PROINPUT-" then letters and digits (Crockford's base 32: no letter that looks like a digit, nothing that a chat would take for formatting). Bytes: version, length, contents, check.</summary>
public static class ShareCode
{
    public const string Prefix = "PROINPUT-"; const byte Version = 1; const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; const double Unit = 1e5;

    public static string Make(string name, Profile p)
    {
        var o = new List<byte>(); var n = Encoding.UTF8.GetBytes(ProfileStore.Sanitize(name)); o.Add((byte)n.Length); o.AddRange(n);
        foreach (var s in new[] { p.Left, p.Right })
        {
            o.Add((byte)((s.Bypass ? 1 : 0) | (int)s.Shape << 1 | (int)s.Gate << 4)); o.Add((byte)s.Bits);
            foreach (double v in new[] { s.Dead, s.Anti, s.OuterDead, s.GainX, s.GainY }) Put(v);
            Curve(s.CurveType, s.Curve, s.SineAmount, s.CurvePoints, s.CurveSmooth);
        }
        foreach (var t in new[] { p.LT, p.RT }) { Put(t.Dead); Put(t.Max); Curve(t.CurveType, t.Curve, t.SineAmount, t.CurvePoints, t.CurveSmooth); }
        byte[] body = [Version, (byte)(o.Count >> 8), (byte)o.Count, .. o]; uint crc = Crc(body);
        return Prefix + Text([.. body, (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc]);

        void Put(double v) { long x = (long)Math.Round(v * Unit); ulong z = (ulong)(x << 1 ^ x >> 63); while (z > 127) { o.Add((byte)(z & 127 | 128)); z >>= 7; } o.Add((byte)z); }
        void Curve(CurveKind k, double power, double sine, CurvePoints? pts, double smooth)
        {
            o.Add((byte)((int)k | (pts != null ? 8 : 0))); Put(power); Put(sine); Put(smooth);
            if (pts != null) foreach (var q in pts.ToArray()) { Put(q.X); Put(q.Y); }
        }
    }

    /// <summary>Finds a code anywhere in the text (a whole message can be pasted, cut in lines or not).</summary>
    public static (ProfileFile? Profile, ShareError Error) Read(string? text)
    {
        var t = new string([.. (text ?? "").Where(c => !char.IsWhiteSpace(c))]).ToUpperInvariant(); int at = t.IndexOf(Prefix, StringComparison.Ordinal);
        if (at < 0) return (null, ShareError.NotACode);
        var b = Bytes(t.AsSpan(at + Prefix.Length)); if (b.Length < 3) return (null, ShareError.Incomplete);
        if (b[0] > Version) return (null, ShareError.Newer);
        int len = 3 + (b[1] << 8 | b[2]); if (b[0] != Version || b.Length < len + 3) return (null, ShareError.Incomplete);      // what follows the check is the rest of the message
        uint crc = Crc(b.AsSpan(0, len)); if ((byte)(crc >> 16) != b[len] || (byte)(crc >> 8) != b[len + 1] || (byte)crc != b[len + 2]) return (null, ShareError.Incomplete);
        try
        {
            int i = 3; byte Next() => i < len ? b[i++] : throw new InvalidDataException();
            var n = new byte[Next()]; for (int k = 0; k < n.Length; k++) n[k] = Next();
            double Get() { ulong z = 0; int s = 0; byte c; do { c = Next(); z |= (ulong)(c & 127) << s; s += 7; } while (c > 127 && s < 63); return ((long)(z >> 1) ^ -(long)(z & 1)) / Unit; }
            (CurveKind, double, double, CurvePoints?, double) Curve()
            {
                byte f = Next(); double power = Get(), sine = Get(), smooth = Get();
                return ((CurveKind)(f & 7), power, sine, (f & 8) == 0 ? null : CurvePoints.From([.. Enumerable.Range(0, 5).Select(_ => new CurvePoint(Get(), Get()))]), smooth);
            }
            Stick Stick()
            {
                byte f = Next(), bits = Next(); double d = Get(), a = Get(), od = Get(), gx = Get(), gy = Get(); var (k, pw, si, pts, sm) = Curve();
                return new((f & 1) != 0, (Inner)(f >> 1 & 7), (Outer)(f >> 4), d, a, od, gx, gy, bits, null, null, pw, k, si, pts, sm);
            }
            TriggerSettings Trigger() { double d = Get(), m = Get(); var (k, pw, si, pts, sm) = Curve(); return new(d, m, pw, k, si, pts, sm); }
            var p = ProfileRules.Upgrade(new Profile(Stick(), Stick()) { LeftTrigger = Trigger(), RightTrigger = Trigger() });
            if (!p.Valid) return (null, ShareError.Invalid);
            string name = ProfileStore.Sanitize(Encoding.UTF8.GetString(n)); return (new(name.Length > 0 ? name : "Profil", p), ShareError.None);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or OverflowException) { return (null, ShareError.Invalid); }
    }

    static string Text(byte[] b)
    {
        var s = new StringBuilder(); int acc = 0, n = 0;
        foreach (byte x in b) { acc = acc << 8 | x; n += 8; while (n >= 5) { s.Append(Alphabet[acc >> n - 5 & 31]); n -= 5; } acc &= (1 << n) - 1; }
        if (n > 0) s.Append(Alphabet[acc << 5 - n & 31]); return s.ToString();
    }
    static byte[] Bytes(ReadOnlySpan<char> t)
    {
        var o = new List<byte>(); int acc = 0, n = 0;
        foreach (char c0 in t)
        {
            char c = c0 switch { 'O' => '0', 'I' or 'L' => '1', _ => c0 }; int v = Alphabet.IndexOf(c); if (v < 0) break;
            acc = acc << 5 | v; n += 5; if (n >= 8) { o.Add((byte)(acc >> n - 8)); n -= 8; } acc &= (1 << n) - 1;
        }
        return [.. o];
    }
    static uint Crc(ReadOnlySpan<byte> b) { uint c = 0xB704CE; foreach (byte x in b) { c ^= (uint)x << 16; for (int k = 0; k < 8; k++) { c <<= 1; if ((c & 0x1000000) != 0) c ^= 0x1864CFB; } } return c & 0xFFFFFF; }
}
