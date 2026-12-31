using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace ProInput;

/// <summary>The Overlay tab.</summary>
internal sealed class OverlayPage : Grid
{
    public OverlayPage(Session s) => Children.Add(Ui.Scroll(Ui.Stack(Ui.Title("ovl.title"), Ui.Sub(Loc.T("ovl.sub")), new Border { Height = 10 }, new OverlayCard(s))));
}

/// <summary>The controller shown in OBS (see OverlayServer): on or off, which controller, how it is drawn, its colour, the colour of what is pressed, which position, and what to do in OBS.</summary>
internal sealed class OverlayCard : Border
{
    static readonly string[] Colours = ["#ffffff", "#ff4fa3", "#22d3ff", "#ff4b4b", "#ffc23d", "#52dc4e", "#a36bff"];
    readonly Session session; readonly List<OverlaySkin> skins = OverlaySkin.LoadAll(OverlayServer.Folder, Loc.Instance.Language); readonly TextBlock status = Ui.Label("", 13, true, Ui.Muted), copied = Ui.Label("", 12, false, Ui.Ok);
    readonly Image picture = new() { Height = 220, MaxWidth = 420, Stretch = Stretch.Uniform, Margin = new Thickness(0, 8, 0, 8) }; readonly TextBlock name = Ui.Label("", 13, true); readonly Border toneBox = new(); readonly List<string> pads; ChipSelector? pad, style; string shown = ""; bool filling; readonly WrapPanel colours = new(); readonly StackPanel body = new(); readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    OverlaySettings Set => session.Settings.Overlay;
    OverlaySkin? Chosen => skins.FirstOrDefault(s => s.Id == Set.Skin) ?? skins.FirstOrDefault();

