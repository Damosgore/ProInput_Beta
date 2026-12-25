using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>Landing page. First launch or missing components: the component checklist with one-click install and the three steps. Afterwards: a dashboard of the real
/// state (source, engine and virtual output, profile, resolution, rates, shapes, HidHide, last verification) with the main action.</summary>
internal sealed class HomePage : Grid
{
    readonly Session session;
    readonly TextBlock adminState = Ui.Label("", 13, true), maestroState = Ui.Label("", 13, true), hidhideState = Ui.Label("", 13, true); readonly TextBlock missing = Ui.Label("", 14, true, Ui.Warn); readonly Border banner;
    readonly Action<string> toast;
    readonly Func<Task> toggle; readonly Action<string> navigate; readonly Action openWizard, startTour;
    readonly Grid setupView = new(), dashView = new();
    bool forceSetup, touring;
    // dashboard
    readonly TextBlock headline = Ui.Label("", 18, true), srcText = Ui.Label("", 13), engText = Ui.Label("", 13), verText = Ui.Label("", 13), profText = Ui.Label("", 13),
        resText = Ui.Label("", 13), rateText = Ui.Label("", 13), shapeText = Ui.Label("", 13), hhText = Ui.Label("", 13), noteText = Ui.Label("", 12, false, Ui.Warn);
    Button mainBtn = null!, diagBtn = null!;
    readonly ComboBox calBox = Ui.Combo(); int seenCal = -1; bool fillingCal;

    public HomePage(Session s, Action<string> showToast, Func<Task> toggleAction, Action<string> navigateTo, Action openAssistant, Action guidedTour)
    {
        session = s; toast = showToast; toggle = toggleAction; navigate = navigateTo; openWizard = openAssistant; startTour = guidedTour;
        // stays until everything is installed and running
        banner = Ui.Card(Ui.Stack(missing, new Border { Height = 8 }, Ui.Row(Ui.Btn(Loc.T("setup.finish"), (_, _) => openWizard(), true)))); banner.BorderBrush = Ui.Warn; banner.BorderThickness = new Thickness(2); banner.Visibility = System.Windows.Visibility.Collapsed;

        Grid Item(string titleKey, TextBlock state, Button? action)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = Ui.Label(Loc.T(titleKey), 14); SetColumn(t, 0); g.Children.Add(t);
            state.Margin = new Thickness(12, 0, 12, 0); SetColumn(state, 1); g.Children.Add(state);
            if (action != null) { SetColumn(action, 2); action.Margin = new Thickness(0); g.Children.Add(action); }
            return g;
        }

        Border Step(string titleKey, string descKey) => Ui.Card(Ui.Stack(Ui.Label(Loc.T(titleKey), 15, true, Ui.Accent), Ui.Label(Loc.T(descKey), 13, false, Ui.Muted)), 14);

        var comps = Ui.Card(Ui.Stack(Ui.H2("home.step1"),
            Ui.Label(Loc.T("home.step1.desc"), 12, false, Ui.Muted),
            Item("comp.admin", adminState, null), Item("comp.hidmaestro", maestroState, null), Item("comp.hidhide", hidhideState, null)));

