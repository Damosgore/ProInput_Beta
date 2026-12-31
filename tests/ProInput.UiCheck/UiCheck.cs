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
            foreach (string lang in new[] { "fr", "en" }) { win.OnLanguageChanged(lang); await Idle(); await Tools(lang); await PadTests(lang); await News(lang); }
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

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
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
        if (lang == "fr")
        {
            var probe = await VisibilityProbe.RunAsync(); notes.Add($"probe: XInput {probe.XInput.Count}, joysticks {probe.Joysticks.Count}, raw {(probe.Raw == null ? "missing" : string.Join(" | ", probe.Raw))}"); if (probe.Raw == null) problems.Add("probe: Raw Input not read");
        }
        // remapping: the page with some changes, the whole list, a choice by pressing, then real keys on this machine
        {
            var set = new RemapSettings { Enabled = true }.With(0, new(RemapKind.Pad, 1)).With(1, new(RemapKind.Pad, 0)).With(5, new(RemapKind.Nothing)).With(9, new(RemapKind.Key, 0x20)).With(10, new(RemapKind.Mouse, 5)).With(26, new(RemapKind.Pad, 16));
            session.SaveSettings(x => x with { Remap = set }); win.OnLanguageChanged(lang == "fr" ? "en" : "fr"); win.OnLanguageChanged(lang); win.Navigate("remap"); await Idle(); Picture($"{lang}-remap"); Texts(Root, "remap"); RemapSettings Now() => session.Settings.Remap;
            if (First<RemapPage>(Root, c => c.IsVisible) is { } remap)
            {
                var chosen = First<ComboBox>(remap, c => c.IsVisible)!; if (chosen.SelectedItem?.ToString() != RemapPage.OutputName(1)) problems.Add("remap: shows " + chosen.SelectedItem); chosen.IsDropDownOpen = true; await Idle(); if (chosen.Items.Count < 100) problems.Add($"remap: {chosen.Items.Count} choices"); chosen.SelectedIndex = 0; chosen.IsDropDownOpen = false; await Idle(); if (Now().Of(0).Kind != RemapKind.Same || Now().List.Count != 5) problems.Add("remap: the choice is not kept");
                First<ScrollViewer>(remap, x => x.IsVisible && x.ScrollableHeight > 0)?.ScrollToEnd(); await Idle(); Picture($"{lang}-remap-end"); Texts(Root, "remap end");
                var c = Private<RemapCapture>(remap, "capture"); c.AskSource(); await Idle(); Picture($"{lang}-ask-source"); Texts(Root, "ask source"); c.GotSource(1, -1); await Idle(); Picture($"{lang}-ask-target"); Texts(Root, "ask target"); c.GotTarget(2, -1); await Idle(); if (c.IsOpen || Now().Of(0) != new RemapTarget(RemapKind.Pad, 1)) problems.Add("ask: A is not B"); Picture($"{lang}-ask-done");
                c.AskTarget(0); c.GotTarget(1, -1); if (Now().Of(0).Kind != RemapKind.Same) problems.Add("ask: A on A is not the usual function"); c.AskSource(); c.GotSource(0, 0x41); await Idle(); Picture($"{lang}-ask-key"); Texts(Root, "ask key"); c.Close();
                // real keys: caught while choosing, twice in a row, then left alone
                async Task Tap(byte vk) { keybd_event(vk, 0, 0, IntPtr.Zero); await Task.Delay(40); keybd_event(vk, 0, 2, IntPtr.Zero); await Task.Delay(260); await Idle(); }
                foreach (byte vk in new byte[] { 0x87, 0x20 }) { c.AskTarget(3); await Task.Delay(100); await Tap(vk); if (Now().Of(3) != new RemapTarget(RemapKind.Key, vk) || c.IsOpen) problems.Add($"ask: key {vk:X2} not caught, {Now().Of(3)}"); }
                if (session.Bridge.HoldKeys || typeof(KeyCatcher).GetField("thread", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session.Keys) != null) problems.Add("ask: the keyboard is still listened to");
                int had = Now().List.Count; await Click(remap, "remap.back"); if (had == 0 || Now().List.Count != had - 1) problems.Add($"remap: one button put back, {had} then {Now().List.Count}");
            }
            else problems.Add("no remapping page");
            using (var keys = new KeySender())
            {
                var c = new RemapSettings { Enabled = true }.With(0, new(RemapKind.Key, 0x87)).With(1, new(RemapKind.Mouse, 4)).With(2, new(RemapKind.Key, 0x25)).ToConfig(); bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0; string See() => $"{(Down(0x87) ? 1 : 0)}{(Down(6) ? 1 : 0)}{(Down(0x25) ? 1 : 0)}{(Down(0x64) ? 1 : 0)}";
                string told = See(); foreach (uint held in new uint[] { 1, 3, 4, 0 }) { keys.Set(held, c); await Task.Delay(120); told += " " + See(); } notes.Add("remap keys (F24, side button, left arrow, numeric 4): " + told); if (told != "0000 1000 1100 0010 0000") problems.Add("remap: keys " + told); keys.Set(1, c); await Task.Delay(120);
            }
            await Task.Delay(120); if ((GetAsyncKeyState(0x87) & 0x8000) != 0) problems.Add("remap: a key stays down after the end"); session.SaveSettings(x => x with { Remap = new() });
        }
        // overlay: the card, then a real page of the server on this machine
        {
            session.SaveSettings(x => x with { Overlay = new OverlaySettings { Enabled = true, Token = OverlaySettings.NewToken() } }); win.OnLanguageChanged(lang == "fr" ? "en" : "fr"); win.OnLanguageChanged(lang); win.Navigate("settings"); await Idle(); if (First<OverlayCard>(Root, c => c.IsVisible) != null) problems.Add("overlay: still in the settings"); win.Navigate("overlay"); await Idle();
            if (First<OverlayCard>(Root, c => c.IsVisible) is { } card) { var dot = (Button)Private<WrapPanel>(card, "colours").Children[2]; dot.BringIntoView(); await Idle(); var at = dot.PointToScreen(new Point(dot.ActualWidth / 2, dot.ActualHeight / 2)); SetCursorPos((int)at.X, (int)at.Y); await Task.Delay(150); await Idle(); notes.Add($"{lang} swatch under the pointer: {dot.IsMouseOver}"); Picture($"{lang}-overlay-hover"); SetCursorPos(0, 0); card.BringIntoView(); await Idle(); Picture($"{lang}-overlay"); First<ScrollViewer>(Root, x => x.IsVisible && x.ScrollableHeight > 0)?.PageDown(); await Idle(); Picture($"{lang}-overlay-obs"); Texts(Root, "overlay");
                // one choice at a time: the others stay
                void Choose(string field, int i) => Private<Action<int>>(Private<ChipSelector>(card, field), "Picked")(i); string Skin() => session.Settings.Overlay.Skin; Choose("pad", 0); Choose("style", 1); if (Skin() != "xbox-blanc-dessin") problems.Add("overlay choice: " + Skin()); ((Action<int>)typeof(ChipSelector).GetField("Picked", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Private<Border>(card, "toneBox").Child)!)(0); if (Skin() != "xbox-noir-dessin") problems.Add("overlay colour: " + Skin());
                Choose("pad", 2); if (Skin() != "ps5-noir-dessin") problems.Add("overlay controller: " + Skin()); Choose("pad", 1); Choose("style", 0); if (Skin() != "ps4-noir-3d" || Private<System.Windows.Controls.Image>(card, "picture").Source == null) problems.Add("overlay: " + Skin()); await Idle(); card.BringIntoView(); await Idle(); Picture($"{lang}-overlay-ps4"); } else problems.Add("no overlay card");
            var o = session.Overlay; if (o.Error != "" || o.Port == 0 || !File.Exists(OverlayServer.PageFile)) problems.Add("overlay: not started, " + o.Error);
            using (var ws = new System.Net.WebSockets.ClientWebSocket())
            {
                using var limit = new CancellationTokenSource(8000); await ws.ConnectAsync(new Uri(o.Preview.Replace("http", "ws")), limit.Token); var buf = new byte[1 << 20]; string frame = ""; int skins = OverlaySkin.LoadAll(OverlayServer.Folder, lang).Count; bool picture = false;
                while (frame == "") { int n = 0; System.Net.WebSockets.WebSocketReceiveResult r; do { r = await ws.ReceiveAsync(new ArraySegment<byte>(buf, n, buf.Length - n), limit.Token); n += r.Count; } while (!r.EndOfMessage); string t = Encoding.UTF8.GetString(buf, 0, n); if (t[0] != '{') frame = t; else if (t.StartsWith("{\"skin\":")) picture = true; }
                if (frame != "0,0,0,0,0,0,0" || picture != skins > 0 || o.Pages != 1) problems.Add($"overlay: {frame}, picture {picture} of {skins}, pages {o.Pages}");
            }
            session.SaveSettings(x => x with { Overlay = x.Overlay with { Enabled = false } }); await Task.Delay(300); win.OnLanguageChanged(lang == "fr" ? "en" : "fr"); win.OnLanguageChanged(lang); win.Navigate("overlay"); await Idle(); Picture($"{lang}-overlay-off"); if (o.Pages != 0) problems.Add("overlay: page still served after it was turned off");
        }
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

    /// <summary>The Test tab with a pad made of numbers: its positions go through the same recording as those of a real one, from the start of a test to its picture.</summary>
    static async Task PadTests(string lang)
    {
        var asym = new StickAsym(.5, .012, -.008, .02, .011, .006); var cal = new StickCal(null, null, asym); session.SaveCalibration("Test", new PadCal(cal, cal)); win.Navigate("measure"); await Idle();
        if (First<TestPage>(Root, p => p.IsVisible) is not { } page) { problems.Add("the Test tab is not shown"); return; }
        var rnd = new Random(3); double Noise(double a) => (rnd.NextDouble() - .5) * a; var tests = Private<PadTest[]>(page, "tests"); const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance; var snap = session.Bridge.Snapshot with { Connected = true, Reads = 16000 };

        void Drive(int tab, string name, List<(double T, Vec V)> path)
        {
            page.Open(tab); var test = tests[tab]; var type = typeof(PadTest); object? Call(string m) => test.GetType().GetMethod(m, Any)!.Invoke(test, null);
            session.Bridge.Feed.Begin((Action)type.GetField("stopped", Any)!.GetValue(test)!); type.GetProperty("Running", Any)!.SetValue(test, true); Call("Prepare"); type.GetMethod("Layout", Any)!.Invoke(test, null); int half = path.Count * 6 / 10; double from = StickFeed.Now - path[half].T - .05;
            void Write(IEnumerable<(double T, Vec V)> part) { foreach (var some in part.Chunk(20000)) { foreach (var (t, v) in some) session.Bridge.Tap.Write(v, default, (long)((from + t) * System.Diagnostics.Stopwatch.Frequency)); test.Tick(snap); } Root.UpdateLayout(); }
            Write(path.Take(half)); Picture($"{lang}-test-{name}-live"); Texts(Root, name + " live"); Thread.Sleep((int)(1000 * Math.Max(0, from + path[^1].T + .05 - StickFeed.Now))); Write(path.Skip(half)); if (session.Bridge.Feed.Idle == false) { problems.Add($"{name}: the test does not end"); test.Cancel(); return; }
            var sheet = First<TestSheet>(test, x => x.IsVisible); if (sheet == null) { problems.Add($"{name}: no result"); return; } Root.UpdateLayout(); Texts(Root, name); Picture($"{lang}-test-{name}"); Sheet(sheet, $"{lang}-sheet-{name}");
        }
        void Sheet(TestSheet sheet, string file) { sheet.UpdateLayout(); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(sheet.Picture())); using var f = File.Create(Path.Combine(folder, file + ".png")); png.Save(f); }

        var path = new List<(double, Vec)>(); double t = 0; for (int i = 0; i < 5600; i++) { t += .001 * (rnd.Next(60) == 0 ? 2 : 1) + Noise(.00012); path.Add((t, new(.8 * Math.Cos(t * 9), .8 * Math.Sin(t * 9)))); } Drive(0, "poll", path);

        path = []; var rest = new Vec(.012, -.007); for (t = 0; t < .9; t += .002) path.Add((t, new(rest.X + Noise(.002), rest.Y + Noise(.002)))); for (double a = 0; a < 2 * Math.PI * 3.1; a += .006, t += .002) { double r = .5 * asym.FactorAt(a) * Math.Min(1, a / .2) + Noise(.002); path.Add((t, new(rest.X + r * Math.Cos(a), rest.Y + r * Math.Sin(a)))); }
        Drive(1, "ring", path); var zoom = Private<ChipSelector>(tests[1], "zoom"); zoom.Select(2); tests[1].GetType().GetMethod("Draw", Any)!.Invoke(tests[1], null); Root.UpdateLayout(); if (First<TestSheet>(tests[1], x => x.IsVisible) is { } big) Sheet(big, $"{lang}-sheet-ring5"); First<ScrollViewer>(Root, x => x == tests[1])?.ScrollToEnd(); Root.UpdateLayout(); Picture($"{lang}-test-ring-end");

        Private<ChipSelector>(tests[1], "mode").Select(1); zoom.Select(0); path = []; t = 0; for (double a = 0; a < 2 * Math.PI * 3.1; a += .006, t += .002) { double r = Math.Min(1.0 / Math.Max(Math.Abs(Math.Cos(a)), Math.Abs(Math.Sin(a))), 1.06 + .02 * Math.Cos(3 * a)) * Math.Min(1, a / .2); path.Add((t, new(r * Math.Cos(a), r * Math.Sin(a)))); } Drive(1, "edge", path);

        // pushed slowly, let go, at rest a little off centre; then the same on a pad whose positions are farther apart between 60 and 90 %
        List<(double, Vec)> Pushes(Func<double, double> pad) { var p = new List<(double, Vec)>(); double at = 0; for (int trip = 0; trip < 3; trip++) for (double u = 0; u < 3.4; u += .001, at += .001) { double h = u < .3 ? .06 : u < 2.8 ? .06 + .94 * (u - .3) / 2.5 : u < 3 ? 1 : u < 3.04 ? 1 - .94 * (u - 3) / .04 : .06; if (u is > .3 and < 2.8) h += .012 * Math.Sin(u * 2.3 + trip) * Math.Sin(h * Math.PI); p.Add((at, new(pad(Math.Clamp(h, 0, 1)), .01))); } return p; }
        Drive(2, "coarse", Pushes(h => { double g = h is > .6 and < .9 ? .0015 : .0005; return Math.Round(h / g) * g; })); if (Private<StepsView>(tests[2], "steps").Visibility != Visibility.Visible) problems.Add("the coarser part of the travel is not shown");
        // a noisy pad at 8000 Hz that rests a little on the other side of 0, with a name of its own
        Private<TextBox>(page, "name").Text = "Pad 8K"; List<(double, Vec)> fast = []; double w = 0; for (int trip = 0; trip < 3; trip++) for (double u = 0; u < 3.2; u += .000125, w += .000125) { double h = u < .4 ? -.006 : u < 2.8 ? -.006 + 1.006 * Math.Pow((u - .4) / 2.4, 1 + .15 * trip) : u < 3 ? 1 : -.006; fast.Add((w, new(Math.Round((h + (u is > .4 and < 3 ? 1 : .4) * (Noise(.0011) + Noise(.0011))) * 21500 / 2) / (21500 / 2), .01))); }
        Drive(2, "8k", fast); Private<TextBox>(page, "name").Text = "Pad 1K"; Drive(2, "line0", Pushes(h => Math.Round((h + Noise(.0014)) * 16384) / 16384));
        // a pad that says nothing at rest and repeats one position in ten while it moves: two numbers, twice
        Private<TextBox>(page, "name").Text = "Pad quiet"; List<(double, Vec)> quiet = []; double z = 0; for (int trip = 0; trip < 3; trip++) for (int i = 0; i < 5400; i++, z += .001) { double v = (i - 2200 - (i % 10 == 0 ? 1.1 : 0)) / 2800.0, h = v < 0 ? .015 : v < 1 ? .015 + .985 * Math.Pow(v, 1 + .1 * trip) + .004 * Math.Sin(v * 180) * Math.Sin(v * Math.PI) : i < 5200 ? 1 : .015; quiet.Add((z, new(Math.Round(Math.Min(1, h) * 7850) / 7850, 0))); }
        Drive(2, "quiet0", quiet); Drive(2, "quiet", quiet); if (!Private<LinearResult>(tests[2], "result").Frozen) problems.Add("the pad frozen at rest is not said"); Private<TextBox>(page, "name").Text = "Pad 1K";
        path = Pushes(h => Math.Round((h + Noise(.0016)) * 16384) / 16384);
        Drive(2, "line", path); if (Private<StepsView>(tests[2], "steps").Visibility == Visibility.Visible) problems.Add("an even pad shows the graph of the steps"); First<ScrollViewer>(Root, x => x == tests[2])?.ScrollToEnd(); Root.UpdateLayout(); Picture($"{lang}-test-line-end"); 
        // nobody touches the pad: one axis three times as loud, partly a steady 800 Hz; then a pad that says nothing
        void Still(string name, Func<double, Vec> l, Func<double, Vec> r)
        {
            page.Open(3); var test = tests[3]; var type = typeof(PadTest); session.Bridge.Feed.Begin((Action)type.GetField("stopped", Any)!.GetValue(test)!); type.GetProperty("Running", Any)!.SetValue(test, true); test.GetType().GetMethod("Prepare", Any)!.Invoke(test, null); type.GetMethod("Layout", Any)!.Invoke(test, null); double from = StickFeed.Now - 11;
            for (int i = 0; i < 88000; i++) { double at = i / 8000.0; session.Bridge.Tap.Write(l(at), r(at), (long)((from + at) * System.Diagnostics.Stopwatch.Frequency)); if (i % 16000 == 15999) { if (i == 47999) { session.Bridge.Feed.Drain((t, a, b) => { if (t < from + at + .001) test.GetType().GetMethod("Feed", Any)!.Invoke(test, [t, a, b]); }); test.GetType().GetMethod("Advance", Any)!.Invoke(test, [snap, 0.0]); Root.UpdateLayout(); Picture($"{lang}-test-{name}-live"); Texts(Root, name + " live"); } else session.Bridge.Feed.Drain((t, a, b) => { if (t < from + at + .001) test.GetType().GetMethod("Feed", Any)!.Invoke(test, [t, a, b]); }); } }
            test.Tick(snap); if (!session.Bridge.Feed.Idle) { problems.Add($"{name}: the test does not end"); test.Cancel(); return; } Root.UpdateLayout(); if (First<TestSheet>(test, x => x.IsVisible) is not { } sheet) { problems.Add($"{name}: no result"); return; } Texts(Root, name); Picture($"{lang}-test-{name}"); Sheet(sheet, $"{lang}-sheet-{name}");
        }
        double Q(double v) => Math.Round(v * 10800) / 10800; double Near0() => Noise(.0004) + Noise(.0004) + Noise(.0004); Still("noise", at => new(Q(-.0125 + 2 * Near0() + .0004 * Math.Sin(2 * Math.PI * 800 * at)), Q(.002 + Near0())), at => new(Q(.006 + Near0()), Q(-.003 + Near0())));
        if (Private<NoiseResult>(tests[3], "result").Loudest() is not { Axis: 0 }) problems.Add("noise: the loud axis is not told");
        First<ScrollViewer>(Root, x => x == tests[3])?.ScrollToEnd(); Root.UpdateLayout(); Picture($"{lang}-test-noise-end"); Still("still", at => new(-.0125, .002), at => new(.006, -.003));
        // a dead zone hides the noise of both sticks; then the left one held aside by a rubber band
        Still("zone", _ => default, _ => default); if (!Private<NoiseResult>(tests[3], "result").AnyHidden || !Private<HeldCard>(tests[3], "held").IsVisible) problems.Add("noise: the dead zone is not told"); tests[3].Tick(snap with { Raw = new State(new(-.16, .19), new(.04, 0), 0, 0, 0) }); tests[3].ScrollToTop(); Root.UpdateLayout(); Picture($"{lang}-test-zone-card"); Texts(Root, "held card");
        Still("held", at => new(Q(-.16 + Near0()), Q(.19 + Near0())), _ => default); if (!Private<NoiseResult>(tests[3], "result").AnyHeld) problems.Add("noise: the held stick is not told"); page.Open(4); await Idle(); Picture($"{lang}-test-app"); Texts(Root, "test app"); page.Open(0);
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

    /// <summary>Someone who followed the tours of an earlier version: only the new bubbles, once.</summary>
    static async Task News(string lang)
    {
        string Seen() => session.Settings.Display.ToursSeen; var on = typeof(MainWindow).GetField("started", BindingFlags.NonPublic | BindingFlags.Instance)!; bool was = (bool)on.GetValue(win)!; on.SetValue(win, true); win.Width = 1020; win.Height = 760; session.SaveSettings(x => x with { AdvancedMode = false, Display = x.Display with { ToursSeen = "home,tuning,calibration,profiles,measure,diag,settings,macros" } }); session.NotifyModeChanged();
        foreach (var (page, count) in new[] { ("tuning", 1), ("profiles", 3), ("diag", 1), ("measure", 3), ("calibration", 0), ("settings", 0) })
        {
            win.Navigate("home"); await Idle(); win.Navigate(page); await Idle(); if ((win.Tour?.Count ?? 0) != count) { problems.Add($"news {page}: {win.Tour?.Count ?? 0} bubbles, {count} expected"); win.Tour?.Close(false); continue; } if (win.Tour is not { } tour) continue;
            Picture($"{lang}-news-{page}"); Texts(Root, "news " + page); for (int i = 0; i < count; i++) { if (tour.Layout.Hole == null) problems.Add($"news {page} {tour.Current.Id}: nothing to point at"); tour.Go(1); await Idle(); } if (win.Tour != null || !Seen().Contains(page + "@1")) problems.Add($"news {page}: not remembered, {Seen()}"); win.Navigate("home"); await Idle(); win.Navigate(page); await Idle(); if (win.Tour != null) { problems.Add($"news {page}: shown twice"); win.Tour.Close(false); }
        }
        // what only the advanced mode shows waits for it
        session.SaveSettings(x => x with { AdvancedMode = true }); session.NotifyModeChanged(); await Idle(); win.Navigate("home"); await Idle(); win.Navigate("calibration"); await Idle(); if (win.Tour is not { Count: 1 } late) problems.Add("news calibration: not offered in the advanced mode"); else { Picture($"{lang}-news-calibration"); late.Close(true); } on.SetValue(win, was);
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
