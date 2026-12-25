using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
namespace ProInput;

/// <summary>Profiles page: the shortcuts of the pad and the profile of each game.</summary>
internal sealed class SwitchCards : StackPanel
{
    readonly Session session; readonly StackPanel rows = new(), games = new(); readonly ComboBox modifier, program = Ui.Combo(), programProfile = Ui.Combo(); bool filling;
    static readonly int[] Default = [11, 12, 13, 14];
    readonly int[] buttons = [.. Default];      // the button of each of the four rows

    public SwitchCards(Session s)
    {
        session = s; modifier = Ui.Combo([.. Enumerable.Range(0, 15).Select(i => Loc.T("pad.btn." + i))]); modifier.SelectedIndex = Math.Clamp(s.Settings.Switch.Modifier, 0, 14); System.Windows.Automation.AutomationProperties.SetName(modifier, Loc.T("sw.modifier"));
        modifier.SelectionChanged += (_, _) => { if (!filling && modifier.SelectedIndex >= 0) Save(x => x with { Modifier = modifier.SelectedIndex }); };
        var held = Ui.Label(Loc.T("sw.modifier")); held.Margin = new Thickness(0, 0, 8, 0);
        Children.Add(Ui.Card(Ui.Stack(Ui.H2("sw.title"), Ui.Sub(Loc.T("sw.desc")), new Border { Height = 8 }, Ui.Row(held, modifier), rows,
            Ui.Check(Loc.T("sw.rumble"), s.Settings.Switch.Rumble, on => Save(x => x with { Rumble = on })), Ui.Label(Loc.T("sw.note"), 12, false, Ui.Muted))));
        var refresh = Ui.Btn(Loc.T("pad.rescan"), (_, _) => FillPrograms()); var add = Ui.Btn(Loc.T("gm.add"), (_, _) => AddGame(), true);
        Children.Add(Ui.Card(Ui.Stack(Ui.H2("gm.title"), Ui.Check(Loc.T("gm.on"), s.Settings.Switch.Games, on => Save(x => x with { Games = on }), Loc.T("gm.desc")), games, new Border { Height = 8 },
            Ui.Label(Loc.T("gm.choose"), 13, false, Ui.Muted), Ui.Row(program, refresh), Ui.Row(programProfile, add), Ui.Label(Loc.T("gm.privacy"), 12, false, Ui.Muted))));
        foreach (var c in new[] { program, programProfile }) c.Margin = new Thickness(0, 2, 8, 2);
        System.Windows.Automation.AutomationProperties.SetName(program, Loc.T("gm.choose")); System.Windows.Automation.AutomationProperties.SetName(programProfile, Loc.T("dash.profile"));
        int row = 0; foreach (var k in s.Settings.Switch.Shortcuts.Where(k => !Default.Contains(k.Button)).Take(4)) { while (row < 3 && s.Settings.Switch.Shortcuts.Any(z => z.Button == buttons[row])) row++; buttons[row] = k.Button; }
        Refill(); IsVisibleChanged += (_, _) => { if (IsVisible) FillPrograms(); };
    }

    void Save(Func<SwitchSettings, SwitchSettings> f) => session.SaveSettings(x => x with { Switch = f(x.Switch) });

