using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace ProInput;

internal sealed class MainWindow : Window
{
    readonly Session session;
    readonly ComboBox padCombo = new() { MinWidth = 280, Margin = new Thickness(0, 0, 8, 0) };
    readonly TextBlock stateText = Ui.Label("", 13, true, Ui.Muted, false), profileText = Ui.Label("", 12, false, Ui.Muted, false), toastText = Ui.Label("", 14, true, Ui.Warn);
    readonly Border content = new() { Padding = new Thickness(20, 16, 12, 12) };
    readonly StackPanel nav = new() { Margin = new Thickness(8, 12, 8, 8) };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    Button startStop = null!, refresh = null!;
    readonly List<(string Key, Func<UIElement> Make, Button Btn)> pages = [];
    readonly Dictionary<string, UIElement> cache = [];
    string current = "home";
    Device[] lastDevices = [];
    int tickCount; bool updatingCombo, closing, quitting, manualStop, autoBusy;
    int autoFails; Tray? tray;
    readonly Updater updater; readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    Grid shell = null!; TourOverlay? tour; bool started, assistantOpen;
    bool cleaned;
    public bool Quitting => quitting;

    public MainWindow(Session s)
    {
        session = s; updater = new Updater(() => Loc.Instance.Language); updater.Changed += OnUpdater;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Bg; Foreground = Ui.Text;
        BuildShell(); ApplyTextSize();
        session.Changed += () => Dispatcher.BeginInvoke(RefreshHeader);
        session.Bridge.ShortcutPressed += id => Dispatcher.BeginInvoke(DispatcherPriority.Send, () => SwitchProfile(id, true));
        session.ProfileRejected += _ => Dispatcher.BeginInvoke(() => Toast("▲ " + Loc.T("tune.rejected")));
        session.SaveFailed += err => Dispatcher.BeginInvoke(() => Toast(err == null ? "" : "▲ " + Loc.T("dash.saveerror", err)));
        timer.Tick += (_, _) => OnTick(); timer.Start();
        Closing += OnClosing;
        tray = new Tray(ShowFromTray, RequestQuit);
        session.Changed += () => Dispatcher.BeginInvoke(() => tray?.Refresh(session.Bridge.Snapshot.Virtual));
    }

    /// <summary>Scans the pads and, when plug-and-play applies, starts the virtual pad. Called once at launch (the window may stay hidden).</summary>
    public async Task InitAsync()
    {
        await session.Bridge.Scan(); SyncDevices(true);
        if (session.RecoveryNotice is { } notice) { if (IsVisible) Ui.Error(notice); else tray?.Balloon(notice); }
        var general = session.Settings.General; bool isNew = IsVisible && !general.FirstRunDone && session.Settings.LastPad == null && !general.AcceptedDriverNotice, resume = general.SetupPending;      // new user, or an installation to go on with after the restart
        if (isNew || resume) { assistantOpen = true; if (!IsVisible) ShowFromTray(); _ = Dispatcher.BeginInvoke(OpenWizard); }
        await TryAutoActivateAsync();
        started = true; OfferTour(); gameTimer.Tick += (_, _) => { if (!closing && !session.Busy && session.LookAtGames() is { } id) SwitchProfile(id, false); }; gameTimer.Start();
        AfterUpdate(); updateTimer.Tick += async (_, _) => { updateTimer.Interval = TimeSpan.FromMinutes(30); if (session.Settings.Updates.Check && updater.Due) await updater.CheckAsync(true); }; updateTimer.Start();
    }

    // ---- profile from the pad or with the game ----
    readonly DispatcherTimer gameTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    void SwitchProfile(string id, bool fromPad)
    {
        if (closing) return;
        bool ok = session.SwitchTo(id); string name = Session.NameOf(id); Toast(ok ? "" : "▲ " + Loc.T("sw.missing", name)); if (!ok) return;
        if (fromPad && session.Settings.Switch.Rumble) session.Bridge.Pulse(session.Settings.Switch.NumberOf(id));
        Log.Info($"Profile {(fromPad ? "from the pad" : "with the game")}: {name}"); RefreshHeader();
    }

