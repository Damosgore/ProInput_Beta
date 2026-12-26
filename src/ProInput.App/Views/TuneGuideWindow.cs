using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace ProInput;

/// <summary>Guided tuning: one question per step, the effect at once on the pad, and "before / after" at any time. It stays open beside the game, so each answer can be tried there.</summary>
internal sealed class TuneGuideWindow : Window
{
    const int Steps = 5;
    static readonly string[] Ids = ["dead", "anti", "feel", "shape", "save"];
    readonly Session session; readonly Profile start; Profile before; int step; bool comparing, finished, updating;
    readonly TextBlock stepText = Ui.Label("", 12, false, Ui.Muted), title = Ui.Label("", 20, true), intro = Ui.Label("", 13, false, Ui.Muted), note = Ui.Label("", 13, true); readonly Border body = new(); readonly StickView view = new(), view2 = new(); readonly Grid views = new();
    // the first question: both sticks from close, each with its own dead zone and the places where it came to rest
    readonly RestMarks[] marks = [new(), new()]; readonly MicroView[] micro = [new(), new()]; readonly LabeledSlider?[] deads = new LabeledSlider?[2]; readonly TextBlock[] found = new TextBlock[2]; readonly Button?[] autos = new Button?[2]; readonly Action stopFeed; bool feeding;
    readonly Button back, next, unsure, compare, giveUp; readonly ChipSelector sides; readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) }; TextBox? name; LabeledSlider? slider; ChipSelector? chips;

    public TuneGuideWindow(Session s)
    {
        session = s; stopFeed = () => feeding = false; start = before = s.Bridge.Settings; Title = Loc.T("guide.title"); WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Bg; Foreground = Ui.Text;
        sides = new ChipSelector([Loc.T("tune.left"), Loc.T("tune.right"), Loc.T("guide.both")], 3); sides.Select(0); sides.Picked += _ => { before = session.Bridge.Settings; Show(step); };
        back = Ui.Btn(Loc.T("btn.back"), (_, _) => Go(step - 1)); next = Ui.Btn(Loc.T("btn.next"), (_, _) => Next(), true, 110); unsure = Ui.Btn(Loc.T("guide.unsure"), (_, _) => Unsure());
        compare = Ui.Btn("", (_, _) => Compare(!comparing)); giveUp = Ui.Btn(Loc.T("guide.giveup"), (_, _) => { Apply(start); finished = true; Close(); });
        views.ColumnDefinitions.Add(new ColumnDefinition()); views.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(view2, 1); views.Children.Add(view); views.Children.Add(view2);
        var buttons = Ui.Row(giveUp, back, unsure, next); buttons.HorizontalAlignment = HorizontalAlignment.Right; var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons); Ui.HideEmpty(note);
        root.Children.Add(Ui.Scroll(Ui.Stack(stepText, title, new Border { Height = 6 }, sides, intro, new Border { Height = 8 }, views, body, note, new Border { Height = 8 }, compare))); Ui.Fill(this, root, 680, 800, 480, 480);
        timer.Tick += (_, _) => Tick(); Closed += (_, _) => { timer.Stop(); EndFeed(); if (!finished && comparing) Compare(false); session.ProfileChanged -= OnProfile; };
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

    void EditDead(int side, double dead)
    {
        if (comparing) { comparing = false; Apply(after!); }
        var p = session.Bridge.Settings; Apply(side == 0 ? p with { Left = p.Left with { Dead = dead, Bypass = false } } : p with { Right = p.Right with { Dead = dead, Bypass = false } }); Label();
    }

    Profile? after;
    void Compare(bool showBefore)
    {
        if (showBefore == comparing) return;
        if (showBefore) { after = session.Bridge.Settings; Apply(before); } else Apply(after!);
        comparing = showBefore; Label();
    }
    void Label() { compare.Content = Loc.T(comparing ? "guide.showafter" : "guide.showbefore"); compare.IsEnabled = comparing || session.Bridge.Settings != before; var p = session.Bridge.Settings; view.SetStick(Of(p, First)); view2.SetStick(p.Right); for (int i = 0; i < 2; i++) deads[i]?.SetSilently(Of(p, i).Dead); }

    void EndFeed() { if (!feeding) return; session.Bridge.Feed.End(stopFeed); feeding = false; }
    bool Dead => Ids[step] == "dead";

    void Go(int n) { if (comparing) Compare(false); if (n > step) before = session.Bridge.Settings; else if (n < step) before = session.Bridge.Settings; Show(Math.Clamp(n, 0, Steps - 1)); }

    void Show(int n)
    {
        step = n; string id = Ids[n]; stepText.Text = Loc.T("wiz.step", n + 1, Steps); title.Text = Loc.T("guide." + id + ".title", id == "dead" ? Loc.T(session.Bridge.Settings is { Left.Shape: Inner.Radial, Right.Shape: Inner.Radial } ? "guide.dead.circle" : "guide.dead.zone") : ""); intro.Text = Loc.T("guide." + id + ".text"); note.Text = ""; slider = null; chips = null; name = null; deads[0] = deads[1] = null;
        back.IsEnabled = n > 0; next.Content = Loc.T(id == "save" ? "btn.save" : "btn.next"); unsure.Visibility = compare.Visibility = UpdateView.If(id != "save"); sides.Visibility = views.Visibility = UpdateView.If(id is not ("save" or "dead"));
        // both sticks: both are shown, side by side; one stick keeps the whole width
        bool two = sides.Selected == 2; view2.Visibility = UpdateView.If(two); views.ColumnDefinitions[1].Width = two ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (id == "dead") { EndFeed(); session.Bridge.Feed.Begin(stopFeed); feeding = true; } else EndFeed();
        string Pct(double v) => $"{v * 100:0.#} %"; var s = Now;
        switch (id)
        {
            case "dead":
                var grid = new Grid(); foreach (var m in marks) m.Reset();
                for (int k = 0; k < 2; k++)
                {
                    int side = k; micro[k] = new(); found[k] = Ui.Label("", 13, true); found[k].MinHeight = 38; var one = deads[k] = new LabeledSlider(Loc.T("tune.dead"), 0, .3, 0, Pct, .005, null, .89); one.SetSilently(Of(session.Bridge.Settings, k).Dead); one.Changed += () => EditDead(side, one.Value);
                    var auto = autos[k] = Ui.Btn(Loc.T("guide.dead.auto"), (_, _) => EditDead(side, GuidedTuning.DeadFor(marks[side].Farthest(Of(session.Bridge.Settings, side).Shape))), true); var clear = Ui.Btn(Loc.T("guide.dead.clear"), (_, _) => marks[side].Reset());
                    var buttons = new WrapPanel(); foreach (var b in new[] { auto, clear }) { b.Margin = new Thickness(0, 0, 8, 8); buttons.Children.Add(b); }
                    var head = Ui.Label(Loc.T(k == 0 ? "tune.left" : "tune.right"), 13, true, Ui.Accent); head.HorizontalAlignment = HorizontalAlignment.Center; var column = Ui.Stack(head, micro[k], found[k], one, buttons); column.Margin = new Thickness(0, 0, k == 0 ? 16 : 0, 0);
                    grid.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(column, k); grid.Children.Add(column);
                }
                body.Child = grid; break;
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
            case "dead": for (int i = 0; i < 2; i++) EditDead(i, Math.Max(GuidedTuning.SafeDead, GuidedTuning.DeadFor(marks[i].Farthest(Of(session.Bridge.Settings, i).Shape)))); break;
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
        var s = session.Bridge.Snapshot;
        if (!Dead) { var (raw, o) = First == 0 ? (s.Raw.L, s.Output.L) : (s.Raw.R, s.Output.R); view.Set(raw, o, 0); if (sides.Selected == 2) view2.Set(s.Raw.R, s.Output.R, 0); return; }
        if (!feeding && s.Connected && session.Bridge.Feed.Idle) { session.Bridge.Feed.Begin(stopFeed); feeding = true; }      // another measurement has ended
        // the position the dead zone works on: calibrated and corrected, like in the engine
        var p = session.Bridge.Calibration.ApplyTo(session.Bridge.Settings); Vec At(Vec v, Stick k) => StickShape.Correct(k.CalX.Apply(v.X), k.CalY.Apply(v.Y), k.Asym, k.Rim);
        if (feeding) session.Bridge.Feed.Drain((t, l, r) => { marks[0].Feed(t, At(l, p.Left)); marks[1].Feed(t, At(r, p.Right)); });
        Draw(0, At(s.Raw.L, p.Left), p.Left); Draw(1, At(s.Raw.R, p.Right), p.Right);
    }

    void Draw(int i, Vec now, Stick k)
    {
        var m = marks[i]; double far = m.Farthest(k.Shape); bool inside = far <= k.Dead; int left = RestMarks.Wanted - m.Marks.Count; var colour = m.Marks.Count == 0 ? Ui.Muted : inside ? Ui.Ok : Ui.Warn;
        double need = 1.25 * Math.Max(k.Dead, far), range = need <= .05 ? .05 : need <= .1 ? .1 : need <= .2 ? .2 : .4;
        micro[i].Show(new(default, range, now, null, null, (default, k.Dead, k.Shape != Inner.Radial, colour), [.. m.Marks])); autos[i]!.IsEnabled = left <= 0;
        found[i].Foreground = colour;
        found[i].Text = (m.Marks.Count == 0 ? "" : (inside ? "✔ " : "▲ ") + Loc.T(inside ? "guide.dead.inside" : "guide.dead.outside") + "\n") + (left > 0 ? Loc.T("guide.dead.count", m.Marks.Count, left) : m.Offset > .04 ? Loc.T("guide.dead.calibrate", (m.Offset * 100).ToString("0.0")) : "");
    }
}