    /// <summary>Called when the list of profiles changed.</summary>
    public void Refill()
    {
        filling = true;
        try
        {
            var all = session.Choices(); rows.Children.Clear(); games.Children.Clear(); var w = session.Settings.Switch;
            for (int i = 0; i < buttons.Length; i++)
            {
                int row = i; var b = Ui.Combo([.. Enumerable.Range(0, 15).Select(n => Loc.T("pad.btn." + n))]); b.SelectedIndex = buttons[i]; b.MinWidth = 150; b.Margin = new Thickness(0, 2, 8, 2);
                var p = Profiles(all, w.Shortcuts.FirstOrDefault(k => k.Button == buttons[i])?.Profile, true); System.Windows.Automation.AutomationProperties.SetName(b, Loc.T("sw.button", i + 1)); System.Windows.Automation.AutomationProperties.SetName(p, Loc.T("sw.profile", i + 1));
                b.SelectionChanged += (_, _) =>
                {
                    int to = b.SelectedIndex; if (filling || to < 0 || to == buttons[row]) return;
                    if (buttons.Contains(to) || to == session.Settings.Switch.Modifier) { Ui.Info(Loc.T("sw.taken")); filling = true; b.SelectedIndex = buttons[row]; filling = false; return; }
                    int from = buttons[row]; buttons[row] = to; string? id = session.Settings.Switch.Shortcuts.FirstOrDefault(k => k.Button == from)?.Profile; if (id != null) Save(x => x.WithShortcut(from, "").WithShortcut(to, id));
                };
                p.SelectionChanged += (_, _) => { if (filling || p.SelectedItem is not Item it) return; Save(x => x.WithShortcut(buttons[row], it.Id)); Dispatcher.BeginInvoke(Refill); };
                rows.Children.Add(Ui.Row(Plus(), b, Arrow(), p));
            }
            foreach (var g in w.GameList)
            {
                var p = Profiles(all, g.Profile, false); p.SelectionChanged += (_, _) => { if (!filling && p.SelectedItem is Item it) Save(x => x.WithGame(g.Exe, it.Id)); };
                var name = Ui.Label(g.Exe, 13, true); name.Width = 200; System.Windows.Automation.AutomationProperties.SetName(p, g.Exe);
                games.Children.Add(Ui.Row(name, p, Ui.Btn(Loc.T("btn.delete"), (_, _) => { Save(x => x.WithGame(g.Exe, "")); Refill(); })));
            }
            var keep = (programProfile.SelectedItem as Item)?.Id; Fill(programProfile, all, keep ?? all[0].Id, false);
        }
        finally { filling = false; }
        static TextBlock Plus() { var t = Ui.Label("+", 14, true, Ui.Muted); t.Margin = new Thickness(0, 0, 8, 0); return t; }
        static TextBlock Arrow() { var t = Ui.Label("→", 14, false, Ui.Muted); t.Margin = new Thickness(0, 0, 8, 0); return t; }
    }

    sealed record Item(string Id, string Name) { public override string ToString() => Name; }
    static ComboBox Profiles(IReadOnlyList<ProfileChoice> all, string? id, bool none) { var c = Ui.Combo(); c.MinWidth = 220; c.Margin = new Thickness(0, 2, 8, 2); Fill(c, all, id, none); return c; }
    static void Fill(ComboBox c, IReadOnlyList<ProfileChoice> all, string? id, bool none)
    {
        c.Items.Clear(); if (none) c.Items.Add(new Item("", Loc.T("sw.none"))); foreach (var p in all) c.Items.Add(new Item(p.Id, p.Name));
        if (!string.IsNullOrEmpty(id) && all.All(p => p.Id != id)) c.Items.Add(new Item(id, Session.NameOf(id) + " " + Loc.T("sw.gone")));
        c.SelectedItem = c.Items.Cast<Item>().FirstOrDefault(i => i.Id == (id ?? "")) ?? (none ? c.Items[0] : null);
    }

    async void FillPrograms()
    {
        var names = await Task.Run(() => { try { return Programs.Open(); } catch (Exception e) { Log.Handled("Listing the open programs", e); return []; } });
        var was = program.SelectedItem as string; program.Items.Clear(); foreach (var n in names) program.Items.Add(n); program.SelectedItem = was != null && names.Contains(was) ? was : names.FirstOrDefault(n => n.Equals("RocketLeague.exe", StringComparison.OrdinalIgnoreCase)) ?? names.FirstOrDefault();
    }

    void AddGame()
    {
        if (program.SelectedItem is not string exe || programProfile.SelectedItem is not Item p) return;
        Save(x => x.WithGame(exe, p.Id)); Refill();
    }
}

/// <summary>The name of the profile just loaded, over the other windows for a moment. It never takes the focus nor the mouse. A game in exclusive full screen hides it.</summary>
internal sealed class ProfileFlash : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h, int index, int value);
    static ProfileFlash? shown; readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.4) };

    public static void Say(string text, bool good = true)
    {
        shown?.Close();
        try { shown = new ProfileFlash(text, good); shown.Show(); } catch (Exception e) { Log.Handled("Showing the profile's name", e); shown = null; }
    }

    ProfileFlash(string text, bool good)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = System.Windows.Media.Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Focusable = false; IsHitTestVisible = false; SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
        Content = new Border { Background = Ui.Panel, BorderBrush = good ? Ui.Accent : Ui.Warn, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Padding = new Thickness(22, 12, 22, 12), Child = Ui.Label(text, 18, true, null, false), LayoutTransform = Ui.ZoomTransform };
        Loaded += (_, _) => { var a = SystemParameters.WorkArea; Left = a.Left + (a.Width - ActualWidth) / 2; Top = a.Top + 40; };
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetWindowLongW(h, -20, GetWindowLongW(h, -20) | 0x08000000 | 0x80 | 0x20); };      // no activation, not in Alt+Tab, clicks go through
        timer.Tick += (_, _) => Close(); Closed += (_, _) => { timer.Stop(); if (shown == this) shown = null; }; timer.Start();
    }
}

