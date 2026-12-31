using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>Editor for one stick: live view + all stick parameters. Calibration values are carried through untouched.</summary>
internal sealed class StickEditor : StackPanel
{
    public readonly StickView View = new();
    readonly CheckBox bypass;
    readonly ChipSelector bitsChips, presetChips, innerChips, outerChips;
    readonly LabeledSlider dead, anti, outerDead, gainX, gainY;
    readonly CurveEditor curveEd = new("tune.curve");
    readonly StackPanel body = new();
    readonly List<UIElement> advancedOnly = [];
    int bits, inner, outer;                  // current values (a loaded profile may hold a depth that has no chip; it is kept until the user picks another)
    AxisCal? calX, calY; StickAsym? asym; bool loading;      // measured on the calibration page, carried through unchanged
    public event Action? Changed;
    /// <summary>Travel shapes offered as chips, in display order. Native has no chip: it is the "Native" shape preset, and no chip is lit while it is in force.</summary>
    static readonly Outer[] GateChips = [Outer.Circle, Outer.Square, Outer.SquircleSquare];
    static Outer Canon(Outer g) => g == Outer.EllipticalSquare ? Outer.SquircleSquare : g;       // the 0.9.2 name of the same option
    readonly TextBlock nativeNote = Ui.Label(Loc.T("tune.gate.nativenote"), 11, false, Ui.Warn);
    static readonly int[] ChipBits = [6, 7, 8, 9, 10, 11, 12, 0];       // 0 = native. The chips stop at 12 bits; the engine still accepts 6 to 16, so a saved profile holding 13-16 loads unchanged

