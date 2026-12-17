using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
namespace RLInputLab;

public sealed record Dist(int Count, double Min, double Median, double Mean, double P95, double P99, double Max, double StdDev)
{
    public static Dist Empty => new(0, 0, 0, 0, 0, 0, 0, 0);
}

public static class Stats
{
    public static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        if (sorted.Length == 1) return sorted[0];
        double pos = p * (sorted.Length - 1), lo = Math.Floor(pos), hi = Math.Ceiling(pos);
        return sorted[(int)lo] + (sorted[(int)hi] - sorted[(int)lo]) * (pos - lo);
    }

    public static Dist Summarize(IEnumerable<double> values)
    {
        var a = values.Where(double.IsFinite).Order().ToArray();
        if (a.Length == 0) return Dist.Empty;
        double mean = a.Average();
        double var = a.Length > 1 ? a.Sum(v => (v - mean) * (v - mean)) / (a.Length - 1) : 0;
        return new(a.Length, a[0], Percentile(a, .5), mean, Percentile(a, .95), Percentile(a, .99), a[^1], Math.Sqrt(var));
    }

    public const string CsvHeader = "series,unit,count,min,median,mean,p95,p99,max,stddev";
    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    static string Csv(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public static string ToCsvLine(string name, Dist d, string unit) =>
        string.Join(",", Csv(name), unit, d.Count.ToString(CultureInfo.InvariantCulture), F(d.Min), F(d.Median), F(d.Mean), F(d.P95), F(d.P99), F(d.Max), F(d.StdDev));

    public static string RawCsv(string header, IReadOnlyList<double[]> columns)
    {
        var sb = new StringBuilder(header).Append('\n');
        int n = columns.Count == 0 ? 0 : columns.Max(c => c.Length);
        for (int i = 0; i < n; i++)
        {
            for (int c = 0; c < columns.Count; c++)
            {
                if (c > 0) sb.Append(',');
                if (i < columns[c].Length) sb.Append(F(columns[c][i]));
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}

/// <summary>Fixed-size ring of timings. One producer, many readers, no locking and no allocation on Add. A sample is written before it is published,
/// and Clear only moves a start marker (the producer never sees it), so a reader can never get a half-reset ring or a value that was not written yet;
/// samples overwritten while a reader was copying are dropped from the copy.</summary>
public sealed class TimingRing(int capacity = 1 << 16)
{
    readonly double[] buf = new double[capacity];
    long count, origin, started;
    public long Total => Math.Max(0, Volatile.Read(ref count) - Volatile.Read(ref origin));
    public void Add(double v)
    {
        long c = Volatile.Read(ref count);
        Interlocked.Exchange(ref started, c + 1);            // announces the slot about to be overwritten (full fence: before the write below)
        buf[c % buf.Length] = v;
        Volatile.Write(ref count, c + 1);                    // publishes it
    }
    public void Clear() => Volatile.Write(ref origin, Volatile.Read(ref count));
    /// <summary>The most recent <paramref name="max"/> samples (small allocation: safe to call from the UI a few times per second).</summary>
    public double[] SnapshotLast(int max)
    {
        long o = Volatile.Read(ref origin), c = Volatile.Read(ref count);
        int n = (int)Math.Max(0, Math.Min(Math.Min(c - o, buf.Length), max));
        var r = new double[n]; long first = c - n;
        for (int i = 0; i < n; i++) r[i] = buf[(first + i) % buf.Length];
        // The producer may have lapped the oldest samples while they were copied: writing sample k overwrites sample k - capacity, and "started"
        // already includes the sample being written. Drop everything that could have been touched.
        Thread.MemoryBarrier();
        long lost = Volatile.Read(ref started) - buf.Length - first;
        if (lost <= 0) return r;
        return lost >= n ? [] : r[(int)lost..];
    }

    public double[] Snapshot() => SnapshotLast(buf.Length);
}

public static class DiagnosticReport
{
    /// <summary>Plain-text support report. The Windows user name is replaced by a placeholder.</summary>
    public static string Build(IEnumerable<(string Title, string Body)> sections, bool detailed = false)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ProInput diagnostic report — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(new string('=', 60));
        foreach (var (t, b) in sections) sb.AppendLine().AppendLine("## " + t).AppendLine(b.TrimEnd());
        return Redact(sb.ToString(), detailed);
    }

    static readonly Regex UserFolder = new(@"(?i)([A-Z]:\\Users\\)[^\\/\r\n""'<>|:*?]+", RegexOptions.Compiled);
    static readonly Regex DeviceInstance = new(@"(?i)(VID_[0-9A-F]{4}&PID_[0-9A-F]{4}(?:&(?:MI|IG|REV|COL)_[0-9A-F]{2})*)([\\#])([0-9A-Za-z&_\-\.]+)", RegexOptions.Compiled);

    /// <summary>Makes a report safe to share: the Windows user and PC names, the user folder and the per-device instance / serial part of hardware ids are replaced.
    /// VID, PID and interface numbers stay (they are needed to diagnose); the replaced instance ids are stable inside one report, so two identical pads remain distinguishable.</summary>
    public static string Redact(string text, bool detailed = false)
    {
        foreach (var (name, token) in new[] { (Environment.UserName, "<user>"), (Environment.MachineName, "<pc>") })
            if (!string.IsNullOrWhiteSpace(name) && name.Length >= 3) text = text.Replace(name, token, StringComparison.OrdinalIgnoreCase);
        text = UserFolder.Replace(text, "${1}<user>");
        if (detailed) return text;         // detailed report: hardware instance ids are kept (names and the user folder are still removed)
        text = DeviceInstance.Replace(text, m => m.Groups[1].Value + m.Groups[2].Value + "<id-" + ShortHash(m.Groups[3].Value) + ">");
        return text;
    }

    static string ShortHash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.ToLowerInvariant())))[..6].ToLowerInvariant();
}

/// <summary>Decides when the automatic diagnostic report fires: at least <see cref="Threshold"/> loop stalls (commands from the interface excluded) within
/// <see cref="Window"/>, and never twice within <see cref="Cooldown"/>. Fed with the cumulative stall count; a count that goes down (counters reset) starts over.</summary>
public sealed class StallWatch
{
    public const int Threshold = 20;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60), Cooldown = TimeSpan.FromMinutes(15);
    readonly Queue<(DateTime At, int Count)> marks = new();
    DateTime lastFire = DateTime.MinValue; int lastCount = -1;

    public bool Observe(DateTime now, int cumulative)
    {
        if (cumulative < lastCount) marks.Clear();
        lastCount = cumulative;
        marks.Enqueue((now, cumulative));
        while (marks.Count > 0 && now - marks.Peek().At > Window) marks.Dequeue();
        if (marks.Count == 0 || cumulative - marks.Peek().Count < Threshold || now - lastFire < Cooldown) return false;
        lastFire = now; marks.Clear(); marks.Enqueue((now, cumulative));
        return true;
    }
}

public static class ReportFiles
{
    public const string AutoPrefix = "auto-report-";
    public const int KeepAuto = 5;
    /// <summary>Keeps the <paramref name="keep"/> newest files named prefix*.txt in the folder and deletes the others (the user's own reports have another prefix and are never touched).</summary>
    public static int Prune(string dir, string prefix, int keep)
    {
        if (!Directory.Exists(dir)) return 0;
        var old = new DirectoryInfo(dir).GetFiles(prefix + "*.txt").OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(Math.Max(0, keep)).ToList();
        int n = 0; foreach (var f in old) { try { f.Delete(); n++; } catch { } }
        return n;
    }
}
