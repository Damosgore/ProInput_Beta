using System.Text;
using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>Internal timing statistics (calc / driver submit / loop period) and rates. Honest: not end-to-end latency.</summary>
internal sealed class MeasurePage : Grid
{
    readonly Session session;
    readonly TextBlock rates = Ui.Label("", 14, true, Ui.Accent), need = Ui.Label(Loc.T("meas.need"), 13, false, Ui.Warn), status = Ui.Label("", 12, false, Ui.Ok);
    readonly TextBlock calc = Ui.Label("", 13), submit = Ui.Label("", 13), loop = Ui.Label("", 13);
    readonly TextBlock latText = Ui.Label("", 13), latStatus = Ui.Label("", 12, false, Ui.Muted);
    readonly Button latBtn;
    LatencyResult? lastLat;
    int tick;

    public MeasurePage(Session s)
    {
        session = s;
        var reset = Ui.Btn(Loc.T("meas.reset"), (_, _) => { session.Bridge.CalcUs.Clear(); session.Bridge.SubmitUs.Clear(); session.Bridge.LoopUs.Clear(); });
        var export = Ui.Btn(Loc.T("meas.export"), (_, _) => Export());
        latBtn = Ui.Btn(Loc.T("lat.start"), async (_, _) => await MeasureLatency(), true);
        latText.FontFamily = new System.Windows.Media.FontFamily("Consolas");
        foreach (var t in new[] { calc, submit, loop }) t.FontFamily = new System.Windows.Media.FontFamily("Consolas");
        var page = Ui.Stack(Ui.Title("meas.title"), Ui.Sub(Loc.T("meas.intro")), new Border { Height = 10 }, need,
            Ui.Mark(Ui.Card(Ui.Stack(Ui.H2("lat.title"), Ui.Label(Loc.T("lat.desc"), 12, false, Ui.Muted), new Border { Height = 8 }, Ui.Row(Ui.Mark(latBtn, "meas.start")), latStatus, latText)), "meas.result"),
            Ui.Card(rates),
            Ui.Card(Ui.Stack(Ui.Label(Loc.T("meas.calc"), 13, true, Ui.Muted), calc, new Border { Height = 8 },
                Ui.Label(Loc.T("meas.submit"), 13, true, Ui.Muted), submit, new Border { Height = 8 },
                Ui.Label(Loc.T("meas.loop"), 13, true, Ui.Muted), loop)),
            Ui.Row(reset, Ui.Mark(export, "meas.export")), status);
        Children.Add(Ui.Scroll(page));
    }

    static string Fmt(Dist d) => d.Count == 0 ? "—" :
        $"n={d.Count}   min {d.Min:0.0}   {Loc.T("meas.median")} {d.Median:0.0}   moy {d.Mean:0.0}   p95 {d.P95:0.0}   p99 {d.P99:0.0}   max {d.Max:0.0}   σ {d.StdDev:0.0}";

    public void Tick(Snapshot s)
    {
        need.Visibility = s.Connected ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        if (++tick % 30 != 0) return;   // ~1 Hz, last 8192 samples only: summarising the whole ring allocated MBs per second (GC pauses)
        rates.Text = $"{Loc.T("meas.reads")} {s.Reads:0}   ·   {Loc.T("meas.changes")} {s.Changes:0}   ·   {Loc.T("meas.submits")} {s.Submits:0}";
        calc.Text = Fmt(Stats.Summarize(session.Bridge.CalcUs.SnapshotLast(8192)));
        submit.Text = Fmt(Stats.Summarize(session.Bridge.SubmitUs.SnapshotLast(8192)));
        loop.Text = Fmt(Stats.Summarize(session.Bridge.LoopUs.SnapshotLast(8192)));
    }

    async Task MeasureLatency()
    {
        latStatus.Foreground = Ui.Muted; latText.Text = "";
        if (!Admin.IsElevated()) { latStatus.Foreground = Ui.Err; latStatus.Text = Loc.T("lat.admin"); return; }
        latBtn.IsEnabled = false; latStatus.Text = Loc.T("lat.prep");
        try
        {
            var progress = new Progress<(int Done, int Total)>(p => latStatus.Text = Loc.T("lat.progress", p.Done, p.Total));
            var r = await session.MeasureLatencyAsync(300, progress);
            lastLat = r;
            string L(Dist d) => Loc.T("lat.line", $"{d.Median / 1000:0.000}", $"{d.Mean / 1000:0.000}", $"{d.P95 / 1000:0.000}", $"{d.P99 / 1000:0.000}", $"{d.Max / 1000:0.000}");
            latText.Text = $"{Loc.T("lat.added")}:\n  {L(r.Added)}\n{Loc.T("lat.direct")}:\n  {L(r.Direct)}\n{Loc.T("lat.via")}:\n  {L(r.Via)}";
            latStatus.Foreground = Ui.Ok; latStatus.Text = Loc.T("lat.count", r.Count) + "\n" + Loc.T("lat.gc", r.Gc0, r.Gc1, r.Gc2, $"{r.GcPauseMs:0.0}") + "\n" + Loc.T("lat.stall", r.Stalls, $"{r.MaxStallMs:0.0}", r.AddedUs.Count(x => x > 2000), r.BoostedHosts);
            Log.Info($"Latency added: median {r.Added.Median:0} us, p95 {r.Added.P95:0} us, p99 {r.Added.P99:0} us ({r.Count} samples); loop period median {r.Loop?.Median:0} us, p99 {r.Loop?.P99:0} us; {r.Conditions}");
        }
        catch (Exception e) { Log.Error("Latency test", e); latStatus.Foreground = Ui.Err; latStatus.Text = Loc.T("lat.fail", e.Message); }
        finally { latBtn.IsEnabled = true; }
    }

    void Export()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = $"rlinputlab-measures-{DateTime.Now:yyyyMMdd-HHmmss}.csv", Filter = "CSV|*.csv" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var b = session.Bridge;
            var sb = new StringBuilder(Stats.CsvHeader).AppendLine();
            sb.AppendLine(Stats.ToCsvLine("calc", Stats.Summarize(b.CalcUs.Snapshot()), "us"));
            sb.AppendLine(Stats.ToCsvLine("submit", Stats.Summarize(b.SubmitUs.Snapshot()), "us"));
            sb.AppendLine(Stats.ToCsvLine("loop", Stats.Summarize(b.LoopUs.Snapshot()), "us"));
            if (lastLat != null)
            {
                sb.AppendLine(Stats.ToCsvLine("latency_added", lastLat.Added, "us"));
                sb.AppendLine(Stats.ToCsvLine("latency_direct", lastLat.Direct, "us"));
                sb.AppendLine(Stats.ToCsvLine("latency_via", lastLat.Via, "us"));
                if (lastLat.Loop != null) sb.AppendLine(Stats.ToCsvLine("latency_loop", lastLat.Loop, "us"));
                sb.AppendLine("# " + lastLat.Conditions);
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            status.Text = Loc.T("meas.exported", dlg.FileName);
        }
        catch (Exception e) { Ui.Error(e.Message); }
    }
}