    public StickEditor(string titleKey)
    {
        Margin = new Thickness(0, 0, 6, 0);
        bypass = new CheckBox { Content = Loc.T("tune.bypass"), Margin = new Thickness(0, 6, 0, 8) };
        bitsChips = new ChipSelector([.. ChipBits.Select(b => b == 0 ? Loc.T("tune.native.short") : Loc.T("tune.bits.short", b))], 4);
        presetChips = new ChipSelector([Loc.T("tune.preset.circular"), Loc.T("tune.preset.square"), Loc.T("tune.preset.cross"), Loc.T("tune.preset.native")], 4);
        innerChips = new ChipSelector([Loc.T("tune.shape.radial"), Loc.T("tune.shape.square"), Loc.T("tune.shape.axial")], 3);
        outerChips = new ChipSelector([Loc.T("tune.gate.circle"), Loc.T("tune.gate.square"), Loc.T("tune.gate.squirclesquare")], 3);
        string pct(double v) => $"{v * 100:0.#} %";
        dead = new(Loc.T("tune.dead"), 0, .6, 0, pct, .005, engineMax: .89);
        anti = new(Loc.T("tune.anti"), 0, .5, 0, pct, .005, Loc.T("tune.anti.hint"), engineMax: 1);
        outerDead = new(Loc.T("tune.outerdead"), 0, .3, 0, pct, .005, engineMax: .89);
        gainX = new(Loc.T("tune.gainx"), .1, 4, 1, pct, .05);
        gainY = new(Loc.T("tune.gainy"), .1, 4, 1, pct, .05);

        body.Children.Add(Ui.Mark(Ui.Stack(Ui.Label(Loc.T("tune.resolution"), 13, false, Ui.Muted), bitsChips, Ui.Label(Loc.T("tune.bits.hint"), 11, false, Ui.Muted)), "tune.bits"));
        body.Children.Add(Ui.Mark(Ui.Stack(Ui.Label(Loc.T("tune.shapeset"), 13, false, Ui.Muted), presetChips, Ui.Label(Loc.T("tune.shapeset.hint"), 11, false, Ui.Muted)), "tune.shapes"));
        body.Children.Add(Ui.Mark(dead, "tune.dead")); body.Children.Add(Ui.Mark(anti, "tune.anti")); body.Children.Add(Ui.Mark(outerDead, "tune.outer"));
        var adv = new Expander { Header = Loc.T("tune.advshape"), Margin = new Thickness(0, 0, 0, 8) };
        adv.Content = Ui.Stack(Ui.Label(Loc.T("tune.shape"), 13, true, Ui.Text), Ui.Label(Loc.T("tune.shape.hint"), 11, false, Ui.Muted), innerChips, new Border { Height = 6 },
            Ui.Label(Loc.T("tune.gate"), 13, true, Ui.Text), Ui.Label(Loc.T("tune.gate.hint"), 11, false, Ui.Muted), outerChips, nativeNote);
        body.Children.Add(adv);
        body.Children.Add(new Border { Height = 4 });
        body.Children.Add(Ui.Mark(curveEd, "tune.curve"));
        body.Children.Add(Ui.Mark(Ui.Stack(gainX, gainY), "tune.gains"));
        advancedOnly.AddRange([outerDead, curveEd, gainX, gainY, bypass]);

        var legend = new WrapPanel { Margin = new Thickness(0, 2, 0, 4), HorizontalAlignment = HorizontalAlignment.Center };
        void Item(UIElement mark, string text) { var r = Ui.Row(mark, Ui.Label(text + "   ", 11, false, Ui.Muted, false)); r.Margin = new Thickness(0, 0, 4, 2); legend.Children.Add(r); }
        Item(Ui.Label("○", 12, false, Ui.Raw), Loc.T("tune.raw")); Item(Ui.Label("●", 12, false, Ui.Accent), Loc.T("tune.out"));
        Item(Zones.Swatch(Zones.Dead), Loc.T("tune.zone.dead")); Item(Zones.Swatch(Zones.Anti), Loc.T("tune.zone.anti")); Item(Zones.Swatch(Zones.Axis), Loc.T("tune.zone.axis")); Item(Zones.Swatch(Zones.Max), Loc.T("tune.zone.max"));

        System.Windows.Automation.AutomationProperties.SetName(View, Loc.T(titleKey) + " – " + Loc.T("a11y.stickview"));
        Children.Add(Ui.Card(Ui.Stack(Ui.Label(Loc.T(titleKey), 16, true), Ui.Mark(Ui.Stack(Ui.Mark(View, "tune.view"), legend), "tune.graph"),
            Ui.Label(Loc.T("tune.zone.hint"), 11, false, Ui.Muted), bypass, body)));

        bitsChips.Picked += i => { bits = ChipBits[i]; Raise(); };
        presetChips.Picked += i =>
        {
            var s = ShapePresets.With(Value, (ShapePreset)i);          // the four chips are Circular, Square, Cross, Native, in enum order
            inner = (int)s.Shape; outer = (int)Canon(s.Gate); SyncShapeChips(); Raise();
        };
        innerChips.Picked += i => { inner = i; SyncShapeChips(); Raise(); };
        outerChips.Picked += i => { outer = (int)GateChips[i]; SyncShapeChips(); Raise(); };
        foreach (var s in new[] { dead, anti, outerDead, gainX, gainY }) s.Changed += Raise;
        curveEd.Changed += Raise;
        bypass.Click += (_, _) => { body.IsEnabled = bypass.IsChecked != true; Raise(); };
    }

    /// <summary>The simple chips light up only when the advanced pair matches one of them; otherwise they are all greyed.</summary>
    void SyncShapeChips()
    {
        innerChips.Select(inner); outerChips.Select(Array.IndexOf(GateChips, (Outer)outer));      // native travel: no chip lit, the note says so
        nativeNote.Visibility = (Outer)outer == Outer.Native ? Visibility.Visible : Visibility.Collapsed;
        var p = ShapePresets.Of(Value);
        presetChips.Select(p == ShapePreset.Custom ? -1 : (int)p);
    }

    /// <summary>Simple mode hides the outer dead zone, the gains, the custom curve and the bypass; their values stay as they are (and keep applying).</summary>
    public void SetAdvanced(bool on) { foreach (var e in advancedOnly) e.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }

    void Raise() { UpdateGraph(); if (!loading) Changed?.Invoke(); }

    void UpdateGraph()
    {
        var v = Value;
        View.SetStick(v);
        curveEd.Refresh();      // the graph shows the response curve alone (dead zones, anti dead zone and quantisation are not part of it)
    }

    public double Dead => dead.Value;

    public Stick Value => new(bypass.IsChecked == true, (Inner)inner, (Outer)outer, dead.Value, anti.Value, outerDead.Value,
        gainX.Value, gainY.Value, bits, calX, calY, curveEd.Power,
        curveEd.Kind, curveEd.Sine, curveEd.Points, curveEd.Smooth, asym);

