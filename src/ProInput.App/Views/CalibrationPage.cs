using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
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
    readonly CheckBox applyCenter, applyDead, applyRim, rimOn; readonly StackPanel choices;
    readonly TextBlock deadText = Ui.Label(""), lapText = Ui.Label("", 15, true, Ui.Accent);
    readonly Stopwatch clock = Stopwatch.StartNew();

    // asymmetry measured with a spacer ring around the stem (experimental)
    readonly RingCapture ring = new();
    // measurements of each stick kept to be averaged (ring put back between them), and the centre / range they were made with
    readonly List<StickAsym>[] ringSets = [[], []]; readonly (AxisCal X, AxisCal Y, string Pad)[] ringBase = new (AxisCal, AxisCal, string)[2];
    readonly StickAsym?[] ringMean = new StickAsym?[2];
    readonly StickAsym?[] shown = new StickAsym?[2];
    readonly TextBlock asymState = Ui.Label("", 13), asymResult = Ui.Label("", 13), asymWarn = Ui.Label("", 13, false, Ui.Warn);
    readonly ProgressBar asymProgress = new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 8) };
    readonly Button ringLeft, ringRight, ringStop, asymApply, asymForget, asymDelete;
    readonly CheckBox asymOn;
    readonly StickAsym?[] drawn = new StickAsym?[2]; readonly double[]?[] outlines = new double[]?[2], circles = new double[]?[2];
    int ringSide = -1;      // 0 = left, 1 = right
    // each stick keeps its own result until it is applied or forgotten: measuring the second one used to make "Apply" drop the first without a word
    readonly bool[] pending = new bool[2], measured = new bool[2]; readonly string[] ringText = ["", ""], ringNote = ["", ""];

    public CalibrationPage(Session s)
    {
        session = s;
        start = Ui.Btn(Loc.T("cal.start"), (_, _) => { if (!session.Bridge.Snapshot.Connected) return; StopRing(); cal.Start(clock.Elapsed.TotalSeconds); warn.Text = ""; result.Text = ""; Update(); }, true);
        skip = Ui.Btn(Loc.T("cal.ret.skip"), (_, _) => { if (cal.Phase == CalPhase.Range) cal.SkipLaps(); else cal.SkipReturns(clock.Elapsed.TotalSeconds); Update(); });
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
        applyRim = Ui.Check(Loc.T("cal.rim.apply"), false, _ => { }, Loc.T("cal.rim.hint"));
        applyDead = Ui.Check("", true, _ => { }); applyDead.Content = Ui.Stack(deadText, Ui.Label(Loc.T("cal.applydead.hint"), 12, false, Ui.Muted));
        choices = Ui.Stack(new Border { Height = 8 }, Ui.Label(Loc.T("cal.choices"), 13, true, Ui.Muted), applyCenter, applyRim, applyDead, new Border { Height = 8 });
        rimOn = Ui.Check(Loc.T("cal.rim.on"), true, ToggleRim, Loc.T("cal.rim.hint"));

        ringLeft = Ui.Btn(Loc.T("cal.asym.left"), (_, _) => StartRing(0), true);
        ringRight = Ui.Btn(Loc.T("cal.asym.right"), (_, _) => StartRing(1), true);
        ringStop = Ui.Btn(Loc.T("cal.asym.stop"), (_, _) => StopRing());
        asymApply = Ui.Btn(Loc.T("cal.asym.apply"), (_, _) => ApplyAsym(), true);
        asymForget = Ui.Btn(Loc.T("cal.asym.forget"), (_, _) => { ForgetRing(0); ForgetRing(1); asymResult.Text = asymWarn.Text = ""; UpdateAsym(); }); asymForget.ToolTip = Loc.T("cal.asym.forget.hint");
        asymDelete = Ui.Btn(Loc.T("cal.asym.delete"), (_, _) => DeleteAsym());
        var asymButtons = new WrapPanel();      // wraps in a narrow window
        foreach (var btn in new[] { ringLeft, ringRight, ringStop, asymApply, asymForget, asymDelete }) { btn.Margin = new Thickness(0, 0, 8, 8); asymButtons.Children.Add(btn); }
        asymOn = Ui.Check(Loc.T("cal.asym.on"), true, ToggleAsym, Loc.T("cal.asym.on.hint"));

        var views = new Grid();
        views.ColumnDefinitions.Add(new ColumnDefinition()); views.ColumnDefinitions.Add(new ColumnDefinition());
        SetColumn(rv, 1); views.Children.Add(lv); views.Children.Add(rv);

        var page = Ui.Stack(Ui.Title("cal.title"), Ui.Sub(Loc.T("cal.intro")), new Border { Height = 12 },
            Ui.Card(Ui.Stack(Ui.H2("cal.used"), padInfo, new Border { Height = 8 }, Ui.Row(calBox, rename, delete), calInfo, calNote, rimOn, autoBox)),
            Ui.Card(Ui.Stack(stepTitle, stepDesc, lapText, progress, views, Ui.Row(skip))),
            Ui.Card(Ui.Stack(result, warn, choices, Ui.Row(start, apply, undoBtn))),
            Ui.Card(Ui.Stack(Ui.H2("cal.asym.title"), Ui.Sub(Loc.T("cal.asym.desc")), Ui.Label(Loc.T("cal.asym.how"), 13), new Border { Height = 8 },
                asymState, asymOn, asymProgress, asymResult, asymWarn, new Border { Height = 8 }, asymButtons)));
        Children.Add(Ui.Scroll(page));
        Update(); Refill();
    }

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
        calNote.Text = a.Reason switch
        {
            CalReason.LastUsed when pad != null && book.Entries.Count > 1 => Loc.T("cal.why.lastused"),
            CalReason.OtherPad => Loc.T("cal.why.otherpad"),
            CalReason.AutoOff when book.Entries.Count > 0 => Loc.T("cal.why.autooff"),
            _ => "",
        };
        UpdateAsym();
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

    void ToggleRim(bool on)
    {
        var c = session.Bridge.Calibration;
        for (int i = 0; i < 2; i++) if (c.Side(i).Rim is { } r) c = c.WithSide(i, c.Side(i) with { Rim = r with { On = on } });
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
        if (!session.Bridge.Snapshot.Connected) { asymWarn.Text = Loc.T("cal.asym.nopad"); return; }
        if (cal.Phase != CalPhase.Idle) { cal.Cancel(); Update(); }
        var s = StickOf(Combined, side);
        if (ringBase[side] != RingBase(side)) { ForgetRing(side); ringBase[side] = RingBase(side); }      // another pad, or a new centre: earlier measurements cannot be averaged with this one
        ringSide = side; ring.Start();
        asymResult.Text = Loc.T("cal.asym.running", SideName(side));
        asymWarn.Text = s.Bypass ? Loc.T("cal.asym.bypass") : s.X == null || s.Y == null ? Loc.T("cal.asym.nocal") : "";
        UpdateAsym();
    }

    (AxisCal X, AxisCal Y, string Pad) RingBase(int side) { var s = StickOf(Combined, side); return (s.CalX, s.CalY, session.CalPad?.Key ?? ""); }
    void ForgetRing(int side) { ringSets[side].Clear(); ringMean[side] = null; pending[side] = measured[side] = false; ringText[side] = ringNote[side] = ""; }

    /// <summary>The results of both sticks, one under the other.</summary>
    void ShowRing() { asymResult.Text = string.Join("\n\n", ringText.Where(t => t.Length > 0)); asymWarn.Text = string.Join("\n", Enumerable.Range(0, 2).Where(i => ringNote[i].Length > 0).Select(i => SideName(i) + " : " + ringNote[i])); }
    bool CanApply(int side) => pending[side] && ringBase[side] == RingBase(side) && ringMean[side] is { Valid: true };      // not over another centre

    void StopRing()
    {
        if (ringSide < 0) return;
        ring.Stop(); ringSide = -1; ShowRing(); UpdateAsym();
    }

    void FinishRing()
    {
        int side = ringSide; ringSide = -1;
        var active = AsymOf(Combined, side);
        var r = ring.Result(); measured[side] = true;
        var set = ringSets[side]; if (r.Usable) { set.Add(r.Fit); pending[side] = true; }
        var mean = ringMean[side] = set.Count > 0 ? StickAsym.Average(set) : r.Fit; double differ = StickAsym.Disagreement(set);
        string P(double v) => (v * 100).ToString("0.0") + " %";
        double At(double deg) => r.Fit.R * r.Fit.FactorAt(deg * Math.PI / 180);
        var lines = new List<string>
        {
            Loc.T("cal.asym.result", SideName(side), P(r.Asymmetry), P(r.Repeat), P(r.Fit.R)),
            Loc.T("cal.asym.dirs", P(At(90)), P(At(270)), P(At(180)), P(At(0))),
        };
        if (set.Count > 1) lines.Add(Loc.T("cal.asym.mean", set.Count, P(mean.Asymmetry), P(differ)));
        if (active is { On: true }) lines.Add(Loc.T("cal.asym.after", P(ring.Result(active).Asymmetry)));
        ringText[side] = string.Join("\n", lines);
        var notes = new List<string>();
        if (r.Verdict != AsymVerdict.Ok) notes.Add(Loc.T("cal.asym.bad." + r.Verdict.ToString().ToLowerInvariant()));
        else
        {
            if (r.Negligible) notes.Add(Loc.T("cal.asym.small"));
            if (set.Count == 1) notes.Add(Loc.T("cal.asym.again"));
            else if (differ > mean.Asymmetry * .6) notes.Add(Loc.T("cal.asym.differ"));
            if (r.OffCentre) notes.Add(Loc.T("cal.asym.offcentre", P(r.Fit.Offset)));
        }
        var st = StickOf(Combined, side);
        if (st.X == null || st.Y == null) notes.Add(Loc.T("cal.asym.nocal"));
        if (st.Bypass) notes.Add(Loc.T("cal.asym.bypass"));
        ringNote[side] = string.Join("\n", notes); ShowRing();
        Log.Info($"Asymmetry {(side == 0 ? "left" : "right")}: {r.Verdict}, {P(r.Asymmetry)}, laps differ by {P(r.Repeat)}, {r.Points} points ({r.Rejected} dropped), {r.Fit}; {set.Count} kept, mean {P(mean.Asymmetry)}, they differ by {P(differ)}" + (active is { On: true } ? $", left with the correction {P(ring.Result(active).Asymmetry)}" : ""));
        UpdateAsym();
    }

    void ApplyAsym()
    {
        var sides = Enumerable.Range(0, 2).Where(CanApply).ToList(); if (sides.Count == 0) return;
        var next = session.Bridge.Calibration; foreach (int i in sides) next = WithAsym(next, i, ringMean[i]! with { On = true });
        string? name = session.ActiveCalibration.Entry?.Name;
        if (name != null) Report(session.EditCalibration(next, true));
        else { name = AskName(); if (name == null) return; Report(session.SaveCalibration(name, next)); }
        profileTouched = false;
        foreach (int i in sides) { pending[i] = measured[i] = false; ringText[i] = ringNote[i] = ""; }
        Log.Info($"Asymmetry correction applied: {string.Join(", ", sides.Select(i => (i == 0 ? "left " : "right ") + ringMean[i]))}");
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
        ringLeft.IsEnabled = ringRight.IsEnabled = !running; ringStop.Visibility = asymProgress.Visibility = Vis(running);
        asymApply.Visibility = Vis(!running && (CanApply(0) || CanApply(1)));
        asymApply.Content = Loc.T("cal.asym.apply") + (CanApply(0) && CanApply(1) ? $" ({SideName(0)} + {SideName(1)})" : CanApply(0) ? $" ({SideName(0)})" : CanApply(1) ? $" ({SideName(1)})" : "");
        asymForget.Visibility = Vis(!running && ringSets.Any(l => l.Count > 0));
        asymDelete.Visibility = Vis(!running && any);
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
        bool turns = cal.Phase == CalPhase.Range; session.Bridge.Tap.On = turns;
        skip.Visibility = turns || cal.Phase == CalPhase.Returns ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        skip.Content = Loc.T(turns ? "cal.laps.skip" : "cal.ret.skip"); skip.ToolTip = Loc.T(turns ? "cal.laps.skip.hint" : "cal.ret.skip.hint");
        lapText.Visibility = turns ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed; if (turns) ShowLaps();
        start.IsEnabled = !running; apply.Visibility = choices.Visibility = cal.Phase == CalPhase.Done ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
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
        string Rim(string name, StickCalResult? r) => r?.Rim is not { } m ? $"{name}: {Loc.T("cal.rim.none")}" : $"{name}: {Loc.T("cal.rim.result", (m.Error * 100).ToString("0.0"), (m.Min * 100).ToString("0"), (m.Max * 100).ToString("0"))}";
        result.Text += "\n" + Loc.T("cal.rim.title") + "\n" + Rim(Loc.T("tune.left"), cal.Left) + "\n" + Rim(Loc.T("tune.right"), cal.Right);
        applyRim.IsEnabled = cal.Left?.Rim != null || cal.Right?.Rim != null;
        applyRim.IsChecked = cal.Left?.Rim is { Error: > .015 } || cal.Right?.Rim is { Error: > .015 };      // already a circle (the pad does it itself): nothing to gain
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
        var merged = CalibrationSession.Apply((same ? active!.Cal : PadCal.Empty).ApplyTo(session.Bridge.Settings), cal.Left, cal.Right, applyDead.IsChecked == true, applyRim.IsChecked == true, applyCenter.IsChecked == true);
        var next = PadCal.Of(merged);
        Report(session.SaveCalibration(name, next));
        // the recommended dead zone is a setting, not a measure: it goes to the profile
        var p = session.Bridge.Settings; var q = p with { Left = p.Left with { Dead = merged.Left.Dead }, Right = p.Right with { Dead = merged.Right.Dead } };
        profileTouched = q != p && session.UpdateProfile(q, "calibration", undoable: true);
        warn.Text = next.Left.Asym != null || next.Right.Asym != null ? Loc.T("cal.asym.rebased") : "";
        cal.Cancel(); Update(); result.Text = "✔ " + Loc.T("cal.saved", name); undoBtn.Visibility = System.Windows.Visibility.Visible; Refill();
    }

    public void Tick(Snapshot s)
    {
        var before = cal.Phase;
        if (cal.Phase is CalPhase.Center or CalPhase.Returns or CalPhase.Range)
        {
            if (!s.Connected) { cal.Cancel(); Update(); return; }
            double now = clock.Elapsed.TotalSeconds;
            if (cal.Phase != CalPhase.Range) cal.Feed(now, s.Raw.L, s.Raw.R);
            else { while (cal.Phase == CalPhase.Range && session.Bridge.Tap.TryRead(out var tl, out var tr)) cal.Feed(now, tl, tr); ShowLaps(); }      // every position read, not only those of the display
            progress.Value = cal.Progress;
            if (cal.Phase != before) Update();
        }
        var p = Combined;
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
        lv.Marks = cal.Phase == CalPhase.Returns ? cal.LeftReturns.Done : null; rv.Marks = cal.Phase == CalPhase.Returns ? cal.RightReturns.Done : null;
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
            double[]? outline = null;
            if (ringSide == side) { outline = ring.Live; v.Reference = null; }
            else if (measured[side] && ringMean[side] is { R: > 0 } m)
            {
                if (!ReferenceEquals(drawn[side], m)) { drawn[side] = m; outlines[side] = m.Outline(72); circles[side] = Circle(m.R); }
                outline = outlines[side]; v.Reference = circles[side];
            }
            else v.Reference = null;
            v.Set(c, even, 0, outline, st.Asym != null || st.Rim != null);
        }
    }
}
