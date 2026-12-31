using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace ProInput;

/// <summary>Which saved calibration goes with the pad, the guided calibration (rest → returns to the centre → big circles) and the asymmetry measurement. Results are saved under a name
/// (the pad's), apart from the profiles: see CalibrationBook.</summary>
internal sealed class CalibrationPage : Grid
{
    readonly Session session;
    readonly CalibrationSession cal = new() { CenterSeconds = 3, MeasureReturns = true };
    readonly StickView lv = new(), rv = new();
    readonly TextBlock stepTitle = Ui.Label("", 16, true), stepDesc = Ui.Label("", 13, false, Ui.Muted), result = Ui.Label("", 13), warn = Ui.Label("", 13, false, Ui.Warn);
    readonly ProgressBar progress = new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 8) };
    readonly Button start, skip, apply, undoBtn, rename, delete;
    readonly ComboBox calBox = Ui.Combo(); readonly CheckBox autoBox;
    readonly TextBlock padInfo = Ui.Label("", 13, false, Ui.Muted), calInfo = Ui.Label("", 13), calNote = Ui.Label("", 13, false, Ui.Warn);
    int seenCal = -1; bool filling, profileTouched;
    readonly Action stopCal; readonly FilterCard filters;
    readonly CheckBox applyCenter, applyDead, applyRim, rimOn; readonly StackPanel choices, applyMode, rimMode; readonly ChipSelector applyModeChips, rimModeChips; readonly TextBlock applyModeHint = ModeHint(), rimModeHint = ModeHint(), rimNow = ModeHint();
    readonly LabeledSlider rimMargin; readonly System.Windows.Threading.DispatcherTimer rimLater = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly TextBlock deadText = Ui.Label(""), lapText = Ui.Label("", 15, true, Ui.Accent);

    // asymmetry measured with a spacer ring around the stem (experimental)
    readonly RingCapture ring = new();
    // the measurements of each stick stay, on screen too, until they are applied or forgotten; and the pad and centre / range they were made with
    readonly RingSeries[] series = [new(), new()]; readonly (AxisCal X, AxisCal Y, string Pad)[] ringBase = new (AxisCal, AxisCal, string)[2];
    readonly StickAsym?[] shown = new StickAsym?[2];
    readonly StickView[] ringViews = [new(), new()]; readonly TextBlock[] ringDots = [Ui.Label("", 13), Ui.Label("", 13)];
    readonly TextBlock asymRun = Ui.Label("", 15, true, Ui.Accent);
    readonly TextBlock asymState = Ui.Label("", 13), asymResult = Ui.Label("", 13), asymWarn = Ui.Label("", 13, false, Ui.Warn);
    readonly ProgressBar asymProgress = new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 8) };
    readonly Button ringLeft, ringRight, ringStop, asymApply, asymForget, asymDelete;
    readonly CheckBox asymOn;
    readonly double[]?[] circles = new double[]?[2], left = new double[]?[2];      // the perfect circle of each series; the outline left once corrected
    int ringSide = -1;      // 0 = left, 1 = right
    readonly string[] ringText = ["", ""], ringNote = ["", ""];
    readonly Border pop; readonly TextBlock popTitle = Ui.Label("", 20, true), popText = Ui.Label("", 14); readonly WrapPanel popButtons = new() { HorizontalAlignment = HorizontalAlignment.Center };

    public CalibrationPage(Session s)
    {
        session = s; stopCal = () => { if (cal.Phase is CalPhase.Idle or CalPhase.Done) return; cal.Cancel(); Update(); }; filters = new FilterCard(s, Refill); Ui.Mark(filters, "cal.filters");
        start = Ui.Btn(Loc.T("cal.start"), (_, _) => { if (!session.Bridge.Snapshot.Connected) return; StopRing(); cal.Start(StickFeed.Now); warn.Text = ""; result.Text = ""; Update(); }, true);
        skip = Ui.Btn(Loc.T("cal.ret.skip"), (_, _) => { if (cal.Phase == CalPhase.Range) cal.SkipLaps(); else cal.SkipReturns(StickFeed.Now); Update(); });
        apply = Ui.Btn(Loc.T("btn.apply"), (_, _) => Apply(), true);
        undoBtn = Ui.Btn(Loc.T("btn.undo"), (_, _) => Undo());
        rename = Ui.Btn(Loc.T("cal.rename"), (_, _) => Rename()); delete = Ui.Btn(Loc.T("btn.delete"), (_, _) => Delete());
        autoBox = Ui.Check(Loc.T("cal.auto"), true, on => { session.SetCalibrationAuto(on); Refill(); }, Loc.T("cal.auto.hint"));
        System.Windows.Automation.AutomationProperties.SetName(calBox, Loc.T("cal.used"));
        calBox.MinWidth = 260; calBox.Margin = new Thickness(0, 0, 8, 0); calBox.VerticalAlignment = VerticalAlignment.Center;
        calBox.SelectionChanged += (_, _) => { if (!filling && calBox.SelectedIndex >= 0) { Report(session.ChooseCalibration(calBox.SelectedIndex == 0 ? null : (string)calBox.Items[calBox.SelectedIndex])); Refill(); } };
        undoBtn.Visibility = System.Windows.Visibility.Collapsed;
        // three independent corrections: any of them alone, or together
        applyCenter = Ui.Check(Loc.T("cal.applycenter"), true, _ => ShowDead(), Loc.T("cal.applycenter.hint"));
        (applyMode, applyModeChips) = ModePart(applyModeHint, full => ShowMode(applyModeChips!, applyModeHint, full, MeasuredClipped));
        applyRim = Ui.Check(Loc.T("cal.rim.apply"), false, on => applyMode.Visibility = UpdateView.If(on), Loc.T("cal.rim.hint"));
        applyMode.Visibility = System.Windows.Visibility.Collapsed; ShowMode(applyModeChips, applyModeHint, true, false);
        applyDead = Ui.Check("", true, _ => { }); applyDead.Content = Ui.Stack(deadText, Ui.Label(Loc.T("cal.applydead.hint"), 12, false, Ui.Muted));
        choices = Ui.Stack(new Border { Height = 8 }, Ui.Label(Loc.T("cal.choices"), 13, true, Ui.Muted), applyCenter, applyRim, applyMode, applyDead, new Border { Height = 8 });
        (rimMode, rimModeChips) = ModePart(rimModeHint, full => EditRim((r, x, y) => r.Use(r.On, full, x, y)));
        rimMargin = new LabeledSlider(Loc.T("cal.rim.margin"), 0, StickRim.MostMargin, StickRim.NewMargin, v => (v * 100).ToString("0.0") + " %", .005, Loc.T("cal.rim.margin.hint"));
        rimMargin.Changed += () => { rimLater.Stop(); rimLater.Start(); };      // one save when the slider pauses, not one per step
        rimLater.Tick += (_, _) => { rimLater.Stop(); double m = rimMargin.Value; EditRim((r, _, _) => r with { Margin = m }); };
        rimMode.Children.Add(rimMargin); rimMode.Children.Add(rimNow);
        rimOn = Ui.Check(Loc.T("cal.rim.on"), true, on => EditRim((r, _, _) => r with { On = on }), Loc.T("cal.rim.hint"));

        ringLeft = Ui.Btn(Loc.T("cal.asym.left"), (_, _) => StartRing(0), true);
        ringRight = Ui.Btn(Loc.T("cal.asym.right"), (_, _) => StartRing(1), true);
        ringStop = Ui.Btn(Loc.T("cal.asym.stop"), (_, _) => StopRing());
        asymApply = Ui.Btn(Loc.T("cal.asym.apply"), (_, _) => ApplyAsym(), true);
        asymForget = Ui.Btn(Loc.T("cal.asym.forget"), (_, _) => { ForgetRing(0); ForgetRing(1); ShowRing(); UpdateAsym(); }); asymForget.ToolTip = Loc.T("cal.asym.forget.hint");
        asymDelete = Ui.Btn(Loc.T("cal.asym.delete"), (_, _) => DeleteAsym());
        var asymButtons = new WrapPanel();      // wraps in a narrow window
        foreach (var btn in new[] { ringLeft, ringRight, ringStop, asymApply, asymForget, asymDelete }) { btn.Margin = new Thickness(0, 0, 8, 8); asymButtons.Children.Add(btn); }
        asymOn = Ui.Check(Loc.T("cal.asym.on"), true, ToggleAsym, Loc.T("cal.asym.on.hint"));

        var views = new Grid();
        views.ColumnDefinitions.Add(new ColumnDefinition()); views.ColumnDefinitions.Add(new ColumnDefinition());
        SetColumn(rv, 1); views.Children.Add(lv); views.Children.Add(rv);

        var ringGrid = new Grid(); ringGrid.ColumnDefinitions.Add(new ColumnDefinition()); ringGrid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 2; i++)
        {
            var name = Ui.Label(SideName(i), 13, true); name.HorizontalAlignment = ringDots[i].HorizontalAlignment = HorizontalAlignment.Center;
            var col = Ui.Stack(name, ringViews[i], ringDots[i]); SetColumn(col, i); ringGrid.Children.Add(col);
        }

        foreach (var t in new[] { stepDesc, result, warn, calInfo, calNote, asymResult, asymWarn }) Ui.HideEmpty(t);
        var page = Ui.Stack(Ui.Title("cal.title"), Ui.Sub(Loc.T("cal.intro")), new Border { Height = 12 },
            Ui.Mark(Ui.Card(Ui.Stack(Ui.H2("cal.used"), padInfo, new Border { Height = 8 }, Ui.Row(calBox, rename, delete), calInfo, calNote, rimOn, rimMode, autoBox)), "cal.choice"),
            Ui.Mark(Ui.Card(Ui.Stack(stepTitle, stepDesc, lapText, progress, views, result, warn, choices, new Border { Height = 8 }, Ui.Row(apply, start, skip, undoBtn))), "cal.card"),
            Ui.Mark(Ui.Card(Ui.Stack(Ui.H2("cal.asym.title"), Ui.Sub(Loc.T("cal.asym.desc")), Ui.Label(Loc.T("cal.asym.how"), 13), new Border { Height = 8 },
                asymState, asymOn, new Border { Height = 8 }, ringGrid, asymRun, asymProgress, new Border { Height = 8 }, asymButtons, asymResult, asymWarn)), "cal.asym"), filters);
        Ui.Mark(start, "cal.start"); Ui.Mark(choices, "cal.fixes"); Ui.Mark(applyCenter, "cal.center");
        Children.Add(Ui.Scroll(page));

        // message over the page after each measurement: the eyes are on the stick, not on the small text
        popTitle.TextAlignment = popText.TextAlignment = TextAlignment.Center;
        var card = Ui.Card(Ui.Stack(popTitle, new Border { Height = 10 }, popText, new Border { Height = 16 }, popButtons), 24);
        card.MaxWidth = 520; card.Margin = new Thickness(24); card.VerticalAlignment = VerticalAlignment.Center; card.BorderBrush = Ui.Accent; card.BorderThickness = new Thickness(2);
        pop = new Border { Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(190, 0, 0, 0)), Child = card, Visibility = System.Windows.Visibility.Collapsed, Focusable = true };
        KeyboardNavigation.SetTabNavigation(pop, KeyboardNavigationMode.Cycle);
        pop.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { ClosePop(); e.Handled = true; } };
        Children.Add(pop);
        Update(); Refill();
    }

    /// <summary>The guided tour explains the three corrections: they are shown during the tour even without a measurement.</summary>
    public void Touring(bool on)
    {
        touring = on; choices.IsEnabled = !on;
        if (on && deadText.Text == "") deadText.Text = Loc.T("cal.applydead", "…", "…");
        Update();
    }
    bool touring;

    // ---- saved calibrations ----

    /// <summary>The profile as the engine really runs it: the working profile with the calibration in use laid over it.</summary>
    Profile Combined => session.Bridge.Calibration.ApplyTo(session.Bridge.Settings);

    void Report(string? error) { if (error != null) Ui.Error(Loc.T("cal.saveerror", error)); }

    /// <summary>Redraws everything that depends on the calibration in use or on the list.</summary>
    void Refill()
    {
        seenCal = session.CalRevision; var book = session.Calibrations; var a = session.ActiveCalibration; var pad = session.CalPad;
        filling = true;
        try
        {
            calBox.Items.Clear(); calBox.Items.Add(Loc.T("cal.none"));
            foreach (var e in book.Entries) calBox.Items.Add(e.Name);
            calBox.SelectedIndex = 1 + book.Entries.FindIndex(e => e.Name == a.Entry?.Name);      // by position: a calibration may be called "None"; not found = -1 = none
            autoBox.IsChecked = book.Auto;
        }
        finally { filling = false; }
        rename.IsEnabled = delete.IsEnabled = a.Entry != null;
        padInfo.Text = pad == null ? Loc.T("pad.none") : Loc.T(pad.Unique ? "cal.pad.unique" : "cal.pad.model", string.IsNullOrWhiteSpace(pad.Name) ? pad.Model : $"{pad.Name} ({pad.Model})");
        calInfo.Text = a.Entry is not { } cur ? "" : Loc.T("cal.content", Loc.T(cur.Cal.Left.X != null || cur.Cal.Right.X != null ? "cal.yes" : "cal.no"), Side(cur.Cal.Left), Side(cur.Cal.Right));
        var bc = session.Bridge.Calibration; bool rim = bc.Left.Rim != null || bc.Right.Rim != null;
        rimOn.Visibility = rim ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed; rimOn.IsChecked = bc.Left.Rim is { On: true } || bc.Right.Rim is { On: true };
        rimMode.Visibility = UpdateView.If(rimOn.IsChecked == true); ShowMode(rimModeChips, rimModeHint, (bc.Left.Rim ?? bc.Right.Rim)?.Full ?? true, bc.Left.Rim is { Clipped: true } || bc.Right.Rim is { Clipped: true });
        if (!rimLater.IsEnabled) rimMargin.SetSilently((bc.Left.Rim ?? bc.Right.Rim)?.Margin ?? StickRim.NewMargin);
        calNote.Text = a.Reason switch
        {
            CalReason.LastUsed when pad != null && book.Entries.Count > 1 => Loc.T("cal.why.lastused"),
            CalReason.OtherPad => Loc.T("cal.why.otherpad"),
            CalReason.AutoOff when book.Entries.Count > 0 => Loc.T("cal.why.autooff"),
            _ => "",
        };
        for (int i = 0; i < 2; i++)
            if (session.CalPad != null && series[i].Count > 0 && ringBase[i] != RingBase(i)) { bool lost = !series[i].Applied; ForgetRing(i); if (lost) ringNote[i] = Loc.T("cal.asym.lost"); ShowRing(); }
        filters.Refill(); UpdateAsym();
        static string Side(StickCal c) => c.Asym is { } x ? (x.Asymmetry * 100).ToString("0.0") + " %" + (x.On ? "" : " (" + Loc.T("cal.asym.offshort") + ")") : Loc.T("cal.no");
    }

    /// <summary>The name to save under: the calibration in use, or the pad's own name for a first one. Null = cancelled.</summary>
    string? AskName()
    {
        var active = session.ActiveCalibration.Entry?.Name;
        var n = Ui.Ask(Loc.T("cal.askname"), active ?? SuggestedName());
        n = n == null ? null : CalibrationBook.CleanName(n);
        if (string.IsNullOrEmpty(n)) return null;
        bool other = session.Calibrations.Find(n) != null && !string.Equals(n, active, StringComparison.OrdinalIgnoreCase);
        return other && !Ui.Confirm(Loc.T("cal.confirmreplace", n)) ? null : n;
    }
    string SuggestedName() => session.CalPad?.Name is { Length: > 0 } n && !n.Contains("XInput", StringComparison.OrdinalIgnoreCase) ? n : Loc.T("cal.defaultname");

    void Rename()
    {
        if (session.ActiveCalibration.Entry is not { } e || Ui.Ask(Loc.T("cal.askname"), e.Name) is not { } n) return;
        n = CalibrationBook.CleanName(n);
        if (session.Calibrations.Find(n) is { } o && o.Name != e.Name) { Ui.Info(Loc.T("cal.nametaken", n)); return; }
        Report(session.RenameCalibration(e.Name, n)); Refill();
    }

    void Delete()
    {
        if (session.ActiveCalibration.Entry is not { } e || !Ui.Confirm(Loc.T("cal.confirmdelete", e.Name))) return;
        Report(session.DeleteCalibration(e.Name)); profileTouched = false; undoBtn.Visibility = System.Windows.Visibility.Visible; Refill();
    }

    void Undo()
    {
        bool done = session.UndoCalibration(); if (profileTouched) { profileTouched = false; done |= session.UndoLast(); }
        if (done) result.Text = Loc.T("cal.undone");
        undoBtn.Visibility = System.Windows.Visibility.Collapsed; Refill();
    }

    // the two ways of making the outline round (see StickRim.Full)
    static TextBlock ModeHint() => Ui.Label("", 12, false, Ui.Muted);
    static (StackPanel, ChipSelector) ModePart(TextBlock hint, Action<bool> picked)
    {
        var chips = new ChipSelector([Loc.T("cal.rim.full"), Loc.T("cal.rim.cut")], 2); chips.Picked += i => picked(i == 0);
        System.Windows.Automation.AutomationProperties.SetName(chips, Loc.T("cal.rim.mode"));
        var part = Ui.Stack(chips, hint); part.Margin = new Thickness(28, 0, 0, 8); part.MaxWidth = 560; part.HorizontalAlignment = HorizontalAlignment.Left; return (part, chips);
    }
    static void ShowMode(ChipSelector chips, TextBlock hint, bool full, bool clipped) { chips.Select(full ? 0 : 1); hint.Text = Loc.T(!full ? "cal.rim.cut.hint" : clipped ? "cal.rim.clipped" : "cal.rim.full.hint"); }
    /// <summary>The stick just measured belongs to a pad that cuts its own axes.</summary>
    bool MeasuredClipped => new[] { cal.Left, cal.Right }.Any(r => r?.Rim is { } m && m.IsClipped(r.X, r.Y));

    void EditRim(Func<StickRim, AxisCal, AxisCal, StickRim> edit)
    {
        var c = session.Bridge.Calibration;
        for (int i = 0; i < 2; i++) if (c.Side(i).Rim is { } r) c = c.WithSide(i, c.Side(i) with { Rim = edit(r, c.Side(i).X ?? new(), c.Side(i).Y ?? new()) });
        Report(session.EditCalibration(c, false)); Refill();
    }

    // ---- asymmetry ----

    static StickAsym? AsymOf(Profile p, int side) => side == 0 ? p.Left.Asym : p.Right.Asym;
    static Stick StickOf(Profile p, int side) => side == 0 ? p.Left : p.Right;
    static PadCal WithAsym(PadCal c, int side, StickAsym? a) => c.WithSide(side, c.Side(side) with { Asym = a });
    static string SideName(int side) => Loc.T(side == 0 ? "tune.left" : "tune.right");
    static Vec Calibrated(Vec raw, Stick s) => new(s.CalX.Apply(raw.X), s.CalY.Apply(raw.Y));
    static double[] Circle(double r) { var o = new double[72]; Array.Fill(o, r); return o; }

    void StartRing(int side)
    {
        ClosePop();
        if (!session.Bridge.Snapshot.Connected) { asymWarn.Text = Loc.T("cal.asym.nopad"); return; }
        if (cal.Phase != CalPhase.Idle) { cal.Cancel(); Update(); }
        var s = StickOf(Combined, side);
        if (ringBase[side] != RingBase(side)) { ForgetRing(side); ringBase[side] = RingBase(side); }      // another pad, or a new centre: earlier measurements cannot be averaged with this one
        ringSide = side; left[side] = null; ring.Start();
        ringNote[side] = s.Bypass ? Loc.T("cal.asym.bypass") : s.X == null || s.Y == null ? Loc.T("cal.asym.nocal") : "";
        ShowRing(); UpdateAsym();
    }

    (AxisCal X, AxisCal Y, string Pad) RingBase(int side) { var s = StickOf(Combined, side); return (s.CalX, s.CalY, session.CalPad?.Key ?? ""); }
    void ForgetRing(int side) { series[side].Clear(); circles[side] = left[side] = null; ringText[side] = ringNote[side] = ""; }

    /// <summary>The results of both sticks, one under the other. They stay while the other stick is measured.</summary>
    void ShowRing() { asymResult.Text = string.Join("\n\n", ringText.Where(t => t.Length > 0)); asymWarn.Text = string.Join("\n", Enumerable.Range(0, 2).Where(i => ringNote[i].Length > 0).Select(i => SideName(i) + " : " + ringNote[i])); }
    bool CanApply(int side) => series[side].CanApply && ringBase[side] == RingBase(side);      // not over another centre

    void StopRing()
    {
        if (ringSide < 0) return;
        ring.Stop(); ringSide = -1; ShowRing(); UpdateAsym();
    }

    void FinishRing()
    {
        int side = ringSide, other = 1 - side; ringSide = -1; var set = series[side];
        var active = AsymOf(Combined, side) is { On: true } on ? on : null;
        var r = ring.Result(); var outcome = set.Add(r, active != null); var rest = active == null ? null : ring.Result(active);
        string P(double v) => (v * 100).ToString("0.0") + " %";
        double At(double deg) => r.Fit.R * r.Fit.FactorAt(deg * Math.PI / 180);
        var lines = new List<string>
        {
            Loc.T("cal.asym.result", SideName(side), P(r.Asymmetry), P(r.Repeat), P(r.Fit.R)),
            Loc.T("cal.asym.dirs", P(At(90)), P(At(270)), P(At(180)), P(At(0))),
        };
        if (set.Count > 1) lines.Add(Loc.T("cal.asym.mean", set.Count, P(set.Mean!.Asymmetry), P(set.Disagreement)));
        if (rest != null) lines.Add(Loc.T("cal.asym.after", P(rest.Asymmetry)));
        ringText[side] = string.Join("\n", lines);
        if (set.Mean != null) circles[side] = Circle(set.Mean.R);

        var notes = new List<string>(); string bad = Loc.T("cal.asym.bad." + r.Verdict.ToString().ToLowerInvariant());
        if (outcome == RingOutcome.Refused) notes.Add(bad);
        else if (outcome == RingOutcome.OtherRing) notes.Add(Loc.T("cal.asym.otherring", P(r.Fit.R), P(set.Mean!.R)));
        else if (outcome == RingOutcome.Kept)
        {
            if (r.Negligible) notes.Add(Loc.T("cal.asym.small"));
            if (!set.Complete) notes.Add(Loc.T("cal.asym.again", RingSeries.Wanted - set.Count));
            if (set.Doubtful) notes.Add(Loc.T("cal.asym.differ"));
            if (r.OffCentre) notes.Add(Loc.T("cal.asym.offcentre", P(r.Fit.Offset)));
        }
        else { left[side] = rest!.Fit.Outline(72); circles[side] = Circle(rest.Fit.R); }
        var st = StickOf(Combined, side);
        if (st.X == null || st.Y == null) notes.Add(Loc.T("cal.asym.nocal"));
        if (st.Bypass) notes.Add(Loc.T("cal.asym.bypass"));
        ringNote[side] = string.Join("\n", notes); ShowRing();
        Log.Info($"Asymmetry {(side == 0 ? "left" : "right")}: {outcome}, {r.Verdict}, {P(r.Asymmetry)}, laps differ by {P(r.Repeat)}, {r.Points} points ({r.Rejected} dropped), {r.Fit}; {set.Count} kept" + (set.Mean is { } mean ? $", mean {P(mean.Asymmetry)}, they differ by {P(set.Disagreement)}" : "") + (rest != null ? $", left with the correction {P(rest.Asymmetry)}" : ""));
        UpdateAsym();

        string name = SideName(side); (string, Action) close = (Loc.T("cal.pop.close"), ClosePop);
        (string, Action) again = (Loc.T("cal.pop.retry"), () => StartRing(side)), otherStick = (Loc.T(other == 0 ? "cal.asym.left" : "cal.asym.right"), () => StartRing(other)), use = (Loc.T("cal.asym.apply"), () => { ClosePop(); ApplyAsym(); });
        switch (outcome)
        {
            case RingOutcome.Refused: ShowPop(false, Loc.T("cal.pop.bad", name), bad, again, close); break;
            case RingOutcome.OtherRing: ShowPop(false, Loc.T("cal.pop.bad", name), notes[0], again, close); break;
            case RingOutcome.Check: ShowPop(true, Loc.T("cal.pop.check", name, P(rest!.Asymmetry)), Loc.T("cal.pop.check.text", P(r.Asymmetry), P(r.Fit.R)), close); break;
            case RingOutcome.Kept when !set.Complete: ShowPop(true, Loc.T("cal.pop.kept", name, set.Count, RingSeries.Wanted), Loc.T("cal.pop.replace"), (Loc.T("cal.pop.next", set.Count + 1), () => StartRing(side)), close); break;
            default:
                string text = Loc.T("cal.pop.all.text", P(set.Mean!.Asymmetry), P(set.Disagreement)) + (set.Doubtful ? "\n\n" + Loc.T("cal.asym.differ") : "");
                if (!CanApply(side)) ShowPop(false, Loc.T("cal.pop.all", name, set.Count), Loc.T("cal.asym.bad.toolarge"), close);
                else if (series[other] is { Complete: false, Applied: false }) ShowPop(true, Loc.T("cal.pop.all", name, set.Count), text + "\n\n" + Loc.T("cal.pop.all.other"), otherStick, use, close);
                else ShowPop(true, Loc.T("cal.pop.all", name, set.Count), text, use, close);
                break;
        }
    }

    /// <summary>The first button is the one to go on with.</summary>
    void ShowPop(bool good, string title, string text, params (string Text, Action Do)[] buttons)
    {
        popTitle.Text = (good ? "✔ " : "▲ ") + title; popTitle.Foreground = good ? Ui.Ok : Ui.Warn; popText.Text = text; popButtons.Children.Clear();
        for (int i = 0; i < buttons.Length; i++)
        {
            var act = buttons[i].Do; var b = Ui.Btn(buttons[i].Text, (_, _) => act(), i == 0); b.Margin = new Thickness(4); popButtons.Children.Add(b);
        }
        pop.Visibility = System.Windows.Visibility.Visible;
        Dispatcher.BeginInvoke(() => { if (IsVisible && pop.IsVisible) pop.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);      // Escape closes; the buttons are one Tab away, so a key pressed by chance starts nothing
    }
    void ClosePop() { pop.Visibility = System.Windows.Visibility.Collapsed; popButtons.Children.Clear(); }

    void ApplyAsym()
    {
        var sides = Enumerable.Range(0, 2).Where(CanApply).ToList(); if (sides.Count == 0) return;
        var next = session.Bridge.Calibration; foreach (int i in sides) next = WithAsym(next, i, series[i].Mean! with { On = true });
        string? name = session.ActiveCalibration.Entry?.Name;
        if (name != null) Report(session.EditCalibration(next, true));
        else { name = AskName(); if (name == null) return; Report(session.SaveCalibration(name, next)); }
        profileTouched = false;
        foreach (int i in sides) { series[i].MarkApplied(); circles[i] = left[i] = null; ringText[i] = ringNote[i] = ""; }
        Log.Info($"Asymmetry correction applied: {string.Join(", ", sides.Select(i => (i == 0 ? "left " : "right ") + series[i].Mean))}");
        ShowRing(); asymResult.Text = "✔ " + Loc.T("cal.asym.applied", string.Join(" + ", sides.Select(SideName)), name); undoBtn.Visibility = System.Windows.Visibility.Visible; Refill();
    }

    void ToggleAsym(bool on)
    {
        var c = session.Bridge.Calibration;
        for (int i = 0; i < 2; i++) if (c.Side(i).Asym is { } a) c = WithAsym(c, i, a with { On = on });
        Report(session.EditCalibration(c, false)); Refill();
    }

    void DeleteAsym()
    {
        for (int i = 0; i < 2; i++) if (series[i].Applied) ForgetRing(i);
        Report(session.EditCalibration(WithAsym(WithAsym(session.Bridge.Calibration, 0, null), 1, null), true)); profileTouched = false;
        asymResult.Text = "✔ " + Loc.T("cal.asym.deleted"); asymWarn.Text = "";
        undoBtn.Visibility = System.Windows.Visibility.Visible; Refill();
    }

    void UpdateAsym()
    {
        static System.Windows.Visibility Vis(bool v) => v ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        var p = Combined; shown[0] = p.Left.Asym; shown[1] = p.Right.Asym;
        string Line(int i) => SideName(i) + " : " + (shown[i] is not { } a ? Loc.T("cal.asym.none") : Loc.T(a.On ? "cal.asym.active" : "cal.asym.off", (a.Asymmetry * 100).ToString("0.0") + " %")) + (CanApply(i) ? "   ·   " + Loc.T("cal.asym.pending") : "");
        asymState.Text = Line(0) + "\n" + Line(1);
        bool any = shown[0] != null || shown[1] != null, running = ringSide >= 0;
        asymOn.Visibility = Vis(any); asymOn.IsChecked = shown[0] is { On: true } || shown[1] is { On: true };
        asymRun.Visibility = Vis(running);
        if (running) asymRun.Text = series[ringSide] is { Applied: true } && shown[ringSide] is { On: true } ? Loc.T("cal.asym.running.check", SideName(ringSide)) : Loc.T("cal.asym.running", SideName(ringSide), series[ringSide].Count + 1, Math.Max(RingSeries.Wanted, series[ringSide].Count + 1));
        for (int i = 0; i < 2; i++) ShowDots(i);
        ringLeft.IsEnabled = ringRight.IsEnabled = !running; ringStop.Visibility = asymProgress.Visibility = Vis(running);
        asymApply.Visibility = Vis(!running && (CanApply(0) || CanApply(1)));
        asymApply.Content = Loc.T("cal.asym.apply") + (CanApply(0) && CanApply(1) ? $" ({SideName(0)} + {SideName(1)})" : CanApply(0) ? $" ({SideName(0)})" : CanApply(1) ? $" ({SideName(1)})" : "");
        asymForget.Visibility = Vis(!running && series.Any(l => l.Count > 0));
        asymDelete.Visibility = Vis(!running && any);
    }

    /// <summary>Under each stick: one dot per measurement, in the colour of its outline.</summary>
    void ShowDots(int side)
    {
        var t = ringDots[side]; var set = series[side]; t.Inlines.Clear();
        if (set.Applied) { t.Inlines.Add(new System.Windows.Documents.Run(Loc.T("cal.asym.dots.applied")) { Foreground = Ui.Ok }); return; }
        for (int i = 0; i < Math.Max(RingSeries.Wanted, set.Count); i++)
        {
            bool done = i < set.Count, now = ringSide == side && i == set.Count; var c = Zones.Traces[i % Zones.Traces.Length];
            t.Inlines.Add(new System.Windows.Documents.Run((done ? "● " : now ? "◐ " : "○ ") + (i + 1) + "    ") { Foreground = done ? new System.Windows.Media.SolidColorBrush(c) : now ? Ui.Accent : Ui.Muted });
        }
        t.Inlines.Add(new System.Windows.Documents.Run(Loc.T("cal.asym.dots", Math.Min(set.Count, RingSeries.Wanted), RingSeries.Wanted)) { Foreground = Ui.Muted });
    }

    void Update()
    {
        switch (cal.Phase)
        {
            case CalPhase.Idle: stepTitle.Text = Loc.T("cal.title"); stepDesc.Text = Loc.T("cal.intro"); progress.Value = 0; break;
            case CalPhase.Center: stepTitle.Text = Loc.T("cal.step1"); stepDesc.Text = Loc.T("cal.step1.desc"); break;
            case CalPhase.Returns: stepTitle.Text = Loc.T("cal.ret.step"); stepDesc.Text = Loc.T("cal.ret.desc"); break;
            case CalPhase.Range: stepTitle.Text = Loc.T("cal.step2"); stepDesc.Text = Loc.T("cal.step2.desc"); break;
            case CalPhase.Done: stepTitle.Text = "✔ " + Loc.T("cal.done"); stepDesc.Text = ""; progress.Value = 1; break;
        }
        bool running = cal.Phase is CalPhase.Center or CalPhase.Returns or CalPhase.Range;
        bool turns = cal.Phase == CalPhase.Range; if (running) session.Bridge.Feed.Begin(stopCal); else session.Bridge.Feed.End(stopCal);
        skip.Visibility = turns || cal.Phase == CalPhase.Returns ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        skip.Content = Loc.T(turns ? "cal.laps.skip" : "cal.ret.skip"); skip.ToolTip = Loc.T(turns ? "cal.laps.skip.hint" : "cal.ret.skip.hint");
        lapText.Visibility = turns ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed; if (turns) ShowLaps();
        start.Visibility = running ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible; progress.Visibility = running ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        apply.Visibility = cal.Phase == CalPhase.Done ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed; choices.Visibility = touring ? System.Windows.Visibility.Visible : apply.Visibility;
        if (cal.Phase == CalPhase.Done) ShowResult();
    }

    void ShowLaps()
    {
        string One(int i) => SideName(i) + " : " + (cal.LapsDone(i) ? "✔" : cal.NeedsMore(i) ? Loc.T("cal.laps.more") : Loc.T("cal.laps.count", (int)cal.Turns(i), CalibrationSession.Laps));
        string text = One(0) + "   ·   " + One(1); if (lapText.Text != text) lapText.Text = text;
    }

    /// <summary>The dead zone that goes with the choice made for the centre: without the centre correction it has to hide the offset too.</summary>
    void ShowDead()
    {
        string P(StickCalResult? r) => r is not { CenterStable: true } ? "–" : ((applyCenter.IsChecked == true ? r : r.AroundZero()).RecommendedDead * 100).ToString("0.#") + " %";
        deadText.Text = Loc.T("cal.applydead", P(cal.Left), P(cal.Right));
    }

    void ShowResult()
    {
        string Line(string name, StickCalResult? r) => r == null ? "" :
            $"{name}: {Loc.T("cal.center")} X {r.X.Center * 100:+0.0;-0.0;0.0} % / Y {r.Y.Center * 100:+0.0;-0.0;0.0} %   ·   {Loc.T("cal.noise")} {r.Noise * 100:0.0} %   ·   {Loc.T("cal.recdead")} {r.RecommendedDead * 100:0.#} %";
        result.Text = Line(Loc.T("tune.left"), cal.Left) + "\n" + Line(Loc.T("tune.right"), cal.Right);
        string Back(string name, StickCalResult? r) => r?.Returns is not { } b ? $"{name}: {Loc.T("cal.ret.none")}" : $"{name}: {Loc.T("cal.ret.result", (b.Radius * 100).ToString("0.0"), (r.SingleReleaseError * 100).ToString("0.0"))}";
        result.Text += "\n" + Loc.T("cal.ret.title") + "\n" + Back(Loc.T("tune.left"), cal.Left) + "\n" + Back(Loc.T("tune.right"), cal.Right);
        string Rim(string name, StickCalResult? r) => r?.Rim is not { } m ? $"{name}: {Loc.T("cal.rim.none")}" : $"{name}: {Loc.T("cal.rim.result", (m.Error * 100).ToString("0.0"), (m.Min * 100).ToString("0"), (m.Max * 100).ToString("0"))}   ·   {(m.Push is { } q ? Loc.T("cal.push.result", ((1 - q.Average()) * 100).ToString("0.0")) : Loc.T("cal.push.none"))}";
        result.Text += "\n" + Loc.T("cal.rim.title") + "\n" + Rim(Loc.T("tune.left"), cal.Left) + "\n" + Rim(Loc.T("tune.right"), cal.Right);
        applyRim.IsEnabled = cal.Left?.Rim != null || cal.Right?.Rim != null;
        applyRim.IsChecked = cal.Left?.Rim is { Error: > .015 } || cal.Right?.Rim is { Error: > .015 };      // already a circle (the pad does it itself): nothing to gain
        applyMode.Visibility = UpdateView.If(applyRim.IsChecked == true); ShowMode(applyModeChips, applyModeHint, applyModeChips.Selected != 1, MeasuredClipped);
        ShowDead();
        var msgs = new List<string>();
        if (cal.Left is { CenterStable: false } || cal.Right is { CenterStable: false }) msgs.Add(Loc.T("cal.unstable"));
        if (cal.Left is { RangeOk: false } || cal.Right is { RangeOk: false }) msgs.Add(Loc.T("cal.rangebad"));
        warn.Text = string.Join("\n", msgs);
    }

    void Apply()
    {
        if (cal.Left is not { CenterStable: true } && cal.Right is not { CenterStable: true }) return;
        var active = session.ActiveCalibration.Entry;
        if (AskName() is not { } name) return;
        // updating the calibration in use keeps its asymmetry; a new name is another pad: nothing is carried over
        bool same = active != null && string.Equals(active.Name, name, StringComparison.OrdinalIgnoreCase);
        var merged = CalibrationSession.Apply((same ? active!.Cal : PadCal.Empty).ApplyTo(session.Bridge.Settings), cal.Left, cal.Right, applyDead.IsChecked == true, applyRim.IsChecked == true, applyCenter.IsChecked == true, applyModeChips.Selected != 1);
        // the trembling just measured; the optional filters are kept, their threshold follows the new measure while it was the advised one
        StickCal Keep(int side, StickCalResult? r)
        {
            var was = same ? active!.Cal.Side(side) : new StickCal(); var c = PadCal.Of(merged).Side(side); if (r is not { CenterStable: true }) return c with { Tremble = was.Tremble, Filter = was.Filter };
            double tremble = Math.Round(Math.Min(1, r.Tremble), 5); var f = was.Filter;
            if (f != null && f.Threshold == StickFilter.Recommended(was.Tremble ?? 0)) f = f with { Threshold = StickFilter.Recommended(tremble) };
            return c with { Tremble = tremble, Filter = f };
        }
        var next = new PadCal(Keep(0, cal.Left), Keep(1, cal.Right));
        Report(session.SaveCalibration(name, next));
        // the recommended dead zone is a setting, not a measure: it goes to the profile
        var p = session.Bridge.Settings; var q = p with { Left = p.Left with { Dead = merged.Left.Dead }, Right = p.Right with { Dead = merged.Right.Dead } };
        profileTouched = q != p && session.UpdateProfile(q, "calibration", undoable: true);
        warn.Text = ""; bool ringAgain = next.Left.Asym != null || next.Right.Asym != null;
        cal.Cancel(); Update(); result.Text = "✔ " + Loc.T("cal.saved", name); undoBtn.Visibility = System.Windows.Visibility.Visible; Refill();
        if (ringAgain) ShowPop(true, Loc.T("cal.saved", name), Loc.T("cal.asym.rebased"), (Loc.T("cal.asym.redo"), RingAgain), (Loc.T("cal.asym.keep"), ClosePop));
    }

    /// <summary>The ring is not on the stick yet: how to place it, then which stick.</summary>
    void RingAgain()
    {
        asymState.BringIntoView();
        ShowPop(true, Loc.T("cal.asym.title"), Loc.T("cal.asym.redo.how"), (Loc.T("cal.asym.left"), () => StartRing(0)), (Loc.T("cal.asym.right"), () => StartRing(1)), (Loc.T("cal.pop.close"), ClosePop));
    }

    public void Tick(Snapshot s)
    {
        var before = cal.Phase;
        if (cal.Phase is CalPhase.Center or CalPhase.Returns or CalPhase.Range)
        {
            if (!s.Connected) { cal.Cancel(); Update(); return; }
            session.Bridge.Feed.Drain(cal.Feed);      // every position read, not only those of the display
            if (cal.Phase == CalPhase.Range) ShowLaps();
            progress.Value = cal.Progress;
            if (cal.Phase != before) Update();
        }
        filters.Tick(s); var p = Combined;
        if (ringSide >= 0)
        {
            if (!s.Connected) StopRing();
            else
            {
                bool done = ring.Feed(Calibrated(ringSide == 0 ? s.Raw.L : s.Raw.R, StickOf(p, ringSide)));
                asymProgress.Value = ring.Progress; if (done) FinishRing();
            }
        }
        if (seenCal != session.CalRevision && !calBox.IsDropDownOpen) Refill();      // another pad was opened

        bool showGate = cal.Phase is CalPhase.Range or CalPhase.Done;
        lv.Marks = cal.Phase == CalPhase.Returns ? cal.LeftReturns.Marks : null; rv.Marks = cal.Phase == CalPhase.Returns ? cal.RightReturns.Marks : null;
        lv.Cloud = CloudOf(cal.LeftReturns, cal.Left); rv.Cloud = CloudOf(cal.RightReturns, cal.Right);
        Show(lv, 0, s.Raw.L, cal.GateLeft); Show(rv, 1, s.Raw.R, cal.GateRight);
        // the rest positions: live while they are collected, then with the result
        (Vec[], Vec, double)? CloudOf(ReturnCapture live, StickCalResult? done)
        {
            if (cal.Phase == CalPhase.Done) return done?.Returns is { } b ? (b.Points, b.Center, b.Radius) : null;
            if (cal.Phase != CalPhase.Returns || live.Points is not { Length: > 0 } pts) return null;
            var (c, r) = live.Middle; return (pts, c, r);
        }
        void Show(StickView v, int side, Vec raw, double[] gate)
        {
            var st = StickOf(p, side);
            if (cal.Phase != CalPhase.Idle) { v.Reference = null; v.Set(raw, raw, 0, showGate && v.Cloud == null ? gate : null, false); return; }
            // hollow dot = the stick after centre / range calibration, filled dot = with the asymmetry and rim corrections
            var c = Calibrated(raw, st); var even = StickShape.Correct(c.X, c.Y, st.Asym, st.Rim);
            v.Set(c, even, 0, null, st.Asym != null || st.Rim != null);
        }
        if (rimMode.IsVisible)
        {
            string Out(Vec raw, Stick st) { var c = Calibrated(raw, st); var o = StickShape.Correct(c.X, c.Y, st.Asym, st.Rim); return (Math.Min(1, Math.Sqrt(o.X * o.X + o.Y * o.Y)) * 100).ToString("0.0"); }
            string now = Loc.T("cal.rim.now", Out(s.Raw.L, StickOf(p, 0)), Out(s.Raw.R, StickOf(p, 1))); if (rimNow.Text != now) rimNow.Text = now;
        }
        // the measurements with the ring: earlier outlines as lines, the one under way filled, and the perfect circle dashed
        for (int i = 0; i < 2; i++)
        {
            var st = StickOf(p, i); var raw = i == 0 ? s.Raw.L : s.Raw.R; var c = Calibrated(raw, st); var v = ringViews[i];
            v.Traces = series[i].Applied ? null : series[i].Traces; v.Reference = ringSide == i ? null : circles[i];
            v.Set(c, StickShape.Correct(c.X, c.Y, st.Asym, st.Rim), 0, ringSide == i ? ring.Live : left[i], st.Asym != null || st.Rim != null);
        }
    }
}
