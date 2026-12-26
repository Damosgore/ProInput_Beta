using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>Diagnostics page: the stick health test, its result with advice, and the earlier results of the same pad.</summary>
internal sealed class HealthCard : Border
{
    readonly Session session; readonly HealthSession test = new(); readonly Action stop; HealthHistory history = HealthHistory.Load(AppPaths.HealthFile); string shown = "?";
    readonly StickView lv = new(), rv = new(); readonly Grid views = new(); readonly StackPanel result = new(); readonly TextBlock step = Ui.Label("", 15, true, Ui.Accent), text = Ui.Label("", 13), state = Ui.Label("", 13, true);
    readonly ProgressBar progress = new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 8) }; readonly Button start, cancel, copy; HealthRecord? current;

    public HealthCard(Session s)
    {
        session = s; stop = () => { if (test.Phase is not (HealthPhase.Idle or HealthPhase.Done)) test.Cancel(); Show(); };
        start = Ui.Btn(Loc.T("hlt.start"), (_, _) => Begin(), true); cancel = Ui.Btn(Loc.T("btn.cancel"), (_, _) => { session.Bridge.Feed.End(stop); stop(); });
        copy = Ui.Btn(Loc.T("hlt.copy"), (_, _) => { if (current is { } r) Copy(Summary(r)); });
        views.ColumnDefinitions.Add(new ColumnDefinition()); views.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(rv, 1); views.Children.Add(lv); views.Children.Add(rv);
        foreach (var t in new[] { step, text, state }) Ui.HideEmpty(t);
        Child = Ui.Card(Ui.Stack(Ui.H2("hlt.title"), Ui.Sub(Loc.T("hlt.desc")), new Border { Height = 8 }, step, text, state, progress, views, Ui.Row(start, cancel, copy), result)); Show();
    }

    internal static void Copy(string text) { try { Clipboard.SetText(text); } catch (Exception e) { Log.Handled("Writing to the clipboard", e); Ui.Error(Loc.T("share.clipboard")); } }

    void Begin()
    {
        if (!session.Bridge.Snapshot.Connected) { Ui.Info(Loc.T("cal.asym.nopad")); return; }
        session.Bridge.Feed.Begin(stop, 2000); test.Start(StickFeed.Now); Show();
    }

    public void Tick(Snapshot s)
    {
        string key = session.CalPad?.Key ?? ""; if (test.Phase is HealthPhase.Idle or HealthPhase.Done) { if (key != shown) Show(); return; }
        if (!s.Connected) { session.Bridge.Feed.End(stop); stop(); return; }
        var before = test.Phase; session.Bridge.Feed.Drain(test.Feed); progress.Value = test.Progress(StickFeed.Now);
        lv.Marks = test.Phase == HealthPhase.Returns ? test.Returns[0].Marks : null; rv.Marks = test.Phase == HealthPhase.Returns ? test.Returns[1].Marks : null; bool turns = test.Phase == HealthPhase.Range; lv.Set(s.Raw.L, s.Raw.L, 0, turns ? test.Outlines[0] : null, false); rv.Set(s.Raw.R, s.Raw.R, 0, turns ? test.Outlines[1] : null, false);
        string Sweep(SweepCapture c) => string.Join("   ", new[] { "→", "↑", "←", "↓" }.Select((a, i) => a + (c.Done[i] ? " ✔" : " …"))) + (c.TooFast ? "   ▲ " + Loc.T("hlt.sweep.fast") : "");
        string Both(string l, string r) => Loc.T("tune.left") + " : " + l + "\n" + Loc.T("tune.right") + " : " + r;
        state.Text = test.Phase switch
        {
            HealthPhase.Rest => test.Moved ? "▲ " + Loc.T("hlt.rest.moved") : "", HealthPhase.Returns => Both(test.Returns[0].Count + "/8", test.Returns[1].Count + "/8"),
            HealthPhase.Range => Both(Loc.T("cal.laps.count", test.TurnsDone(0).ToString("0.0"), HealthSession.Turns), Loc.T("cal.laps.count", test.TurnsDone(1).ToString("0.0"), HealthSession.Turns)),
            HealthPhase.Sweep => Both(Sweep(test.Sweeps[0]), Sweep(test.Sweeps[1])), HealthPhase.Release => Both(FilterCard.Sides(test.Releases[0]), FilterCard.Sides(test.Releases[1])), _ => "",
        };
        if (before == test.Phase) return;
        if (test.Phase == HealthPhase.Done)
        {
            session.Bridge.Feed.End(stop); history = history.Add(new(DateTime.Now, key, session.CalPad is { } p ? string.IsNullOrWhiteSpace(p.Name) ? p.Model : p.Name : "?", test.Result[0], test.Result[1]));
            if (history.SaveTo(AppPaths.HealthFile) is { } err) Log.Warn("Stick health history not saved: " + err);
        }
        Show();
    }

    void Show()
    {
        bool running = test.Phase is not (HealthPhase.Idle or HealthPhase.Done); shown = session.CalPad?.Key ?? "";
        views.Visibility = progress.Visibility = cancel.Visibility = UpdateView.If(running); start.Visibility = UpdateView.If(!running); result.Visibility = UpdateView.If(!running);
        int n = (int)test.Phase; step.Text = running ? Loc.T("hlt.step", n, 5) + " — " + Loc.T("hlt." + test.Phase.ToString().ToLowerInvariant()) : ""; text.Text = running ? Loc.T("hlt." + test.Phase.ToString().ToLowerInvariant() + ".text") : ""; if (!running) state.Text = "";
        if (running) { copy.Visibility = Visibility.Collapsed; return; }
        result.Children.Clear(); var past = history.Of(shown).ToList(); current = past.FirstOrDefault(); copy.Visibility = UpdateView.If(current != null); start.Content = Loc.T(current == null ? "hlt.start" : "hlt.again");
        if (current is not { } r) return;
        var last = past.Skip(1).FirstOrDefault(); result.Children.Add(new Border { Height = 10 }); result.Children.Add(Ui.Label(Loc.T("hlt.result", r.PadName, r.Date.ToString("g")), 14, true));
        for (int side = 0; side < 2; side++)
        {
            var h = side == 0 ? r.Left : r.Right; var old = last == null ? null : side == 0 ? last.Left : last.Right;
            result.Children.Add(new Border { Height = 8 }); result.Children.Add(Ui.Label(Loc.T(side == 0 ? "tune.left" : "tune.right"), 13, true, Ui.Accent));
            foreach (var m in StickHealth.Measures)
            {
                var level = h.LevelOf(m.Id); double v = m.Value(h); string line = Line(m.Id, level, v) + (old == null ? "" : "   (" + Loc.T("hlt.before", P(m.Value(old)), last!.Date.ToString("d")) + ")");
                result.Children.Add(Ui.Label(line, 13, false, level switch { HealthLevel.Good => Ui.Ok, HealthLevel.Watch => Ui.Warn, _ => Ui.Err }));
                if (level != HealthLevel.Good) { var t = Ui.Label(Loc.T("hlt.tip." + m.Id), 12, false, Ui.Muted); t.Margin = new Thickness(20, 0, 0, 4); result.Children.Add(t); }
            }
        }
        result.Children.Add(new Border { Height = 6 }); result.Children.Add(Ui.Label(Loc.T("hlt.limits"), 12, false, Ui.Muted));
        if (past.Count > 1) result.Children.Add(Ui.Label(Loc.T("hlt.history", past.Count, past[^1].Date.ToString("d")), 12, false, Ui.Muted));
    }

    static string P(double v) => (v * 100).ToString("0.0") + " %";
    static string Line(string id, HealthLevel level, double v) => (level switch { HealthLevel.Good => "✔ ", HealthLevel.Watch => "▲ ", _ => "✖ " }) + Loc.T("hlt." + id + ".name") + " : " + P(v) + "  –  " + Loc.T("hlt.level." + level.ToString().ToLowerInvariant());
    static string Summary(HealthRecord r) => $"ProInput {AppPaths.Version} — {Loc.T("hlt.title")} — {r.PadName}, {r.Date:g}\n" + string.Join("\n", new[] { (Loc.T("tune.left"), r.Left), (Loc.T("tune.right"), r.Right) }.Select(x => x.Item1 + "\n" + string.Join("\n", StickHealth.Measures.Select(m => "  " + Line(m.Id, x.Item2.LevelOf(m.Id), m.Value(x.Item2))))));
}
