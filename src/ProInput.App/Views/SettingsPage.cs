using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>What the display and update settings act on: the main window.</summary>
internal sealed record DisplayActions(Action TextSizeChanged, Action PaletteChanged, Func<UIElement> Updates);

internal sealed class SettingsPage : Grid
{
    public SettingsPage(Session s, Action<string> languageChanged, Action openWizard, DisplayActions display)
    {
        var lang = Ui.Combo([Loc.T("set.lang.auto"), .. Loc.Languages.Select(l => l.Name)]);
        lang.SelectedIndex = s.Settings.Language == "" ? 0 : 1 + Math.Max(0, Array.FindIndex(Loc.Languages, l => l.Code == s.Settings.Language));
        lang.SelectionChanged += (_, _) =>
        {
            string code = lang.SelectedIndex <= 0 ? "" : Loc.Languages[lang.SelectedIndex - 1].Code;
            if (code == s.Settings.Language) return;
            s.SaveSettings(x => x with { Language = code });
            languageChanged(code == "" ? Loc.DetectSystemLanguage() : code);
        };

        var licenses = Ui.Btn(Loc.T("set.licenses"), (_, _) =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "licenses");
            try { System.Diagnostics.Process.Start("explorer.exe", dir); } catch (Exception e) { Ui.Error(e.Message); }
        });

        var about = Ui.Label($"ProInput {AppPaths.Version} — GPL-3.0 — github.com/Damosgore/ProInput_Beta\nSDL3 (zlib) · HIDMaestro (MIT) · HidHide (MIT) · .NET (MIT)\n" + Loc.T("set.notaffiliated"), 12, false, Ui.Muted);
        about.TextWrapping = TextWrapping.Wrap;

        // Performance options (advanced mode): they trade power use or system settings for latency, so they are explained and hidden in simple mode
        perfCard = Ui.Card(Ui.Stack(Ui.H2("rate.perfsection"), Ui.Label(Loc.T("rate.perfsection.hint"), 12, false, Ui.Warn),
            Ui.Check(Loc.T("set.power"), s.Settings.LowLatencyPower, v => s.SaveSettings(x => x with { LowLatencyPower = v }), Loc.T("set.power.desc")),
            Ui.Check(Loc.T("set.drvboost"), s.Settings.DriverBoost, v => s.SaveSettings(x => x with { DriverBoost = v }), Loc.T("set.drvboost.desc"))));
        advCheck = Ui.Check(Loc.T("mode.adv"), s.Settings.AdvancedMode, v => { s.SaveSettings(x => x with { AdvancedMode = v }); s.NotifyModeChanged(); }, Loc.T("mode.adv.hint"));
        perfCard.Visibility = s.Settings.AdvancedMode ? Visibility.Visible : Visibility.Collapsed;
        s.ModeChanged += () => Dispatcher.BeginInvoke(() => { perfCard.Visibility = s.Settings.AdvancedMode ? Visibility.Visible : Visibility.Collapsed; if (advCheck.IsChecked != s.Settings.AdvancedMode) advCheck.IsChecked = s.Settings.AdvancedMode; });

        // Virtual controller: Xbox 360 or a PlayStation pad, and where the paddles / touchpad click go
        var padNames = VirtualPads.All.Select(p => Loc.T("pad." + p.Id)).ToArray();
        var padCombo = Ui.Combo(padNames);
        padCombo.SelectedIndex = Math.Max(0, VirtualPads.All.ToList().IndexOf(VirtualPads.Parse(s.Settings.VirtualPad)));
        var padNote = Ui.Label(Loc.T("pad.steam"), 12, false, Ui.Warn);
        padNote.TextWrapping = TextWrapping.Wrap;
        padNote.Visibility = padCombo.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        // "Apply now": only while a virtual pad runs and its type differs from the chosen one (otherwise the choice simply applies at the next activation)
        var applyStatus = Ui.Label("", 12, false, Ui.Muted); applyStatus.TextWrapping = TextWrapping.Wrap;
        Button? applyNow = null;
        void RefreshApply()
        {
            bool differs = s.Bridge.Snapshot.Virtual && s.Bridge.ActivePad.Id != VirtualPads.Parse(s.Settings.VirtualPad).Id;
            applyNow!.Visibility = differs ? Visibility.Visible : Visibility.Collapsed;
            if (differs && applyStatus.Text.Length == 0) applyStatus.Text = Loc.T("pad.restart");
            if (!differs && applyNow.IsEnabled) applyStatus.Text = "";
        }
        applyNow = Ui.Btn(Loc.T("pad.applynow"), async (_, _) =>
        {
            applyNow!.IsEnabled = false; applyStatus.Text = Loc.T("pad.applying");
            try
            {
                var why = await s.SwitchVirtualPadAsync();
                applyStatus.Text = why switch
                {
                    null => Loc.T("pad.applied", Loc.T("pad." + s.Bridge.ActivePad.Id)),
                    "inactive" or "same" => "",
                    _ => Loc.T("pad.applyfail", why),
                };
            }
            catch (Exception ex) { applyStatus.Text = Loc.T("pad.applyfail", ex.Message); }
            finally { applyNow.IsEnabled = true; RefreshApply(); }
        }, true);
        padCombo.SelectionChanged += (_, _) =>
        {
            int i = Math.Max(0, padCombo.SelectedIndex);
            s.SaveSettings(x => x with { VirtualPad = VirtualPads.All[i].Id });
            padNote.Visibility = i > 0 ? Visibility.Visible : Visibility.Collapsed;
            applyStatus.Text = ""; RefreshApply();
        };
        s.Changed += () => Dispatcher.BeginInvoke(RefreshApply);
        RefreshApply();
        string[] targets = [Loc.T("pad.extras.default"), .. Enumerable.Range(0, 15).Select(i => Loc.T("pad.btn." + i))];
        UIElement ExtraRow(string key, int current, Func<AppSettings, int, AppSettings> save)
        {
            var box = Ui.Combo(targets); box.SelectedIndex = current is >= 0 and <= 14 ? current + 1 : 0;
            box.SelectionChanged += (_, _) => { int t = Math.Max(0, box.SelectedIndex) - 1; s.SaveSettings(x => save(x, t)); };
            var lab = Ui.Label(Loc.T(key)); lab.Width = 220; lab.VerticalAlignment = VerticalAlignment.Center;
            return Ui.Row(lab, box);
        }
        var hintLabel = Ui.Label(Loc.T("pad.extras.hint"), 12, false, Ui.Muted); hintLabel.TextWrapping = TextWrapping.Wrap;
        var padHint = Ui.Label(Loc.T("pad.hint"), 12, false, Ui.Muted); padHint.TextWrapping = TextWrapping.Wrap;
        var padCard = Ui.Card(Ui.Stack(Ui.H2("pad.title"), padHint, padCombo, Ui.Row(applyNow), applyStatus, padNote));
        var extrasCard = Ui.Card(Ui.Stack(Ui.H2("pad.extras.title"), hintLabel,
            ExtraRow("pad.extra.lback", s.Settings.ExtraLeftBack, (x, t) => x with { ExtraLeftBack = t }),
            ExtraRow("pad.extra.rback", s.Settings.ExtraRightBack, (x, t) => x with { ExtraRightBack = t }),
            ExtraRow("pad.extra.lfn", s.Settings.ExtraLeftFn, (x, t) => x with { ExtraLeftFn = t }),
            ExtraRow("pad.extra.rfn", s.Settings.ExtraRightFn, (x, t) => x with { ExtraRightFn = t }),
            ExtraRow("pad.extra.touchpad", s.Settings.ExtraTouchpad, (x, t) => x with { ExtraTouchpad = t })));

        var page = Ui.Stack(Ui.Title("set.title"), new Border { Height = 10 },
            Ui.Card(Ui.Stack(Ui.H2("set.language"), lang)),
            DisplayCard(s, display), Ui.Mark(display.Updates(), "set.updates"),
            new OverlayCard(s),
            Ui.Card(Ui.Stack(Ui.H2("mode.title"), advCheck, Ui.Row(Ui.Btn(Loc.T("wiz.open"), (_, _) => openWizard())))),
            Ui.Card(Ui.Stack(
                Ui.Mark(Ui.Check(Loc.T("set.hide"), s.Settings.HideSource, v => s.SaveSettings(x => x with { HideSource = v }), Loc.T("set.hide.desc")), "set.hide"),
                Ui.Check(Loc.T("set.rumble"), s.Settings.ForwardRumble, v => s.SaveSettings(x => x with { ForwardRumble = v })),
                Ui.Check(Loc.T("set.restore"), s.Settings.RestoreOnExit, v => s.SaveSettings(x => x with { RestoreOnExit = v }), Loc.T("set.restore.desc")),
                Ui.Mark(Ui.Check(Loc.T("set.autostart"), s.Settings.AutoConnect, v => s.SaveSettings(x => x with { AutoConnect = v }), Loc.T("set.autostart.desc")), "set.autostart"),
                Ui.Mark(Ui.Check(Loc.T("set.startup"), s.Settings.StartWithWindows, v => SetStartup(s, v), Loc.T("set.startup.desc")), "set.startup"),
                Ui.Row(startupStatus, Ui.Btn(Loc.T("set.startup.fix"), (_, _) => RepairStartup(s))),
                Ui.Check(Loc.T("set.tray"), s.Settings.CloseToTray, v => s.SaveSettings(x => x with { CloseToTray = v }), Loc.T("set.tray.desc")))),
            Ui.Mark(padCard, "set.pad"), Ui.Mark(extrasCard, "set.extras"),
            perfCard,
            Ui.Card(Ui.Stack(Ui.H2("set.about"), about, new Border { Height = 8 }, Ui.Row(licenses))));
        Children.Add(Ui.Scroll(page)); RefreshStartupStatus();
    }

    /// <summary>Text size and colours, with the zones of the stick graph as an example of the colours in use.</summary>
    static Border DisplayCard(Session s, DisplayActions display)
    {
        var size = new ChipSelector([.. TextSizes.All.Select(p => p + " %")], TextSizes.All.Length); size.Select(Array.IndexOf(TextSizes.All, TextSizes.Clamp(s.Settings.Display.TextSize)));
        size.Picked += i => { s.SaveSettings(x => x with { Display = x.Display with { TextSize = TextSizes.All[i] } }); display.TextSizeChanged(); };
        var ids = Palettes.All.Select(p => p.Id).ToList(); var colors = new ChipSelector([.. ids.Select(p => Loc.T("set.colors." + p))], ids.Count); colors.Select(ids.IndexOf(Palettes.Parse(s.Settings.Display.Palette).Id));
        colors.Picked += i => { s.SaveSettings(x => x with { Display = x.Display with { Palette = ids[i] } }); display.PaletteChanged(); };
        var zones = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (color, key) in new[] { (Zones.Dead, "tune.zone.dead"), (Zones.Anti, "tune.zone.anti"), (Zones.Axis, "tune.zone.axis"), (Zones.Max, "tune.zone.max") }) zones.Children.Add(Ui.Row(Zones.Swatch(color), Ui.Label(Loc.T(key) + "    ", 11, false, Ui.Muted)));
        var parts = Ui.Stack(Ui.Label(Loc.T("set.colors"), 13, true, Ui.Muted), colors, Ui.Label(Loc.T("set.colors.hint"), 12, false, Ui.Muted), zones);
        if (Ui.HighContrast) parts.Children.Add(Ui.Label(Loc.T("set.colors.contrast"), 12, false, Ui.Warn));
        return Ui.Card(Ui.Stack(Ui.H2("set.display"), Ui.Mark(Ui.Stack(Ui.Label(Loc.T("set.text"), 13, true, Ui.Muted), size, Ui.Label(Loc.T("set.text.hint"), 12, false, Ui.Muted)), "set.text"), new Border { Height = 12 }, Ui.Mark(parts, "set.colors")));
    }

    readonly Border perfCard; readonly CheckBox advCheck;
    readonly TextBlock startupStatus = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(26, 0, 12, 0) };

    async void RefreshStartupStatus()
    {
        try { startupStatus.Text = Loc.T(await Startup.IsEnabledAsync() ? "set.startup.present" : "set.startup.absent"); }
        catch { startupStatus.Text = ""; }
    }

    async void RepairStartup(Session s)
    {
        try { await Startup.SetAsync(true); s.SaveSettings(x => x with { StartWithWindows = true, StartupAsked = true }); Ui.Info(Loc.T("set.startup.ok")); }
        catch (Exception e) { Log.Warn("Startup task: " + e.Message); Ui.Error(e.Message); }
        RefreshStartupStatus();
    }

    static async void SetStartup(Session s, bool v)
    {
        try { await Startup.SetAsync(v); s.SaveSettings(x => x with { StartWithWindows = v, StartupAsked = true }); }
        catch (Exception e) { Log.Warn("Startup task: " + e.Message); Ui.Error(e.Message); }
    }
}
