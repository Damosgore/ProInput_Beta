using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace ProInput;

/// <summary>Guided tuning: one question per step, the effect at once on the pad, and "before / after" at any time. It stays open beside the game, so each answer can be tried there.</summary>
internal sealed class TuneGuideWindow : Window
{
    const int Steps = 5;
    static readonly string[] Ids = ["dead", "anti", "feel", "shape", "save"];
    readonly Session session; readonly Profile start; Profile before; int step; bool comparing, finished, updating; double rest; double restUntil;
    readonly TextBlock stepText = Ui.Label("", 12, false, Ui.Muted), title = Ui.Label("", 20, true), intro = Ui.Label("", 13, false, Ui.Muted), note = Ui.Label("", 13, true); readonly Border body = new(); readonly StickView view = new();
    readonly Button back, next, unsure, compare, giveUp; readonly ChipSelector sides; readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) }; TextBox? name; LabeledSlider? slider; ChipSelector? chips;

    public TuneGuideWindow(Session s)
    {
        session = s; start = before = s.Bridge.Settings; Title = Loc.T("guide.title"); WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Bg; Foreground = Ui.Text;
        sides = new ChipSelector([Loc.T("tune.left"), Loc.T("tune.right"), Loc.T("guide.both")], 3); sides.Select(0); sides.Picked += _ => { before = session.Bridge.Settings; Show(step); };
        back = Ui.Btn(Loc.T("btn.back"), (_, _) => Go(step - 1)); next = Ui.Btn(Loc.T("btn.next"), (_, _) => Next(), true, 110); unsure = Ui.Btn(Loc.T("guide.unsure"), (_, _) => Unsure());
        compare = Ui.Btn("", (_, _) => Compare(!comparing)); giveUp = Ui.Btn(Loc.T("guide.giveup"), (_, _) => { Apply(start); finished = true; Close(); });
        var buttons = Ui.Row(giveUp, back, unsure, next); buttons.HorizontalAlignment = HorizontalAlignment.Right; var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons); Ui.HideEmpty(note);
        root.Children.Add(Ui.Scroll(Ui.Stack(stepText, title, new Border { Height = 6 }, sides, intro, new Border { Height = 8 }, view, body, note, new Border { Height = 8 }, compare))); Ui.Fill(this, root, 620, 760, 480, 480);
        timer.Tick += (_, _) => Tick(); Closed += (_, _) => { timer.Stop(); if (!finished && comparing) Compare(false); session.ProfileChanged -= OnProfile; };
        session.ProfileChanged += OnProfile; Show(0); timer.Start();
    }

    /// <summary>Another profile was loaded meanwhile (from the pad, by a game, by hand): the guide goes on from it.</summary>
    void OnProfile(string origin) { if (origin != "guide") Dispatcher.BeginInvoke(() => { if (updating) return; comparing = false; before = session.Bridge.Settings; Show(step); }); }

    int First => sides.Selected == 1 ? 1 : 0;
    static Stick Of(Profile p, int side) => side == 0 ? p.Left : p.Right;
    Stick Now => Of(session.Bridge.Settings, First);
    void Apply(Profile p) { updating = true; try { session.UpdateProfile(p, "guide"); } finally { updating = false; } }
    void Edit(Func<Stick, Stick> f)
    {
        if (comparing) { comparing = false; Apply(after!); }
        var p = session.Bridge.Settings; if (sides.Selected != 1) p = p with { Left = f(p.Left with { Bypass = false }) }; if (sides.Selected != 0) p = p with { Right = f(p.Right with { Bypass = false }) };
        Apply(p); Label();
    }

    Profile? after;
    void Compare(bool showBefore)
    {
        if (showBefore == comparing) return;
        if (showBefore) { after = session.Bridge.Settings; Apply(before); } else Apply(after!);
        comparing = showBefore; Label();
    }
    void Label() { compare.Content = Loc.T(comparing ? "guide.showafter" : "guide.showbefore"); compare.IsEnabled = comparing || session.Bridge.Settings != before; view.SetStick(Now); }

    void Go(int n) { if (comparing) Compare(false); if (n > step) before = session.Bridge.Settings; else if (n < step) before = session.Bridge.Settings; Show(Math.Clamp(n, 0, Steps - 1)); }

    void Show(int n)
    {
        step = n; string id = Ids[n]; stepText.Text = Loc.T("wiz.step", n + 1, Steps); title.Text = Loc.T("guide." + id + ".title"); intro.Text = Loc.T("guide." + id + ".text"); note.Text = ""; slider = null; chips = null; name = null; restUntil = 0;
        back.IsEnabled = n > 0; next.Content = Loc.T(id == "save" ? "btn.save" : "btn.next"); unsure.Visibility = compare.Visibility = UpdateView.If(id != "save"); sides.Visibility = UpdateView.If(id != "save"); view.Visibility = UpdateView.If(id != "save");
        string Pct(double v) => $"{v * 100:0.#} %"; var s = Now;
        switch (id)
        {
            case "dead":
                slider = new LabeledSlider(Loc.T("tune.dead"), 0, .3, 0, Pct, .005, null, .89); slider.SetSilently(s.Dead); slider.Changed += () => Edit(k => k with { Dead = slider.Value });
                body.Child = Ui.Stack(Ui.Row(Ui.Btn(Loc.T("guide.dead.measure"), (_, _) => { rest = 0; restUntil = StickFeed.Now + 3; note.Text = Loc.T("guide.dead.measuring"); })), slider); break;
            case "anti": slider = new LabeledSlider(Loc.T("tune.anti"), 0, .3, 0, Pct, .005, null, 1); slider.SetSilently(s.Anti); slider.Changed += () => Edit(k => k with { Anti = slider.Value }); body.Child = slider; break;
            case "feel":
                chips = new ChipSelector([Loc.T("guide.feel.precise"), Loc.T("guide.feel.neutral"), Loc.T("guide.feel.reactive")], 3); chips.Select(s.CurveType != CurveKind.Power ? -1 : s.Curve == 1 ? 1 : s.Curve == GuidedTuning.Precise ? 0 : s.Curve == GuidedTuning.Reactive ? 2 : -1);
                chips.Picked += i => Edit(k => GuidedTuning.WithFeel(k, i)); body.Child = Ui.Stack(chips, Ui.Label(Loc.T("guide.feel.hint"), 12, false, Ui.Muted)); break;
            case "shape":
                chips = new ChipSelector([Loc.T("tune.preset.circular"), Loc.T("tune.gate.squirclesquare"), Loc.T("tune.preset.square"), Loc.T("tune.preset.cross")], 4); chips.Select(GuidedTuning.ShapeOf(s)); chips.Picked += i => Edit(k => GuidedTuning.WithShape(k, i)); body.Child = Ui.Stack(chips, Ui.Label(Loc.T("guide.shape.hint"), 12, false, Ui.Muted)); break;
            default:
                name = new TextBox { Text = session.ActiveId.StartsWith("preset:", StringComparison.Ordinal) ? "" : session.ActiveName, MaxLength = 60, Padding = new Thickness(6), Background = Ui.Panel2, Foreground = Ui.Text, CaretBrush = Ui.Text }; System.Windows.Automation.AutomationProperties.SetName(name, Loc.T("prof.name"));
                body.Child = Ui.Stack([Ui.Label(Loc.T("prof.name"), 12, false, Ui.Muted), name, new Border { Height = 12 }, .. ShareWindow.Describe(session.Bridge.Settings).Take(2).Select(l => Ui.Label(l, 13))]); break;
        }
        Label();
    }

    /// <summary>A cautious value for someone who cannot tell.</summary>
    void Unsure()
    {
        switch (Ids[step])
        {
            case "dead": double d = Math.Max(GuidedTuning.SafeDead, GuidedTuning.DeadFor(rest)); Edit(k => k with { Dead = d }); break;
            case "anti": Edit(k => k with { Anti = GuidedTuning.SafeAnti }); break;
            case "feel": Edit(k => GuidedTuning.WithFeel(k, 1)); break;
            case "shape": Edit(k => GuidedTuning.WithShape(k, 0)); break;
        }
        Go(step + 1);
    }

    void Next()
    {
        if (Ids[step] != "save") { Go(step + 1); return; }
        string n = ProfileStore.Sanitize(name!.Text); if (n.Length == 0) { name.Focus(); note.Foreground = Ui.Warn; note.Text = "▲ " + Loc.T("guide.save.name"); return; }
        if (session.Store.Load(n) != null && !string.Equals(n, session.ActiveName, StringComparison.OrdinalIgnoreCase) && !Ui.Confirm(Loc.T("cal.confirmreplace", n))) return;
        try { session.Store.Save(n, session.Bridge.Settings); session.MarkSaved(n); finished = true; Close(); } catch (Exception e) { Ui.Error(e.Message); }
    }

    void Tick()
    {
        var s = session.Bridge.Snapshot; var (raw, o) = First == 0 ? (s.Raw.L, s.Output.L) : (s.Raw.R, s.Output.R); view.Set(raw, o, 0);
        if (restUntil == 0) return;
        for (int i = 0; i < 2; i++) if (sides.Selected == 2 || i == First) { var v = i == 0 ? s.Raw.L : s.Raw.R; var c = session.Bridge.Calibration.Side(i); rest = Math.Max(rest, CenterReturns.Dist(default, new((c.X ?? new()).Apply(v.X), (c.Y ?? new()).Apply(v.Y)))); }
        if (StickFeed.Now < restUntil) return;
        restUntil = 0; if (rest > .25) { note.Foreground = Ui.Warn; note.Text = "▲ " + Loc.T("guide.dead.moved"); return; }
        double d = GuidedTuning.DeadFor(rest); note.Foreground = Ui.Ok; note.Text = "✔ " + Loc.T("guide.dead.found", (rest * 100).ToString("0.0"), (d * 100).ToString("0.0")); slider?.SetSilently(d); Edit(k => k with { Dead = d });
    }
}