    public void Set(Stick s)
    {
        loading = true;
        try
        {
            bypass.IsChecked = s.Bypass; body.IsEnabled = !s.Bypass;
            bits = s.Bits; bitsChips.Select(Array.IndexOf(ChipBits, s.Bits));
            inner = (int)s.Shape; outer = (int)Canon(s.Gate); SyncShapeChips();
            dead.SetSilently(s.Dead); anti.SetSilently(s.Anti); outerDead.SetSilently(s.OuterDead);
            gainX.SetSilently(s.GainX); gainY.SetSilently(s.GainY);
            curveEd.Load(s.CurveType, s.Curve, s.SineAmount, s.CurvePoints, s.CurveSmooth);
            calX = s.X; calY = s.Y; asym = s.Asym;
        }
        finally { loading = false; }
        UpdateGraph();
    }
}

/// <summary>One trigger: start / end of travel and a sensitivity curve (power, sine or custom) with its graph.</summary>
internal sealed class TriggerEditor : StackPanel
{
    readonly LabeledSlider start, end;
    readonly CurveEditor curveEd = new("tune.trig.curve");
    bool loading;
    public event Action? Changed;

    public TriggerEditor(string titleKey)
    {
        Margin = new Thickness(0, 0, 8, 0);
        string pct(double v) => $"{v * 100:0} %";
        start = new(Loc.T("tune.trig.start"), 0, .6, 0, pct, .01);
        end = new(Loc.T("tune.trig.end"), .5, 1, 1, pct, .01);
        Children.Add(Ui.Label(Loc.T(titleKey), 14, true)); Children.Add(start); Children.Add(end); Children.Add(curveEd);
        foreach (var sl in new[] { start, end }) sl.Changed += () => { Refresh(); if (!loading) Changed?.Invoke(); };
        curveEd.Changed += () => { Refresh(); if (!loading) Changed?.Invoke(); };
        Refresh();
    }

    public void SetAdvanced(bool on) => curveEd.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    public TriggerSettings Value => new(start.Value, end.Value, curveEd.Power, curveEd.Kind, curveEd.Sine, curveEd.Points, curveEd.Smooth);

    public void Set(TriggerSettings t)
    {
        loading = true;
        try { start.SetSilently(t.Dead); end.SetSilently(t.Max); curveEd.Load(t.CurveType, t.Curve, t.SineAmount, t.CurvePoints, t.CurveSmooth); }
        finally { loading = false; }
        Refresh();
    }

    void Refresh()
    {
        curveEd.Refresh();
    }
}

internal sealed class TuningPage : Grid
{
    readonly Session session;
    readonly StickEditor left = new("tune.left"), right = new("tune.right");
    readonly TriggerEditor lt = new("tune.trig.left"), rt = new("tune.trig.right");
    readonly CheckBox link, linkTriggers, advanced;
    readonly RatePanel rates;
    bool loading; int seenRevision;