        var page = Ui.Stack(Ui.Title("home.title"), Ui.Sub(Loc.T("home.sub")), new Border { Height = 14 },
            Ui.Row(Ui.Btn(Loc.T("setup.begin"), (_, _) => openWizard(), true), Ui.Btn(Loc.T("home.hidesetup"), (_, _) => { forceSetup = false; Refresh(); }), TourButton()), new Border { Height = 8 }, comps,
            Step("home.step2", "home.step2.desc"), Step("home.step3", "home.step3.desc"));
        setupView.Children.Add(Ui.Scroll(page));
        BuildDashboard();
        Children.Add(setupView); Children.Add(dashView);
        Refresh();
    }

    Button TourButton() { var b = Ui.Btn(Loc.T("tour.start"), (_, _) => startTour()); b.ToolTip = Loc.T("tour.start.hint"); return b; }

    /// <summary>The tour explains the dashboard: it is shown while the tour lasts, even before everything is installed.</summary>
    public void Touring(bool on) { if (touring == on) return; touring = on; Refresh(); if (on) Tick(session.Bridge.Snapshot); }

    void BuildDashboard()
    {
        mainBtn = Ui.Btn(Loc.T("btn.start"), async (_, _) => await toggle(), true, 160); mainBtn.FontSize = 15;
        diagBtn = Ui.Btn(Loc.T("home.opendiag"), (_, _) => navigate("diag")); diagBtn.Visibility = System.Windows.Visibility.Collapsed;
        var cards = new WrapPanel { Orientation = Orientation.Horizontal };
        Border Card(string titleKey, params UIElement[] body)
        {
            var c = Ui.Card(Ui.Stack([Ui.Label(Loc.T(titleKey), 13, true, Ui.Accent), .. body]), 14); c.Width = 330; c.Margin = new Thickness(0, 0, 12, 12);
            System.Windows.Automation.AutomationProperties.SetName(c, Loc.T(titleKey)); return c;
        }
        cards.Children.Add(Ui.Mark(Card("dash.source", srcText), "dash.source")); cards.Children.Add(Ui.Mark(Card("dash.engine", engText, verText), "dash.engine"));
        calBox.MinWidth = 190; calBox.Margin = new Thickness(0, 4, 8, 4); System.Windows.Automation.AutomationProperties.SetName(calBox, Loc.T("cal.choose.home"));
        calBox.SelectionChanged += (_, _) =>
        {
            if (fillingCal || calBox.SelectedIndex < 0) return;
            if (session.ChooseCalibration(calBox.SelectedIndex == 0 ? null : (string)calBox.Items[calBox.SelectedIndex]) is { } err) Ui.Error(Loc.T("cal.saveerror", err));
        };
        cards.Children.Add(Ui.Mark(Card("cal.choose.home", Ui.Row(calBox, Ui.Btn(Loc.T("cal.open"), (_, _) => navigate("calibration")))), "dash.calibration"));
        cards.Children.Add(Ui.Mark(Card("dash.profile", profText, resText), "dash.profile")); cards.Children.Add(Card("dash.rates", rateText, shapeText));
        cards.Children.Add(Card("dash.hidhide", hhText));
        var top = Ui.Stack(Ui.Title("dash.title"), new Border { Height = 8 }, banner, headline, noteText, new Border { Height = 8 }, Ui.Row(Ui.Mark(mainBtn, "dash.main"), diagBtn, Ui.Btn(Loc.T("home.showsetup"), (_, _) => { forceSetup = true; Refresh(); }), Ui.Btn(Loc.T("wiz.open"), (_, _) => openWizard()), Ui.Mark(TourButton(), "dash.tour")), new Border { Height = 12 }, cards);
        dashView.Children.Add(Ui.Scroll(top));
        System.Windows.Automation.AutomationProperties.SetLiveSetting(headline, System.Windows.Automation.AutomationLiveSetting.Polite);
    }

    /// <summary>Called a few times a second while the page is shown. Everything displayed comes from the engine's real state.</summary>
    public void Tick(Snapshot s)
    {
        if (dashView.Visibility != System.Windows.Visibility.Visible) return;
        var cur = session.Bridge.Current; var p = session.Bridge.Settings; var v = session.LastVerdict;
        if (seenCal != session.CalRevision && !calBox.IsDropDownOpen)
        {
            seenCal = session.CalRevision; var book = session.Calibrations; var name = session.ActiveCalibration.Entry?.Name;
            fillingCal = true;
            try
            {
                calBox.Items.Clear(); calBox.Items.Add(Loc.T("cal.none")); foreach (var e in book.Entries) calBox.Items.Add(e.Name);
                calBox.SelectedIndex = 1 + book.Entries.FindIndex(e => e.Name == name);
            }
            finally { fillingCal = false; }
        }
        // source
        string backend = cur == null ? "" : cur.Path.StartsWith("XInput#", StringComparison.OrdinalIgnoreCase) ? "XInput" : "SDL / HID";
        srcText.Text = cur == null ? "• " + Loc.T("pad.none") : $"{(s.Connected ? "✔" : "✖")} {cur}\n{Loc.T("dash.backend", backend)} · {Loc.T(s.Connected ? "dash.connected" : "dash.disconnected")}";
        if (session.ActiveCalibration is { Entry: { } ce } pick) srcText.Text += "\n" + Loc.T(pick.Reason == CalReason.LastUsed && session.Calibrations.Entries.Count > 1 ? "dash.calibration.last" : "dash.calibration", ce.Name);
        srcText.Foreground = cur == null ? Ui.Muted : s.Connected ? Ui.Text : Ui.Err;
        // engine and virtual output
        bool submitting = p.OutputHz == 0 || s.Submits > 0;
        (engText.Text, engText.Foreground) = s.State switch
        {
            BridgeState.Active when s.Virtual && s.Connected && submitting => ("● " + Loc.T("dash.engine.active", $"{s.Submits:0}"), Ui.Ok),
            BridgeState.Active when s.Virtual && s.Connected => ("▲ " + Loc.T("dash.engine.nosubmit"), Ui.Warn),
            BridgeState.Active when s.Virtual => ("▲ " + Loc.T("dash.engine.nosource"), Ui.Warn),
            BridgeState.Preview => ("○ " + Loc.T("dash.engine.preview"), Ui.Muted),
            BridgeState.Disconnected => ("✖ " + Loc.T("state.disconnected"), Ui.Err),
            BridgeState.Error => ("✖ " + Loc.T("dash.engine.error", s.Error), Ui.Err),
            _ => ("○ " + Loc.T("dash.engine.idle"), Ui.Muted),
        };
        // verification: only what was really checked
        (verText.Text, verText.Foreground) = !s.Virtual ? ("", Ui.Muted) : v switch
        {
            VisibilityVerdict.Ok => ("✔ " + Loc.T("dash.ver.ok", session.LastVerdictAt.ToString("t")), Ui.Ok),
            VisibilityVerdict.StillVisible => ("✖ " + Loc.T("diag.still"), Ui.Err),
            VisibilityVerdict.Leftover => ("▲ " + Session.LeftoverText.What, Ui.Warn),
            VisibilityVerdict.VirtualMissing => ("• " + Loc.T("diag.virtmissing"), Ui.Warn),
            VisibilityVerdict.Unknown => ("• " + Loc.T("diag.unknown"), Ui.Warn),
            _ => ("• " + Loc.T("dash.ver.none"), Ui.Muted),
        };
        bool fullyOk = s.State == BridgeState.Active && s.Virtual && s.Connected && submitting && v == VisibilityVerdict.Ok;
        headline.Text = fullyOk ? "✔ " + Loc.T("dash.ok") : s.Virtual ? "● " + Loc.T("dash.running") : "○ " + Loc.T("dash.stopped");
        headline.Foreground = fullyOk ? Ui.Ok : s.Virtual ? Ui.Warn : Ui.Text;
        // profile, resolution, rates, shapes
        profText.Text = session.ActiveName + (session.Dirty ? "  ● " + Loc.T("prof.modified") : "");
        string Bits(Stick k) => k.Bits == 0 ? Loc.T("tune.native.short") : Loc.T("tune.bits.short", k.Bits);
        resText.Text = Loc.T("dash.res", Bits(p.Left), Bits(p.Right));
        rateText.Text = Loc.T("dash.rate", p.ReadHz, $"{s.Reads:0}", p.OutputHz == 0 ? Loc.T("tune.outauto") : p.OutputHz + " Hz", $"{s.Submits:0}");
        string Shape(Stick k) => $"{Loc.T("tune.shape.short")} {Loc.T("tune.shape." + k.Shape.ToString().ToLowerInvariant())} · {Loc.T("tune.gate.short")} {Loc.T("tune.gate." + k.Gate.ToString().ToLowerInvariant())}";
        shapeText.Text = Shape(p.Left) + (p.Right.Shape == p.Left.Shape && p.Right.Gate == p.Left.Gate ? "" : "\n" + Shape(p.Right));
        // HidHide / recovery
        var parts = new List<string>();
        parts.Add(session.HidHide == null ? "✖ " + Loc.T("comp.missing") : HidHideService.HasOwnedChanges ? "✔ " + Loc.T("dash.hh.configured") : "• " + Loc.T("dash.hh.none"));
        if (HidHideService.RebootPending) parts.Add("▲ " + Loc.T("msg.reboot_needed"));
        if (session.RecoveryNotice != null) parts.Add("▲ " + Loc.T("dash.recovery"));
        hhText.Text = string.Join("\n", parts);
        mainBtn.Content = Loc.T(s.Virtual ? "btn.stop" : "btn.start"); mainBtn.IsEnabled = !session.Busy;
        System.Windows.Automation.AutomationProperties.SetName(mainBtn, (string)mainBtn.Content);
        bool problem = s.State == BridgeState.Error || v is VisibilityVerdict.StillVisible or VisibilityVerdict.Unknown or VisibilityVerdict.Leftover || session.RecoveryNotice != null;
        diagBtn.Visibility = problem ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        noteText.Text = session.SaveError != null ? "▲ " + Loc.T("dash.saveerror", session.SaveError) : "";
    }

    public void Refresh()
    {
        bool admin = Admin.IsElevated();
        bool ready = admin && Components.IsHidMaestroDriverInstalled() && session.Settings.AcceptedDriverNotice;
        bool dash = touring || ready && !forceSetup;
        setupView.Visibility = dash ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        dashView.Visibility = dash ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        adminState.Text = admin ? "✔ " + Loc.T("comp.ok") : "✖ " + Loc.T("state.needadmin"); adminState.Foreground = admin ? Ui.Ok : Ui.Err;
        bool hm = Components.IsHidMaestroDriverInstalled();
        maestroState.Text = hm ? "✔ " + Loc.T("comp.installed") : "• " + Loc.T("comp.notinstalled"); maestroState.Foreground = hm ? Ui.Ok : Ui.Warn;
        session.RefreshComponents();
        bool hh = session.HidHide != null;
        hidhideState.Text = hh ? "✔ " + Loc.T("comp.installed") : "✖ " + Loc.T("comp.missing"); hidhideState.Foreground = hh ? Ui.Ok : Ui.Err;
        ShowSetup(); if (IsLoaded || session.Setup == null) _ = LookAsync();
    }

    bool looking;
    async Task LookAsync()
    {
        if (looking) return;
        looking = true; try { await session.LookAtSetupAsync(); ShowSetup(); } catch (Exception e) { Log.Handled("Checking the installation", e); } finally { looking = false; }
    }

    void ShowSetup()
    {
        banner.Visibility = UpdateView.If(!touring && session.Setup is (SetupStep.Install or SetupStep.Restart));
        missing.Text = "▲ " + Loc.T(session.Setup == SetupStep.Restart ? "setup.banner.restart" : "setup.banner.install");
    }
}