    // ---- updates ----

    /// <summary>First start of a new version: says so. The installer is removed a little later, once it has finished.</summary>
    async void AfterUpdate()
    {
        SayUpdated(); await Task.Delay(TimeSpan.FromSeconds(30));
        if (!updater.Working) await Task.Run(Updater.Clean);
    }

    void SayUpdated()
    {
        string last = session.Settings.Updates.LastRun; if (last == AppPaths.Version) return;
        session.SaveSettings(x => x with { Updates = x.Updates with { LastRun = AppPaths.Version } });
        if (last != "" && UpdateFeed.Number(AppPaths.Version) > UpdateFeed.Number(last)) Toast(Loc.T("upd.done", AppPaths.Version));
    }

    /// <summary>A new version while the window is hidden near the clock: said there, once per version.</summary>
    void OnUpdater()
    {
        if (updater.Step != UpdateStep.Available || updater.Info is not { } i || IsVisible || session.Settings.Updates.Announced == i.Version) return;
        session.SaveSettings(x => x with { Updates = x.Updates with { Announced = i.Version } }); tray?.Balloon(Loc.T("upd.balloon", i.Version));
    }

    async void InstallUpdate()
    {
        if (updater.Info is not { } i || updater.Working) return;
        if (session.Busy) { Toast(Loc.T("upd.busy")); return; }
        if (!Ui.Confirm(Loc.T("upd.confirm", i.Version))) return;
        if (await updater.InstallAsync()) RequestQuit();      // the installer waits for this program to give the controller back and leave
    }

    // ---- guided tour ----
    internal TourOverlay? Tour => tour;

    /// <summary>The tour of the current page, the first time it is opened; later, only the bubbles added since, once. Never over the assistant, nor while the window is hidden.</summary>
    void OfferTour()
    {
        if (!started || assistantOpen || closing || tour != null || !IsVisible || WindowState == WindowState.Minimized) return;
        string seen = session.Settings.Display.ToursSeen; var left = Tours.Pending(seen, current); if (left.Length == 0) return; if (!Tours.Seen(seen, current)) { StartTour(); return; }
        shell.UpdateLayout(); if (TourOverlay.Shown(shell, left).Any()) StartTour(left);      // what only the advanced mode shows waits for it
    }

    /// <param name="only">The new bubbles, for someone who already followed the tour of this page; null = the whole tour.</param>
    internal void StartTour(TourStep[]? only = null)
    {
        CloseTour(); string page = current; Touring(page, true); if (tourMessage) Toast("");
        tour = new TourOverlay(shell, page, finished =>
        {
            CloseTour(); session.SaveSettings(x => x with { Display = x.Display with { ToursSeen = Tours.Add(x.Display.ToursSeen, page) } });
            if (only != null) return; if (!finished) Toast(Loc.T("tour.skipped")); else if (!Tours.AllSeen(session.Settings.Display.ToursSeen)) Toast(Loc.T("tour.more")); else return;
            tourMessage = true;
        }, only);
        shell.Children.Add(tour);
    }

    void CloseTour()
    {
        if (tour is not { } t) return;
        tour = null; shell.Children.Remove(t);
        foreach (var k in cache.Keys) Touring(k, false);
    }

    /// <summary>Some of what the tour explains is not always on screen: shown while it lasts.</summary>
    void Touring(string page, bool on)
    {
        if (!cache.TryGetValue(page, out var p)) return;
        if (p is HomePage h) h.Touring(on); else if (p is CalibrationPage c) c.Touring(on);
    }

    /// <summary>"Guided tour" on the home page: every page explains itself again the next time it is opened, starting with this one.</summary>
    void RestartTours()
    {
        session.SaveSettings(x => x with { Display = x.Display with { ToursSeen = "" } }); Toast("");
        if (current != "home") Navigate("home"); StartTour();
    }

