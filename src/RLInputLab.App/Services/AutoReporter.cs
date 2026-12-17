using System.IO;
namespace RLInputLab;

/// <summary>Automatic diagnostic report (option, off by default). Every 5 s, while a virtual pad runs, it feeds the loop's stall count to StallWatch; when that fires
/// it saves an anonymised report (profile included) as reports\auto-report-*.txt and keeps only the 5 newest of them. Building the report samples the loop for one
/// second on a pool thread: the input loop is not touched.</summary>
internal sealed class AutoReporter : IDisposable
{
    readonly Session session; readonly Timer timer; readonly StallWatch watch = new(); int busy;

    public AutoReporter(Session s) { session = s; timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)); }

    void Tick()
    {
        try
        {
            var b = session.Bridge;
            if (!session.Settings.AutoReport || !b.Snapshot.Virtual) return;
            int count = b.Stalls.Count - b.StallCauses.Command;           // stalls caused by the interface's own commands are expected
            if (!watch.Observe(DateTime.UtcNow, count)) return;
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    var sections = await ReportBuilder.CollectAsync(session, "not run (automatic report)");
                    Directory.CreateDirectory(AppPaths.Reports);
                    string path = Path.Combine(AppPaths.Reports, $"{ReportFiles.AutoPrefix}{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                    File.WriteAllText(path, DiagnosticReport.Build(sections(true), detailed: false), new System.Text.UTF8Encoding(true));
                    int removed = ReportFiles.Prune(AppPaths.Reports, ReportFiles.AutoPrefix, ReportFiles.KeepAuto);
                    Log.Info($"Automatic report saved after repeated loop stalls: {path}" + (removed > 0 ? $" ({removed} older automatic report(s) removed)" : ""));
                }
                catch (Exception e) { Log.Warn("Automatic report failed: " + e.Message); }
                finally { Volatile.Write(ref busy, 0); }
            });
        }
        catch (Exception e) { Log.Warn("Automatic report check failed: " + e.Message); }
    }

    public void Dispose() => timer.Dispose();
}
