using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace ProInput;

/// <summary>Opens the real window with throw-away settings and goes through every page and every bubble of the guided tour, in both languages, with each palette, two text sizes, the simple and the
/// advanced mode, and the smallest window. Writes result.txt and pictures in the folder. Exit code: number of problems. Compiled only with -p:UiCheck=true, never in the published program.</summary>
internal static class UiCheck
{
    static readonly List<string> problems = [], notes = []; static string folder = ""; static MainWindow win = null!; static Session session = null!;

    public static async void Run(string outputFolder)
    {
        folder = Path.GetFullPath(outputFolder); Directory.CreateDirectory(folder);
        try
        {
            AppPaths.Root = Path.Combine(Path.GetTempPath(), "proinput-uicheck-" + Environment.ProcessId); AppPaths.EnsureAll(); Log.Init(AppPaths.Logs);
            Application.Current.DispatcherUnhandledException += (_, a) => { problems.Add("Unhandled: " + a.Exception); a.Handled = true; };
            Loc.Instance.Language = "fr"; session = new Session(new AppSettings()); win = new MainWindow(session); win.Show(); await Idle();
            foreach (bool advanced in new[] { false, true })
            {
                session.SaveSettings(s => s with { AdvancedMode = advanced }); session.NotifyModeChanged(); await Idle();
                await Pages(advanced ? "advanced" : "simple");
            }
            foreach (var p in Palettes.All.Skip(1)) { session.SaveSettings(s => s with { Display = s.Display with { Palette = p.Id } }); win.OnPaletteChanged(); await Idle(); await Pages(p.Id); }
            session.SaveSettings(s => s with { Display = s.Display with { Palette = "standard" } }); win.OnPaletteChanged();
            foreach (int size in new[] { 90, 150 }) { session.SaveSettings(s => s with { Display = s.Display with { TextSize = size } }); win.ApplyTextSize(); await Idle(); notes.Add($"text {size} %: window {win.ActualWidth:0}x{win.ActualHeight:0}, zoom {Ui.Zoom}"); await Pages("text" + size); }
            await PopupSize();
            win.OnLanguageChanged("en"); await Idle(); await Pages("en150");
            session.SaveSettings(s => s with { Display = s.Display with { TextSize = 100 } }); win.ApplyTextSize(); win.Width = win.MinWidth; win.Height = win.MinHeight; await Idle(); await Pages("small");
            await Outline();
            foreach (string lang in new[] { "fr", "en" }) { win.OnLanguageChanged(lang); await Idle(); await Tools(lang); }
            await Banner();
            if (Environment.GetEnvironmentVariable("PROINPUT_CHECK_DOWNLOAD") == "1") await Download();
            if (Environment.GetEnvironmentVariable("PROINPUT_CHECK_SETUP") is { Length: > 0 } setup) { Updater.Start(setup, "fr"); notes.Add("installer started"); }
        }
        catch (Exception e) { problems.Add("Stopped: " + e); }
        File.WriteAllText(Path.Combine(folder, "result.txt"), string.Join("\n", problems.Select(p => "PROBLEM " + p).Concat(notes).Append($"{problems.Count} problem(s)")), new UTF8Encoding(false));
        Environment.Exit(Math.Min(problems.Count, 100));
    }

    static async Task Idle() { for (int i = 0; i < 3; i++) await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(60); }

    static FrameworkElement Root => (FrameworkElement)win.Content;