    /// <summary>First-launch assistant (also reachable from the home page). Cancelling is always possible and it can be run again at any time.</summary>
    void OpenWizard()
    {
        assistantOpen = false; if (session.Busy) return;
        session.SaveSettings(x => x with { FirstRunDone = true });
        assistantOpen = true; try { new WizardWindow(session) { Owner = this }.ShowDialog(); } finally { assistantOpen = false; }
        _ = RescanAsync(); RefreshHeader();
        if (cache.TryGetValue("home", out var h)) ((HomePage)h).Refresh();
        OfferTour();
    }

    public void ShowFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); Topmost = true; Topmost = false; Focus();
        _ = Dispatcher.BeginInvoke(OfferTour, DispatcherPriority.Background);
    }

    public void RequestQuit() { quitting = true; if (!closing) Close(); }      // asked twice during an update (here, then by the installer): the cleanup under way goes on

    bool hidHideMissingShown, allowedAppsShown;

    /// <summary>An activation warning in words (the allowed-apps one carries the application names).</summary>
    string Note(string key) => key == "msg.allowlist_apps" ? Loc.T(key, HidHideModel.AppNames(session.AllowedApps)) : Loc.T(key);

    /// <summary>Applications HidHide lets see the real pad: explained once per run, since each of them shows two pads.</summary>
    void WarnAllowedApps(List<string> warnings)
    {
        if (allowedAppsShown || !warnings.Contains("msg.allowlist_apps")) return;
        allowedAppsShown = true;
        Ui.Info(Loc.T("msg.allowlist_long", string.Join("\n", session.AllowedApps.Select(a => "• " + a))));
    }
    /// <summary>Without HidHide the real pad stays visible next to the virtual one (two pads in games): said once per run in a dialog, not only in a toast.</summary>
    void WarnHidHideMissing(List<string> warnings)
    {
        if (hidHideMissingShown || !warnings.Contains("msg.hidehide_missing")) return;
        hidHideMissingShown = true;
        Ui.Info(Loc.T("msg.hidehide_missing_long"));
        Navigate("home");      // where the banner finishes the installation
    }

    /// <summary>Plug and play: the app has been activated by hand once (driver accepted), so from then on a known pad starts the virtual pad by itself.</summary>
    async Task TryAutoActivateAsync()
    {
        if (autoBusy || assistantOpen || session.Busy || manualStop || !session.Settings.AutoConnect || session.Bridge.Snapshot.Virtual || autoFails >= 2) return;
        if (!session.Settings.AcceptedDriverNotice || session.Settings.LastPad is not { } sig || !Admin.IsElevated() || !Components.IsHidMaestroDriverInstalled()) return;
        var d = lastDevices.Where(x => x.Signature.Score(sig) >= 10).OrderByDescending(x => x.Signature.Score(sig)).FirstOrDefault();
        if (d == null) return;
        autoBusy = true;
        try
        {
            Log.Info("Auto-activate: " + d.Signature.Name);
            var r = await session.ActivateAsync(d);
            // the input loop publishes its snapshot a moment after the virtual pad starts: without this wait a working start was counted as a failure
            for (int i = 0; i < 40 && !session.Bridge.Snapshot.Virtual; i++) await Task.Delay(50);
            if (!session.Bridge.Snapshot.Virtual) { autoFails++; Log.Warn("Auto-activate did not start the virtual pad"); }
            else
            {
                autoFails = 0;
                if (r.Warnings.Count > 0) Toast(string.Join("  ", r.Warnings.Select(Note)));
                WarnHidHideMissing(r.Warnings); WarnAllowedApps(r.Warnings);
                if (r.Verdict == VisibilityVerdict.StillVisible) Toast(Loc.T("diag.still"));
                else if (r.Verdict == VisibilityVerdict.Leftover) Toast("▲ " + Session.LeftoverText.What);
                else if (r.Verdict == VisibilityVerdict.Unknown) Toast(Loc.T("diag.unknown"));
                if (!session.Settings.StartupAsked) { AskStartup(); }
            }
        }
        catch (Exception e)
        {
            autoFails++; Log.Warn("Auto-activate failed: " + e.Message);
            try { await session.Bridge.StopVirtual(); } catch (Exception stopError) { Log.Handled("Stopping the virtual pad", stopError); }
        }
        finally { autoBusy = false; RefreshHeader(); }
    }

    /// <summary>One-time question after the first working activation.</summary>
    void AskStartup()
    {
        session.SaveSettings(x => x with { StartupAsked = true });
        if (!IsVisible) return;
        if (!Ui.Confirm(Loc.T("msg.askstartup"))) return;
        _ = EnableStartupAsync();
    }

    async Task EnableStartupAsync()
    {
        try { await Startup.SetAsync(true); session.SaveSettings(x => x with { StartWithWindows = true }); Toast(Loc.T("msg.startup_on")); }
        catch (Exception e) { Log.Warn("Startup task: " + e.Message); Ui.Error(e.Message); }
    }

    void BuildShell()
    {
        Title = Loc.T("app.title") + " " + AppPaths.Version; tour = null; toastText.Foreground = Ui.Warn; if (tourMessage) Toast("");
        stateText.TextTrimming = profileText.TextTrimming = TextTrimming.CharacterEllipsis;
        content.Child = null;      // these outlive the rebuild: taken out of the old window content first
        foreach (var kept in new FrameworkElement[] { padCombo, stateText, profileText, toastText, nav, content }) Detach(kept);
        var root = new DockPanel();

        System.Windows.Automation.AutomationProperties.SetName(padCombo, Loc.T("pad.select"));
        // header
        refresh = Ui.Btn("⟳", (_, _) => _ = RescanAsync()); refresh.ToolTip = Loc.T("pad.rescan"); refresh.Padding = new Thickness(10, 6, 10, 6);
        startStop = Ui.Btn(Loc.T("btn.start"), async (_, _) => await ToggleAsync(), true, 120);
        startStop.Margin = new Thickness(12, 0, 0, 0);
        var info = Ui.Stack(stateText, profileText);
        var header = new Grid { Margin = new Thickness(16, 10, 16, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = Ui.Row(padCombo, refresh); SetCol(left, 0);
        SetCol(info, 2); info.Margin = new Thickness(8, 0, 8, 0); info.VerticalAlignment = VerticalAlignment.Center;
        SetCol(startStop, 3);
        header.Children.Add(left); header.Children.Add(info); header.Children.Add(startStop);
        var hb = new Border { Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
        DockPanel.SetDock(hb, Dock.Top); root.Children.Add(hb);

        var banner = new UpdateBanner(updater, InstallUpdate); DockPanel.SetDock(banner, Dock.Top); root.Children.Add(banner);

        // toast bar
        toastText.Margin = new Thickness(20, 4, 20, 4);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(toastText, System.Windows.Automation.AutomationLiveSetting.Polite);   // important messages are announced; the 30 Hz view never is
        DockPanel.SetDock(toastText, Dock.Bottom); root.Children.Add(toastText);

        // nav
        pages.Clear(); cache.Clear(); nav.Children.Clear();
        void Add(string key, string icon, Func<UIElement> make)
        {
            var b = new Button { Content = $"{icon}  {Loc.T("nav." + key)}", HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ui.Text, MinWidth = 168, Cursor = System.Windows.Input.Cursors.Hand };
            b.Click += (_, _) => Navigate(key);
            nav.Children.Add(b); pages.Add((key, make, b));
        }
        Add("home", "⌂", () => new HomePage(session, Toast, ToggleAsync, Navigate, OpenWizard, RestartTours));
        Add("profiles", "☰", () => new ProfilesPage(session, p => { if (cache.TryGetValue("tuning", out var t)) ((TuningPage)t).LoadFromProfile(p); RefreshHeader(); }));
        Add("tuning", "🎚", () => new TuningPage(session, () => Navigate("measure")));
        Add("remap", "⇄", () => new RemapPage(session));
        Add("calibration", "◎", () => new CalibrationPage(session));
        Add("measure", "⏱", () => new TestPage(session));
        Add("overlay", "🎥", () => new OverlayPage(session));
        Add("diag", "✚", () => new DiagPage(session));
        Add("settings", "⚙", () => new SettingsPage(session, OnLanguageChanged, OpenWizard, new DisplayActions(ApplyTextSize, OnPaletteChanged, () => UpdateCard.Make(session, updater, InstallUpdate))));
        var navBorder = new Border { Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = nav };
        DockPanel.SetDock(navBorder, Dock.Left); root.Children.Add(navBorder);

        root.Children.Add(content); Ui.Mark(nav, "nav");
        shell = new Grid(); shell.Children.Add(root);
        shell.LayoutTransform = Ui.ZoomTransform; Content = shell;

        padCombo.SelectionChanged -= PadChanged; padCombo.SelectionChanged += PadChanged;
        Navigate(current); RefreshHeader(); SyncDevices(true);
    }

    static void SetCol(UIElement e, int c) => Grid.SetColumn(e, c);

    internal void Navigate(string key)
    {
        CloseTour(); current = key;
        var p = pages.First(x => x.Key == key);
        if (!cache.TryGetValue(key, out var page)) cache[key] = page = p.Make();
        content.Child = page;
        foreach (var x in pages) { bool on = x.Key == key; x.Btn.Background = on ? Ui.AccentDark : Brushes.Transparent; x.Btn.Foreground = on ? Ui.Accent : Ui.Text; }
        if (page is ProfilesPage pp) pp.Refresh();
        if (page is HomePage h) { h.Refresh(); h.Tick(session.Bridge.Snapshot); }
        if (started) _ = Dispatcher.BeginInvoke(OfferTour, DispatcherPriority.Background);      // once the page is laid out
    }

    /// <summary>Text size chosen in the settings: the window grows with the text, never beyond the screen; it is never made smaller.</summary>
    internal void ApplyTextSize()
    {
        Ui.UseTextSize(session.Settings.Display.TextSize); var screen = SystemParameters.WorkArea; double z = Math.Max(1, Ui.Zoom);
        MinWidth = Math.Min(720 * z, screen.Width); MinHeight = Math.Min(520 * z, screen.Height);
        double w = Math.Min(1020 * z, screen.Width), h = Math.Min(760 * z, screen.Height);
        if (!(Width >= w)) Width = w; if (!(Height >= h)) Height = h;
        if (IsLoaded && WindowState == WindowState.Normal) { Left = Math.Max(screen.Left, Math.Min(Left, screen.Right - Width)); Top = Math.Max(screen.Top, Math.Min(Top, screen.Bottom - Height)); }
    }

    internal void OnPaletteChanged()
    {
        Ui.UsePalette(Palettes.Parse(session.Settings.Display.Palette));
        BuildShell(); Navigate("settings");      // everything is drawn again with the new colours
    }

    static void Detach(FrameworkElement e)
    {
        switch (e.Parent) { case Panel p: p.Children.Remove(e); break; case Border b: b.Child = null; break; }
    }

    internal void OnLanguageChanged(string code)
    {
        Loc.Instance.Language = code;
        BuildShell();            // pages are rebuilt lazily with the new language
        Navigate("settings");
    }

    bool tourMessage;      // the message shown is the tour's own: the next tour takes it away
    void Toast(string msg) { toastText.Text = msg; tourMessage = false; }

    void RefreshHeader()
    {
        if (closing) return;
        var snap = session.Bridge.Snapshot;
        string key = session.Busy ? "state.starting" : snap.State switch
        {
            BridgeState.Active => "state.active", BridgeState.Preview => "state.preview", BridgeState.Starting => "state.starting",
            BridgeState.Disconnected => "state.disconnected", _ => "state.idle",
        };
        stateText.Text = (snap.State == BridgeState.Active ? "● " : snap.State is BridgeState.Disconnected or BridgeState.Error ? "✖ " : "○ ") + Loc.T(key);     // a symbol as well as a colour
        stateText.Foreground = snap.State == BridgeState.Active ? Ui.Ok : snap.State is BridgeState.Disconnected or BridgeState.Error ? Ui.Err : Ui.Muted;
        profileText.Text = session.ActiveName + (session.Dirty ? "  ● " + Loc.T("prof.modified") : "");
        bool active = snap.Virtual;
        startStop.Content = Loc.T(active ? "btn.stop" : "btn.start");
        startStop.IsEnabled = !session.Busy && (active || padCombo.SelectedItem != null);
        padCombo.IsEnabled = !session.Busy && !active; refresh.IsEnabled = !session.Busy;
    }

    async Task RescanThenAutoAsync()
    {
        await RescanAsync();
        if (lastDevices.Length == 0) { manualStop = false; autoFails = 0; }      // pad unplugged: the next plug-in starts fresh
        await TryAutoActivateAsync();
    }

    async Task RescanAsync() { await session.Bridge.Scan(); SyncDevices(false); }

    void SyncDevices(bool autoSelect)
    {
        var devs = session.Bridge.Devices.Where(d => !d.LooksVirtual).ToArray();
        if (devs.SequenceEqual(lastDevices) && !autoSelect) return;
        lastDevices = devs;
        var prev = padCombo.SelectedItem as Device;
        updatingCombo = true;
        try
        {
            padCombo.Items.Clear();
            foreach (var d in devs) padCombo.Items.Add(d);
            if (devs.Length == 0) { padCombo.Items.Add(Loc.T("pad.none")); padCombo.SelectedIndex = 0; padCombo.IsEnabled = false; }
            else
            {
                Device? pick = prev != null ? devs.FirstOrDefault(d => d.Id == prev.Id) : null;
                if (pick == null && session.Settings.LastPad is { } sig)
                {
                    var best = devs.OrderByDescending(d => d.Signature.Score(sig)).First();
                    if (best.Signature.Score(sig) > 0) pick = best;
                }
                padCombo.SelectedItem = pick ?? devs[0];
            }
        }
        finally { updatingCombo = false; }
        RefreshHeader();
        _ = PreviewSelectedAsync();
    }

    async void PadChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (updatingCombo || session.Busy) return;
        await PreviewSelectedAsync();
    }

    /// <summary>Opens the selected pad for live preview (no virtual output yet).</summary>
    async Task PreviewSelectedAsync()
    {
        if (padCombo.SelectedItem is not Device d || session.Bridge.Snapshot.Virtual || session.Busy) return;
        try { await session.Bridge.Open(d.Id); } catch (Exception e) { Log.Warn("Preview open: " + e.Message); }
        RefreshHeader();
    }

    async Task ToggleAsync()
    {
        if (session.Busy) return;
        try
        {
            if (session.Bridge.Snapshot.Virtual) { manualStop = true; await session.DeactivateAsync(); Toast(session.ReleaseNotice ?? ""); if (session.ReleaseNotice is { } rn) Ui.Info(rn); return; }
            if (padCombo.SelectedItem is not Device d) return;
            if (!Admin.IsElevated()) { Ui.Error(Loc.T("state.needadmin")); return; }
            if (d.LooksVirtual) { Ui.Error(Loc.T("msg.wrongsrc")); return; }
            if (!session.Settings.AcceptedDriverNotice && !Components.IsHidMaestroDriverInstalled())
            {
                if (!Ui.Confirm(Loc.T("msg.confirmdriver"))) return;
            }
            session.SaveSettings(x => x with { AcceptedDriverNotice = true, LastPad = d.Signature });
            var progress = new Progress<string>(k => Toast(Loc.T(k)));
            manualStop = false; autoFails = 0;
            var r = await session.ActivateAsync(d, progress);
            if (r.Warnings.Contains("msg.pad_reboot") && !session.Bridge.Snapshot.Connected) { Ui.Info(Loc.T("msg.pad_reboot")); await RescanAsync(); return; }
            var notes = r.Warnings.Select(Note).ToList();
            WarnHidHideMissing(r.Warnings); WarnAllowedApps(r.Warnings);
            if (r.Hidden > 0) notes.Add(Loc.T("msg.hidden_ok", r.Hidden));
            Toast(string.Join("  ", notes));
            if (session.Bridge.Snapshot.Virtual && !session.Settings.StartupAsked && r.Verdict != VisibilityVerdict.StillVisible) AskStartup();
            if (r.Verdict == VisibilityVerdict.Ok) Toast(Loc.T("diag.ok") + "  " + string.Join("  ", notes));
            else if (r.Verdict == VisibilityVerdict.StillVisible)
            {
                Toast(Loc.T("diag.still"));
                if (r.Warnings.Contains("msg.persist_reboot")) Ui.Info(Loc.T("msg.persist_reboot"));
                else Navigate("diag");
            }
            else if (r.Verdict == VisibilityVerdict.Leftover) { Toast("▲ " + Session.LeftoverText.What); Navigate("diag"); }
            else if (r.Verdict == VisibilityVerdict.Unknown) Toast(Loc.T("diag.unknown"));
        }
        catch (Exception e)
        {
            Log.Error("Activate", e); Ui.Error(e.Message);
            try { await session.Bridge.StopVirtual(); } catch (Exception stopError) { Log.Handled("Stopping the virtual pad", stopError); }
        }
        RefreshHeader();
    }

    void OnTick()
    {
        var s = session.Bridge.Snapshot;
        if (++tickCount % 60 == 0 && !session.Busy && !s.Virtual) _ = RescanThenAutoAsync();     // hot-plug, ~2 s
        if (tickCount % 30 == 0) session.FlushCurrent();
        bool uiIdle = !IsVisible || WindowState == WindowState.Minimized;        // hidden in the tray OR minimised: WPF still reports a minimised window as visible
        session.Bridge.Background = uiIdle;
        if (s.State == BridgeState.Disconnected && tickCount % 30 == 0 && PowerTuning.IsApplied) _ = PowerTuning.RestoreAsync();   // the pad is gone: give the power plan back
        if (uiIdle) return;              // hidden or minimised: no UI work at all (the input engine keeps running)
        if (tickCount % 15 == 0) RefreshHeader();
        if (!IsActive && s.Virtual && tickCount % 3 != 0) return;      // visible but another window (the game) has the focus: ~10 Hz instead of 30 Hz
        if (session.Busy) return;      // activation / latency test: keep the UI thread (and the GC) quiet
        if (!cache.TryGetValue(current, out var page)) return;
        switch (page)
        {
            case HomePage h: if (tickCount % 8 == 0) h.Tick(s); break;
            case TuningPage t: t.Tick(s); break;
            case RemapPage r: r.Tick(s); break;
            case CalibrationPage c: c.Tick(s); break;
            case TestPage m: m.Tick(s); break;
            case DiagPage d: d.Tick(s); break;
        }
        if (cache.TryGetValue("calibration", out var cp) && current != "calibration") ((CalibrationPage)cp).Tick(s);   // keeps a running calibration alive
        if (cache.TryGetValue("diag", out var dp) && current != "diag") ((DiagPage)dp).Tick(s);
    }

    async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (closing) { e.Cancel = !cleaned; return; }      // the cleanup under way ends the program itself
        Log.Info($"Window closing: quitting={quitting}, closeToTray={session.Settings.CloseToTray}, tray={(tray != null)}");
        if (!quitting && session.Settings.CloseToTray && tray != null)
        {
            e.Cancel = true;
            try { session.FlushCurrent(); } catch (Exception ex) { Log.Warn("Flush: " + ex.Message); }
            _ = Dispatcher.BeginInvoke((Action)(() =>
            {   // hide after the Closing event has fully unwound
                try { Hide(); } catch (Exception ex) { Log.Warn("Hide: " + ex.Message); }
                try
                {
                    if (!session.Settings.TrayHintShown) { session.SaveSettings(x => x with { TrayHintShown = true }); tray?.Balloon(Loc.T("tray.hint")); }
                }
                catch (Exception ex) { Log.Warn("Tray hint: " + ex.Message); }
            }));
            return;
        }
        e.Cancel = true; closing = true; session.FlushCurrent(); tray?.Dispose(); tray = null; timer.Stop(); gameTimer.Stop(); IsEnabled = false;
        try
        {
            await PowerTuning.RestoreAsync();
            if (session.Bridge.Snapshot.Virtual) await session.DeactivateAsync(wait: true);
            else await session.ReleasePadAsync();
        }
        catch (Exception ex) { Log.Error("Shutdown", ex); }
        cleaned = true; session.Dispose(); updater.Dispose();
        Application.Current.Shutdown();
    }
}