    public OverlayCard(Session s)
    {
        session = s; Ui.Mark(this, "overlay"); pads = [.. skins.Select(k => k.Pad).Distinct()];
        var on = Ui.Check(Loc.T("ovl.enable"), Set.Enabled, v => { Change(x => x with { Enabled = v, Token = x.Token == "" ? OverlaySettings.NewToken() : x.Token }); Refresh(); }, Loc.T("ovl.enable.hint")); Ui.Mark(on, "overlay.enable");
        pad = Chips(Loc.T("ovl.picture"), [.. pads.Select(p => Loc.T("ovl.pad." + p))]); pad.Picked += i => Pick(pad: pads[i]); style = Chips(Loc.T("ovl.style"), [.. Styles.Select(k => Loc.T("ovl.style." + k))]); style.Picked += i => Pick(style: Styles[i]);
        var credit = Ui.Label(Loc.T("ovl.credit"), 12, false, Ui.Muted); name.TextAlignment = credit.TextAlignment = TextAlignment.Center; var view = new Border { Background = Ui.Panel2, CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Margin = new Thickness(0, 4, 0, 4), Child = Ui.Stack(picture, name, credit) };
        var position = new ChipSelector([Loc.T("ovl.sent"), Loc.T("ovl.real")], 2); position.Select(Set.Real ? 1 : 0); position.Picked += i => Change(x => x with { Real = i == 1 });
        var path = new TextBox { Text = OverlayServer.PageFile, IsReadOnly = true, Padding = new Thickness(8), MinWidth = 280, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 8, 0), TextWrapping = TextWrapping.Wrap }; System.Windows.Automation.AutomationProperties.SetName(path, Loc.T("ovl.file"));
        var copy = Ui.Btn(Loc.T("ovl.copy"), (_, _) => { HealthCard.Copy(OverlayServer.PageFile); copied.Text = "✔ " + Loc.T("ovl.copied"); }, true);
        var preview = Ui.Btn(Loc.T("ovl.preview"), (_, _) => Updater.OpenPage(session.Overlay.Preview));
        foreach (var e in new UIElement[] { status, Small("ovl.picture"), pad, view, Small("ovl.style"), style, Small("ovl.tone"), toneBox, Small("ovl.colour"), colours, Small("ovl.position"), position, Ui.Label(Loc.T("ovl.position.hint"), 12, false, Ui.Muted), new Border { Height = 10 },
            Small("ovl.obs"), Ui.Label(Loc.T("ovl.obs.steps"), 13), new Border { Height = 6 }, path, new Border { Height = 6 }, Ui.Row(copy, preview, copied) }) body.Children.Add(e);
        Child = Ui.Card(Ui.Stack(skins.Count == 0 ? Ui.Label(Loc.T("ovl.none"), 13, false, Ui.Warn) : on, body));
        timer.Tick += (_, _) => ShowStatus(); IsVisibleChanged += (_, _) => { if (IsVisible) { Refresh(); timer.Start(); } else timer.Stop(); };
        Refresh();
    }

    static TextBlock Small(string key) { var t = Ui.Label(Loc.T(key), 13, true, Ui.Muted); t.Margin = new Thickness(0, 10, 0, 2); return t; }
    void Change(Func<OverlaySettings, OverlaySettings> f) => session.SaveSettings(x => x with { Overlay = f(x.Overlay) });

    /// <summary>One choice changed; the others stay, as far as this controller has them.</summary>
    void Pick(string? pad = null, string? tone = null, string? style = null)
    {
        if (filling || Chosen is not { } now || OverlaySkin.Nearest(skins, pad ?? now.Pad, tone ?? now.Tone, style ?? now.Style) is not { } next) return;
        Change(x => x with { Skin = next.Id }); Refresh();
    }

    /// <summary>The chosen picture, the only one read from the disk.</summary>
    void ShowPicture(OverlaySkin skin)
    {
        if (shown == skin.Id) return; shown = skin.Id; picture.Source = null; System.Windows.Automation.AutomationProperties.SetName(picture, skin.Name);
        try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(skin.Picture); b.EndInit(); b.Freeze(); picture.Source = b; }
        catch (Exception e) when (e is IOException or NotSupportedException) { Log.WarnOnce("overlay-" + skin.Id, "Overlay picture: " + e.Message); }
    }

    static readonly string[] Styles = ["3d", "dessin"], Tones = ["noir", "blanc"];
    static ChipSelector Chips(string name, IReadOnlyList<string> items) { var c = new ChipSelector(items, items.Count); System.Windows.Automation.AutomationProperties.SetName(c, name); return c; }

    void Refresh()
    {
        body.Visibility = UpdateView.If(Set.Enabled && skins.Count > 0); colours.Children.Clear(); if (Chosen is not { } skin) return;
        filling = true; pad?.Select(pads.IndexOf(skin.Pad)); style?.Select(Array.IndexOf(Styles, skin.Style)); var mine = Tones.Where(t => skins.Any(k => k.Pad == skin.Pad && k.Tone == t)).ToArray();
        var tone = Chips(Loc.T("ovl.tone"), [.. mine.Select(t => Loc.T(skin.Pad == "ps4" && t == "blanc" ? "ovl.tone.blanc.ps4" : "ovl.tone." + t))]); tone.Select(Array.IndexOf(mine, skin.Tone)); tone.Picked += i => Pick(tone: mine[i]); toneBox.Child = tone; filling = false; name.Text = skin.Name; if (Set.Enabled) ShowPicture(skin);
        foreach (var c in Colours.Prepend("").Where(c => c == "" || !c.Equals(skin.Accent, StringComparison.OrdinalIgnoreCase)))
        {
            bool sel = Set.Accent.Equals(c, StringComparison.OrdinalIgnoreCase) || c == "" && Set.Accent.Equals(skin.Accent, StringComparison.OrdinalIgnoreCase);
            var dot = new Button { Template = Ui.Swatch, Cursor = System.Windows.Input.Cursors.Hand, Width = 38, Height = 34, Margin = new Thickness(0, 0, 8, 6), Background = Ui.B(c == "" ? skin.Accent : c), BorderBrush = sel ? Ui.Text : Ui.Line, BorderThickness = new Thickness(sel ? 3 : 1), ToolTip = c == "" ? Loc.T("ovl.colour.own") : c };
            System.Windows.Automation.AutomationProperties.SetName(dot, c == "" ? Loc.T("ovl.colour.own") : c); dot.Click += (_, _) => { Change(x => x with { Accent = c }); Refresh(); }; colours.Children.Add(dot);
        }
        ShowStatus();
    }

    void ShowStatus()
    {
        var o = session.Overlay; if (!Set.Enabled) return;
        (status.Text, status.Foreground) = o.Error != "" ? ("▲ " + Loc.T("ovl.error", o.Error), Ui.Warn) : o.Pages > 0 ? ("✔ " + Loc.T("ovl.connected", o.Pages), Ui.Ok) : ("○ " + Loc.T("ovl.waiting"), Ui.Muted);
    }
}