    /// <summary>A text without translation shows its key between brackets.</summary>
    static void Texts(DependencyObject from, string at)
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(from); i < n; i++) { var c = VisualTreeHelper.GetChild(from, i); if (c is TextBlock { Text: { } t } && System.Text.RegularExpressions.Regex.IsMatch(t, @"\[[a-z]+(\.[a-z0-9]+)+\]|\{\d\}")) problems.Add($"{at}: untranslated text {t}"); Texts(c, at); }
    }

    static async Task Window(Window w, string name, Func<Task>? then = null)
    {
        w.Owner = win; w.Show(); await Idle(); await Task.Delay(150); await Idle(); Picture(name, (FrameworkElement)w.Content); Texts(w, name); if (then != null) await then(); w.Close(); await Idle();
    }
    static async Task Click(DependencyObject from, string key) { if (First<Button>(from, b => b.IsVisible && b.IsEnabled && b.Content as string == Loc.T(key)) is not { } b) { problems.Add($"no button \"{Loc.T(key)}\""); return; } b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Idle(); }

    static T Private<T>(object of, string field) => (T)of.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(of)!;

    /// <summary>The windows and cards that need more than opening a page: assistant, share code, guided tuning, shortcuts, health results, filters.</summary>
    static async Task Tools(string lang)
    {
        session.SaveSettings(s => s with { AdvancedMode = true }); session.NotifyModeChanged(); win.Width = 1020; win.Height = 760; await Idle();
        foreach (var step in Enum.GetValues<SetupStep>()) await Window(new WizardWindow(session) { Forced = step }, $"{lang}-setup-{step.ToString().ToLowerInvariant()}");
        string code = ShareCode.Make("Test", Presets.All[2].Profile); var share = new ShareWindow(code); await Window(share, $"{lang}-share", () => { if (share.Found == null) problems.Add("share: the code is not read"); return Task.CompletedTask; }); await Window(new ShareWindow(code[..40]), $"{lang}-share-cut");
        session.ApplyProfile(Profile.Default, Loc.T("preset.native")); var guide = new TuneGuideWindow(session);
        await Window(guide, $"{lang}-guide-dead", async () =>
        {
            // a stick well held and one off centre, then what the two buttons do
            var marks = Private<RestMarks[]>(guide, "marks"); marks[0].Marks.AddRange([new(.012, .004), new(-.01, .006), new(.002, -.013), new(-.006, -.004)]); marks[1].Marks.AddRange([new(.06, .02), new(.052, .031), new(.07, .012), new(.058, .04)]);
            await Task.Delay(120); await Idle(); Picture($"{lang}-guide-marks", (FrameworkElement)guide.Content); await Click(guide, "guide.dead.auto"); double auto = session.Bridge.Settings.Left.Dead; if (auto != GuidedTuning.DeadFor(marks[0].Farthest(Inner.Radial)) || session.Bridge.Settings.Right.Dead != 0) problems.Add("guide: automatic dead zone " + auto);
            await Task.Delay(120); await Idle(); Picture($"{lang}-guide-auto", (FrameworkElement)guide.Content); Texts(guide, "guide dead"); foreach (var m in marks) m.Reset();
            await Click(guide, "guide.unsure"); if (session.Bridge.Settings.Left.Dead != GuidedTuning.SafeDead || session.Bridge.Settings.Right.Dead != GuidedTuning.SafeDead) problems.Add("guide: dead zone " + session.Bridge.Settings.Left.Dead); Picture($"{lang}-guide-anti", (FrameworkElement)guide.Content);
            await Click(guide, "guide.unsure"); Picture($"{lang}-guide-feel", (FrameworkElement)guide.Content); var sides = Private<ChipSelector>(guide, "sides"); foreach (int k in new[] { 2, 0 }) { sides.Select(k); Private<Action<int>>(sides, "Picked")(k); await Idle(); if (k == 2) Picture($"{lang}-guide-both", (FrameworkElement)guide.Content); if (Private<StickView>(guide, "view2").IsVisible != (k == 2)) problems.Add("guide: second stick, choice " + k); } var chips = First<ChipSelector>(guide, c => c.IsVisible && c.Children.Count == 3 && c.Selected == 1); if (chips == null) problems.Add("guide: no feel");
            else { ((Action<int>)typeof(ChipSelector).GetField("Picked", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(chips)!)(0); await Idle(); if (session.Bridge.Settings.Left.Curve != GuidedTuning.Precise) problems.Add("guide: feel not applied"); await Click(guide, "guide.showbefore"); if (session.Bridge.Settings.Left.Curve != 1) problems.Add("guide: before"); await Click(guide, "guide.showafter"); if (session.Bridge.Settings.Left.Curve != GuidedTuning.Precise) problems.Add("guide: after"); }
            await Click(guide, "btn.next"); Picture($"{lang}-guide-shape", (FrameworkElement)guide.Content); await Click(guide, "btn.next"); Picture($"{lang}-guide-save", (FrameworkElement)guide.Content); Texts(guide, "guide"); await Click(guide, "guide.giveup"); if (session.Bridge.Settings != Profile.Default) problems.Add("guide: undo everything");
        });
        // unsaved changes go with their profile and come back with it
        session.Store.Save("Essai", Presets.All[3].Profile); session.UpdateProfile(session.Bridge.Settings with { Left = new Stick(Dead: .11) }); session.SaveSettings(x => x with { Switch = x.Switch.WithShortcut(11, "user:Essai").WithGame("RocketLeague.exe", "preset:damos").WithGame("other.exe", "user:Gone") });
        if (!session.SwitchTo("user:Essai") || session.ActiveName != "Essai" || session.Dirty) problems.Add("switch: " + session.ActiveName); if (session.SwitchTo("user:Gone")) problems.Add("switch: a missing profile was found"); if (!session.SwitchTo("preset:native") || session.Bridge.Settings.Left.Dead != .11 || !session.Dirty) problems.Add("switch: unsaved changes lost");
        win.Navigate("profiles"); await Idle(); var scroll = First<ScrollViewer>(Root, x => x.IsVisible && x.ScrollableHeight > 0); scroll?.ScrollToEnd(); await Idle(); Picture($"{lang}-switch"); Texts(Root, "switch");
        var zones = new StickView { Width = 300, Height = 300, Marks = [PushMark.Done, PushMark.Done, PushMark.Touched, PushMark.Todo, PushMark.Todo, PushMark.Todo, PushMark.Todo, PushMark.Done] }; zones.Set(new(.1, .7), default, 0, null, false); await Window(new Window { Content = new Border { Child = zones }, Width = 360, Height = 380, Background = Ui.Bg }, $"{lang}-zones");
        // filters on a measured pad, health results with an earlier test
        var side = new StickCal(new(), new(), null, new StickRim([.. Enumerable.Repeat(1.0, StickRim.Count)]), .0021, new StickFilter(true, .0035, false, .14, 24)); session.SaveCalibration("Test", new PadCal(side, side with { Tremble = .0002, Filter = new(false, 0, false, .02, 8) })); session.UpdateProfile(session.Bridge.Settings with { Right = new Stick(Dead: .05) });
        win.Navigate("calibration"); await Idle(); First<ScrollViewer>(Root, x => x.IsVisible && x.ScrollableHeight > 0)?.ScrollToEnd(); await Idle(); if (First<FilterCard>(Root, c => c.IsVisible) is { } filters)
        {   // one stick with a threshold that is enough, one without filter
            var watch = Private<TrembleWatch[]>(filters, "watch"); var rnd = new Random(2); double limit = .0035; for (int i = 0; i < 6000; i++) { double N() => (rnd.NextDouble() - .5) * .004; watch[0].Feed(i * .001, new(.004 + N(), .002 + N()), limit); watch[1].Feed(i * .001, new(.3 + N(), -.2 + N()), 0); }
            var draw = typeof(FilterCard).GetMethod("Draw", BindingFlags.NonPublic | BindingFlags.Instance)!; for (int i = 0; i < 2; i++) { watch[i].Look(6); draw.Invoke(filters, [i, i == 0 ? limit : 0.0]); } if (!watch[0].Quiet || watch[1].Quiet) problems.Add("filters: trembling not told apart"); filters.BringIntoView();
        }
        await Idle(); Picture($"{lang}-filters"); Texts(Root, "filters"); if (First<FilterCard>(Root, c => c.IsVisible) == null) problems.Add("filters not shown in the advanced mode");
        if (First<CalibrationPage>(Root, c => c.IsVisible) is { } page) { typeof(CalibrationPage).GetMethod("RingAgain", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null); await Idle(); Picture($"{lang}-ring-again"); Texts(Root, "ring again"); typeof(CalibrationPage).GetMethod("ClosePop", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null); await Idle(); } else problems.Add("no calibration page");
        string key = session.CalPad?.Key ?? ""; new HealthHistory().Add(new(new DateTime(2026, 12, 3, 20, 0, 0), key, "Test", new(.002, .02, .99, .01, 0, .05), new(.002, .02, .99, .01, 0, .05))).Add(new(new DateTime(2026, 12, 25, 20, 0, 0), key, "Test", new(.004, .05, .96, .06, 0, .08), new(.002, .02, 1, .01, .03, .04))).SaveTo(AppPaths.HealthFile);
        win.OnLanguageChanged(lang == "fr" ? "en" : "fr"); win.OnLanguageChanged(lang); win.Navigate("diag"); await Idle(); Picture($"{lang}-health"); Texts(Root, "health"); if (First<TextBlock>(Root, t => t.IsVisible && t.Text.StartsWith("✖ " + Loc.T("hlt.jump.name"))) == null) problems.Add("health: the result is not shown");
    }

    // a window is drawn with what holds its content: the content has a margin of its own
    static void Picture(string name, FrameworkElement? of = null)
    {
        var r = of == null ? Root : VisualTreeHelper.GetParent(of) as FrameworkElement ?? of; double z = Ui.Zoom; var bmp = new RenderTargetBitmap((int)Math.Ceiling(r.ActualWidth * z), (int)Math.Ceiling(r.ActualHeight * z), 96, 96, PixelFormats.Pbgra32);
        var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { var box = new Rect(0, 0, r.ActualWidth * z, r.ActualHeight * z); dc.DrawRectangle(Ui.Bg, null, box); dc.DrawRectangle(new VisualBrush(r) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, r.ActualWidth * z, r.ActualHeight * z) }, null, box); }
        bmp.Render(v); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp)); using var f = File.Create(Path.Combine(folder, name + ".png")); png.Save(f);
    }

    static async Task Pages(string setup)
    {
        foreach (var (page, steps) in Tours.All)
        {
            win.Navigate(page); await Idle(); Picture($"{setup}-{page}"); Texts(Root, $"{setup} {page}"); int seen = 0;
            win.StartTour(); await Idle();
            if (win.Tour is not { } tour) { problems.Add($"{setup} {page}: no tour"); continue; }
            int expected = steps.Count(s => !s.Optional || session.Settings.AdvancedMode); if (tour.Count != expected) problems.Add($"{setup} {page}: {tour.Count} bubbles, {expected} expected");
            while (win.Tour == tour && seen < 50)
            {
                seen++; var s = tour.Current; var (target, hole, b) = tour.Layout; string at = $"{setup} {page} {s.Id}"; double w = Root.ActualWidth, h = Root.ActualHeight;
                if (s.Targets.Length > 0 && target == null) problems.Add(at + ": nothing to point at (" + string.Join(", ", s.Targets) + ")"); else if (target != null && hole == null) problems.Add(at + ": target out of sight");
                if (target != null && s.Targets.Length > 0 && target.Uid != s.Targets[0]) notes.Add(at + ": points at " + target.Uid);
                if (b.Left < 0 || b.Top < 0 || b.Right > w + 1 || b.Bottom > h + 1) problems.Add($"{at}: bubble {b} outside {w:0}x{h:0}");
                if (hole is { } o && o.IntersectsWith(b)) notes.Add($"{at}: the bubble covers part of the element");
                if (setup is "simple" or "advanced" or "text150" or "small" || s.Id <= 2) Picture($"{setup}-{page}-tour{s.Id:00}");
                tour.Go(1); await Idle();
            }
            if (win.Tour != null) problems.Add($"{setup} {page}: the tour does not end"); else if (!Tours.Seen(session.Settings.Display.ToursSeen, page)) problems.Add($"{setup} {page}: not remembered as seen");
        }
    }

    /// <summary>The open lists are separate windows: they must follow the text size too.</summary>
    static async Task PopupSize()
    {
        win.Navigate("settings"); await Idle();
        if (First<ComboBox>(Root, c => c.IsVisible && c.IsEnabled && c.Items.Count > 1 && c.MinWidth < 280) is not { } box) { problems.Add("no list on the settings page"); return; }
        box.IsDropDownOpen = true; await Idle();
        if (box.ItemContainerGenerator.ContainerFromIndex(1) is ComboBoxItem { ActualHeight: > 1 } item)
        {
            double shown = item.PointToScreen(new Point(0, item.ActualHeight)).Y - item.PointToScreen(new Point(0, 0)).Y, dpi = VisualTreeHelper.GetDpi(win).DpiScaleY, z = shown / item.ActualHeight / dpi;
            notes.Add($"open list zoom {z:0.00}"); if (Math.Abs(z - Ui.Zoom) > .04) problems.Add($"open list shown at {z:0.00}, text size {Ui.Zoom:0.00}");
        }
        else problems.Add("the list did not open");
        box.IsDropDownOpen = false; await Idle();
    }

    /// <summary>The method for the circular outline, on a saved calibration.</summary>
    static async Task Outline()
    {
        win.Width = 1020; win.Height = 760; var side = new StickCal(new(), new(), null, new StickRim([.. Enumerable.Repeat(1.1, StickRim.Count)]));
        session.SaveCalibration("Test", new PadCal(side, side)); win.OnPaletteChanged(); win.Navigate("calibration"); await Idle();
        if (First<ChipSelector>(Root, c => c.IsVisible) is not { Selected: 1 } chips) { problems.Add("outline: the method of an old calibration is not shown"); return; }
        Picture("outline-cut"); foreach (int pick in new[] { 0, 1, 0 })
        {
            ((Action<int>)typeof(ChipSelector).GetField("Picked", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(chips)!)(pick); await Idle();
            if (session.Bridge.Calibration.Left.Rim is not { On: true } r || r.Full != (pick == 0) || chips.Selected != pick) problems.Add($"outline: method {pick} not applied");
        }
        if (First<LabeledSlider>(Root, c => c.IsVisible) is not { } slider) problems.Add("outline: no margin");
        else { First<Slider>(slider, _ => true)!.Value = .035; await Task.Delay(400); await Idle(); if (session.Bridge.Calibration.Right.Rim is not { Full: true, Margin: > .034 and < .036 }) problems.Add($"outline: margin not applied, {session.Bridge.Calibration.Right.Rim?.Margin}"); }
        Picture("outline-full");
    }

    static T? First<T>(DependencyObject from, Func<T, bool> ok) where T : DependencyObject
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(from); i < n; i++) { var c = VisualTreeHelper.GetChild(from, i); if (c is T t && ok(t)) return t; if (First(c, ok) is { } found) return found; }
        return null;
    }

    static Updater Up => (Updater)typeof(MainWindow).GetField("updater", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(win)!;

    static async Task Banner()
    {
        var u = Up; void Set(string p, object v) => typeof(Updater).GetProperty(p)!.SetValue(u, v);
        Set("Info", new UpdateInfo("99.0.0", "x.exe", "", 1, "", UpdateFeed.Releases)); Set("Progress", .42); win.Width = 1020; win.Height = 760;
        foreach (var step in new[] { UpdateStep.Available, UpdateStep.Downloading, UpdateStep.Failed, UpdateStep.UpToDate })
        {
            typeof(Updater).GetMethod("Set", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(u, [step, "test"]); win.Navigate("settings"); await Idle(); Picture("update-" + step.ToString().ToLowerInvariant());
            var banner = First<UpdateBanner>(Root, _ => true); bool shown = banner is { IsVisible: true }; if (shown == (step == UpdateStep.UpToDate)) problems.Add($"update banner at {step}: visible {shown}");
        }
    }

    /// <summary>A real download of the latest published installer, up to its verification.</summary>
    static async Task Download()
    {
        using var http = new System.Net.Http.HttpClient(); http.DefaultRequestHeaders.UserAgent.ParseAdd("ProInput-UiCheck");
        var info = UpdateFeed.Newest(await http.GetStringAsync(UpdateFeed.Feed), "0.1.0"); if (info == null) { problems.Add("no published version found"); return; }
        await Up.CheckAsync(false); notes.Add("check from this version: " + Up.Step); if (Up.Step is not (UpdateStep.UpToDate or UpdateStep.Available)) problems.Add("check failed: " + Up.Error);
        var t = System.Diagnostics.Stopwatch.StartNew(); using var stop = new CancellationTokenSource(); string file = await Up.DownloadAsync(info, stop);
        notes.Add($"downloaded and verified {info.InstallerName}: {new FileInfo(file).Length} bytes in {t.Elapsed.TotalSeconds:0.0} s, in {Path.GetDirectoryName(file)}");
        try { using var stop2 = new CancellationTokenSource(); await Up.DownloadAsync(info with { Sha256 = new string('0', 64) }, stop2); problems.Add("a wrong fingerprint was accepted"); }
        catch (InvalidDataException) { notes.Add("wrong fingerprint refused, file kept: " + File.Exists(file)); }
        Updater.Clean(); if (Directory.Exists(Updater.Folder)) problems.Add("the update folder was not removed");
    }
}