/// <summary>Pasting a share code: what it holds is shown before anything is added, and nothing is ever replaced.</summary>
internal sealed class ShareWindow : Window
{
    readonly TextBox box = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6), Background = Ui.Panel2, Foreground = Ui.Text, CaretBrush = Ui.Text }; readonly StackPanel preview = new(); readonly Button add; public ProfileFile? Found { get; private set; }

    public ShareWindow(string initial)
    {
        Title = Loc.T("share.paste"); WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Bg; Foreground = Ui.Text; ShowInTaskbar = false;
        add = Ui.Btn(Loc.T("share.add"), (_, _) => DialogResult = true, true); var cancel = Ui.Btn(Loc.T("btn.cancel"), (_, _) => DialogResult = false); cancel.IsCancel = true;
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.T("share.paste")); box.Text = initial; box.TextChanged += (_, _) => Look();
        var buttons = Ui.Row(add, cancel); buttons.HorizontalAlignment = HorizontalAlignment.Right; var root = new DockPanel { Margin = new Thickness(18) }; DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        root.Children.Add(Ui.Scroll(Ui.Stack(Ui.Label(Loc.T("share.paste.desc"), 13, false, Ui.Muted), new Border { Height = 8 }, box, new Border { Height = 10 }, preview))); Ui.Fill(this, root, 600, 560, 440, 380); Look(); Loaded += (_, _) => box.Focus();
    }

    void Look()
    {
        var (p, err) = ShareCode.Read(box.Text); Found = p; add.IsEnabled = p != null; preview.Children.Clear();
        if (p == null) { if (box.Text.Trim().Length > 0) preview.Children.Add(Ui.Label("▲ " + Loc.T("share.err." + err.ToString().ToLowerInvariant()), 13, false, Ui.Warn)); return; }
        preview.Children.Add(Ui.Card(Ui.Stack([Ui.Label(p.Name, 16, true), new Border { Height = 6 }, .. Describe(p.Settings).Select(l => Ui.Label(l, 13))])));
    }

    /// <summary>The settings of a profile in a few lines.</summary>
    internal static IEnumerable<string> Describe(Profile p)
    {
        static string P(double v) => (v * 100).ToString("0.#") + " %";
        string Curve(CurveKind k, double power, double sine) => k switch { CurveKind.Custom => Loc.T("share.curve.custom"), CurveKind.Sine => Loc.T("share.curve.sine", sine.ToString("0.##")), _ => power == 1 ? Loc.T("share.curve.linear") : Loc.T("share.curve.power", power.ToString("0.##")) };
        string Stick(string name, Stick s) => name + " : " + (s.Bypass || s == new Stick() ? Loc.T("tune.native.short") : string.Join(" · ", new[] {
            s.Bits == 0 ? Loc.T("tune.native.short") : Loc.T("tune.bits.short", s.Bits), Loc.T("tune.shape.short") + " " + Loc.T("tune.shape." + s.Shape.ToString().ToLowerInvariant()) + " " + P(s.Dead), Loc.T("tune.gate.short") + " " + Loc.T("tune.gate." + s.Gate.ToString().ToLowerInvariant()),
            Loc.T("tune.anti") + " " + P(s.Anti), Loc.T("tune.outerdead") + " " + P(s.OuterDead), Curve(s.CurveType, s.Curve, s.SineAmount), s.GainX != 1 || s.GainY != 1 ? $"X {P(s.GainX)} / Y {P(s.GainY)}" : "" }.Where(t => t.Length > 0)));
        yield return Stick(Loc.T("tune.left"), p.Left); yield return Stick(Loc.T("tune.right"), p.Right);
        string Trigger(TriggerSettings t) => $"{P(t.Dead)} → {P(t.Max)}, {Curve(t.CurveType, t.Curve, t.SineAmount)}"; yield return Loc.T("tune.triggers") + " : " + (p.LT == p.RT ? Trigger(p.LT) : Trigger(p.LT) + "  |  " + Trigger(p.RT));
    }
}