    /// <param name="openTest">Shows the Test tab, where the rate of the pad is measured.</param>
    public TuningPage(Session s, Action openTest)
    {
        session = s;
        link = new CheckBox { Content = Loc.T("tune.link"), Margin = new Thickness(0, 0, 0, 2) };
        linkTriggers = new CheckBox { Content = Loc.T("tune.trig.link"), Margin = new Thickness(0, 0, 0, 8) };
        advanced = Ui.Check(Loc.T("mode.adv"), s.Settings.AdvancedMode, v => { session.SaveSettings(x => x with { AdvancedMode = v }); session.NotifyModeChanged(); }, Loc.T("mode.adv.hint"));
        rates = new RatePanel(s, openTest);

        var sticks = new Grid();
        sticks.ColumnDefinitions.Add(new ColumnDefinition()); sticks.ColumnDefinitions.Add(new ColumnDefinition());
        SetColumn(right, 1); sticks.Children.Add(left); sticks.Children.Add(right);

        var trig = new Grid();
        trig.ColumnDefinitions.Add(new ColumnDefinition()); trig.ColumnDefinitions.Add(new ColumnDefinition());
        SetColumn(rt, 1); trig.Children.Add(lt); trig.Children.Add(rt);

        var page = Ui.Stack(Ui.Title("tune.title"), new Border { Height = 6 }, Ui.Mark(Ui.Stack(Ui.Row(Ui.Btn(Loc.T("guide.open"), (_, _) => OpenGuide())), Ui.Label(Loc.T("guide.open.hint"), 12, false, Ui.Muted)), "tune.guide"), new Border { Height = 6 }, Ui.Mark(advanced, "tune.advanced"), new Border { Height = 6 }, Ui.Mark(Ui.Stack(link, Ui.Label(Loc.T("tune.link.hint"), 11, false, Ui.Muted)), "tune.link"), new Border { Height = 8 }, sticks,
            Ui.Mark(Ui.Card(Ui.Stack(Ui.H2("tune.triggers"), linkTriggers, trig)), "tune.triggers"), rates);
        Children.Add(Ui.Scroll(page));

        left.Changed += () => { if (link.IsChecked == true) { loading = true; right.Set(left.Value with { X = right.Value.X, Y = right.Value.Y, Asym = right.Value.Asym }); loading = false; } Push(); };
        right.Changed += () => { if (link.IsChecked == true) { loading = true; left.Set(right.Value with { X = left.Value.X, Y = left.Value.Y, Asym = left.Value.Asym }); loading = false; } Push(); };
        lt.Changed += () => { if (linkTriggers.IsChecked == true) { loading = true; rt.Set(lt.Value); loading = false; } Push(); };
        rt.Changed += () => { if (linkTriggers.IsChecked == true) { loading = true; lt.Set(rt.Value); loading = false; } Push(); };
        rates.Changed += Push;
        LoadFromProfile(s.Bridge.Settings);
        ApplyMode();
        // The page is kept alive between visits: whatever changed the working profile meanwhile (calibration, loading, undo) is re-read here,
        // so a later edit of one slider can never write back stale values.
        session.ProfileChanged += origin => { if (origin != "tuning") Dispatcher.BeginInvoke(() => Reload()); };
        session.ModeChanged += () => Dispatcher.BeginInvoke(() => ApplyMode());
    }

    static TuneGuideWindow? guide;
    void OpenGuide()
    {
        if (guide is { IsVisible: true } open) { open.Activate(); return; }
        guide = new TuneGuideWindow(session) { Owner = Window.GetWindow(this) }; guide.Closed += (_, _) => guide = null; guide.Show();
    }

    void ApplyMode()
    {
        bool adv = session.Settings.AdvancedMode;
        if (advanced.IsChecked != adv) advanced.IsChecked = adv;
        left.SetAdvanced(adv); right.SetAdvanced(adv); lt.SetAdvanced(adv); rt.SetAdvanced(adv); rates.SetAdvanced(adv);
    }

    void Reload() { if (seenRevision != session.Revision) LoadFromProfile(session.Bridge.Settings); }

    void Push()
    {
        if (loading) return;
        // Only the edited controls are written, on top of the LATEST profile: nothing else in it is rebuilt from what the page happens to show.
        var cur = session.Bridge.Settings;
        var p = cur with
        {
            Left = left.Value, Right = right.Value, OutputHz = rates.OutputHz, ReadHz = rates.ReadHz,
            LeftTrigger = lt.Value == cur.LT ? cur.LeftTrigger : lt.Value,        // an untouched default stays "none", so putting a value back really gives the saved profile back
            RightTrigger = rt.Value == cur.RT ? cur.RightTrigger : rt.Value,
        };
        if (session.UpdateProfile(p, "tuning")) seenRevision = session.Revision;
        else Dispatcher.BeginInvoke(() => LoadFromProfile(session.Bridge.Settings));     // refused: the controls go back to what is really applied
    }

    public void LoadFromProfile(Profile p)
    {
        loading = true;
        try { left.Set(p.Left); right.Set(p.Right); lt.Set(p.LT); rt.Set(p.RT); rates.Set(p.ReadHz, p.OutputHz); seenRevision = session.Revision; }
        finally { loading = false; }
    }

    public void Tick(Snapshot s)
    {
        if (seenRevision != session.Revision) Reload();
        left.View.Set(s.Raw.L, s.Output.L, 0);
        right.View.Set(s.Raw.R, s.Output.R, 0);
        rates.Tick(s);
    }
}
