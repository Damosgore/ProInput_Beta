using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace ProInput;

/// <summary>The Remapping tab. One line per usual button of the pad, with what it does instead: another button, a key, a mouse button or nothing. The line of a pressed button lights up. Every change is used at once.</summary>
internal sealed class RemapPage : DockPanel
{
    readonly Session session; readonly TextBlock status = Ui.Label("", 12, false, Ui.Muted), note = Ui.HideEmpty(Ui.Label("", 13, true, Ui.Accent)); readonly List<Line> lines = []; readonly Button reset;
    readonly RemapCapture capture; uint lit; Line? pointed; DateTime pointedUntil;

    static readonly int[] Usual = [.. Enumerable.Range(0, 15), PadButtons.LeftTrigger, PadButtons.RightTrigger];
    /// <summary>What a button can do, in the order of the list; the keys come last.</summary>
    static readonly RemapTarget[] Targets = [default, new(RemapKind.Nothing), .. Enumerable.Range(0, PadButtons.Outputs).Select(i => new RemapTarget(RemapKind.Pad, i)), new(RemapKind.Pad, ExtraButtonMap.TouchpadBit), .. Enumerable.Range(0, Remap.MouseButtons).Select(i => new RemapTarget(RemapKind.Mouse, i)), .. Remap.Keys.Select(k => new RemapTarget(RemapKind.Key, k))];

    /// <summary>Keys that Windows has no readable name for.</summary>
    static readonly int[] Named = [0x2C, 0x5B, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB3];

    sealed record Item(RemapTarget Target, string Name) { public override string ToString() => Name; }
    sealed class Line(int button, Border box, ComboBox list, TextBlock name, TextBlock warn, Button back) { public readonly Button Back = back; public readonly TextBlock Name = name; public readonly int Button = button; public readonly Border Box = box; public readonly ComboBox List = list; public readonly TextBlock Warn = warn; public bool Filling; }

    RemapSettings Set => session.Settings.Remap;
    void Change(Func<RemapSettings, RemapSettings> f) => session.SaveSettings(x => x with { Remap = f(x.Remap) });

    public RemapPage(Session s)
    {
        session = s; var on = Ui.Check(Loc.T("remap.enable"), Set.Enabled, v => { Change(x => x with { Enabled = v }); Tick(s.Bridge.Snapshot); }, Loc.T("remap.enable.hint")); Ui.Mark(on, "remap.enable");
        reset = Ui.Btn(Loc.T("remap.reset"), (_, _) => { if (!Ui.Confirm(Loc.T("remap.reset.ask"))) return; Change(x => x with { Items = null }); foreach (var l in lines) Show(l); Tick(s.Bridge.Snapshot); });
        var ask = Ui.Btn(Loc.T("remap.ask"), (_, _) => capture!.AskSource(), true); Ui.Mark(ask, "remap.ask"); capture = new RemapCapture(s); capture.Chosen += Captured; capture.ListWanted += b => Point(b, true);
        Children.Add(new Grid { Children = { Ui.Scroll(Ui.Stack(Ui.Title("remap.title"), Ui.Sub(Loc.T("remap.sub")), new Border { Height = 12 }, Ui.Card(Ui.Stack(on, status, new Border { Height = 6 }, Ui.Row(ask, reset), note, new Border { Height = 6 }, Ui.Label(Loc.T("remap.hint"), 12, false, Ui.Muted))),
            Ui.Card(Group("remap.usual", Usual)))), capture } });
        IsVisibleChanged += (_, _) => { if (!IsVisible) return; foreach (var l in lines) Show(l); }; Tick(s.Bridge.Snapshot);
    }

    UIElement Group(string key, int[] buttons)
    {
        var all = Ui.Stack(Ui.H2(key + ".title"), Ui.Label(Loc.T(key + ".text"), 12, false, Ui.Muted), new Border { Height = 6 }); foreach (int b in buttons) all.Children.Add(Make(b)); return all;
    }

    Border Make(int button)
    {
        var name = Ui.Label(ButtonName(button), 13, true); name.Width = 190; name.VerticalAlignment = VerticalAlignment.Center; var arrow = Ui.Label("→", 14, false, Ui.Muted); arrow.Margin = new Thickness(0, 0, 10, 0); arrow.VerticalAlignment = VerticalAlignment.Center;
        var list = Ui.Combo(); list.MinWidth = 240; list.Margin = new Thickness(0, 2, 8, 2); System.Windows.Automation.AutomationProperties.SetName(list, Loc.T("remap.does", name.Text));
        var warn = Ui.HideEmpty(Ui.Label("", 12, false, Ui.Warn)); Line line = null!; var key = Ui.Btn(Loc.T("remap.key"), (_, _) => capture!.AskTarget(button)); System.Windows.Automation.AutomationProperties.SetName(key, Loc.T("remap.key") + " — " + name.Text);
        // back to the usual function without looking for it in the list; its place is kept when there is nothing to put back
        var back = Ui.Btn(Loc.T("remap.back"), (_, _) => { Put(line, default); Show(line); }); System.Windows.Automation.AutomationProperties.SetName(back, Loc.T("remap.back") + " — " + name.Text);
        var box = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = System.Windows.Media.Brushes.Transparent, Padding = new Thickness(8, 2, 8, 2), Child = Ui.Stack(Ui.Row(name, arrow, list, key, back), warn) };
        line = new(button, box, list, name, warn, back); lines.Add(line);
        // the whole list only once it is opened: there are many lines, and many keys
        list.DropDownOpened += (_, _) => { if (list.Items.Count <= 2) Fill(line, true); };
        list.PreviewKeyDown += (_, _) => { if (list.Items.Count <= 2) Fill(line, true); };
        list.SelectionChanged += (_, _) => { if (!line.Filling && list.SelectedItem is Item i) Put(line, i.Target); };
        Show(line); return box;
    }

    void Put(Line line, RemapTarget t) { if (Set.Of(line.Button) != t) Change(x => x.With(line.Button, t)); Warn(line); Tick(session.Bridge.Snapshot); }
    void Show(Line line) { Fill(line, false); Warn(line); }
    void Fill(Line line, bool whole)
    {
        line.Filling = true; var now = Set.Of(line.Button); line.List.Items.Clear(); foreach (var t in whole ? Targets : [default]) line.List.Items.Add(new Item(t, NameOf(t))); int at = line.List.Items.Cast<Item>().ToList().FindIndex(i => i.Target == now);
        if (at < 0) { line.List.Items.Add(new Item(now, NameOf(now))); at = line.List.Items.Count - 1; } line.List.SelectedIndex = at; line.Filling = false;
    }

    internal static string NameOf(RemapTarget t) => t.Kind switch
    {
        RemapKind.Nothing => Loc.T("remap.nothing"), RemapKind.Pad => t.Code == ExtraButtonMap.TouchpadBit ? Loc.T("pad.extra.touchpad") : OutputName(t.Code), RemapKind.Mouse => Loc.T("remap.mouse." + t.Code), RemapKind.Key => Array.IndexOf(Named, t.Code) >= 0 ? Loc.T("remap.k." + t.Code) : Loc.T("remap.keyname", KeySender.NameOf(t.Code)), _ => Loc.T("remap.same"),
    };

    internal static string ButtonName(int i) => i switch { PadButtons.LeftTrigger => "LT / L2", PadButtons.RightTrigger => "RT / R2", _ => Loc.T("pad.btn." + i) };
    internal static string OutputName(int i) => i switch { PadButtons.OutLT => "LT / L2", PadButtons.OutRT => "RT / R2", _ => Loc.T("pad.btn." + i) };

    /// <summary>Why this line would not do what it says.</summary>
    void Warn(Line line)
    {
        var t = Set.Of(line.Button); line.Back.Visibility = t.Kind == RemapKind.Same ? Visibility.Hidden : Visibility.Visible;
        line.Warn.Text = t == new RemapTarget(RemapKind.Pad, ExtraButtonMap.TouchpadBit) && !session.Bridge.ActivePad.HasTouchpad ? Loc.T("remap.warn.touchpad") : "";
    }

    /// <summary>The line of a button, in view and lit for a moment.</summary>
    void Point(int button, bool open = false)
    {
        if (lines.FirstOrDefault(l => l.Button == button) is not { } line) return; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { line.Box.BringIntoView(); if (open) { line.List.Focus(); line.List.IsDropDownOpen = true; } });
        pointed = line; pointedUntil = DateTime.UtcNow.AddSeconds(2.5); Light(line);
    }
    void Captured(int button, RemapTarget t)
    {
        if (lines.FirstOrDefault(l => l.Button == button) is not { } line) return; Put(line, t); Show(line); Point(button); note.Text = Loc.T("remap.done", ButtonName(button), NameOf(t)) + (Set.Enabled ? "" : " " + Loc.T("remap.done.off"));
    }

    void Light(Line l) { bool on = (lit & 1u << l.Button) != 0 || l == pointed; l.Box.BorderBrush = on ? Ui.Accent : System.Windows.Media.Brushes.Transparent; l.Box.Background = on ? Ui.AccentDark : System.Windows.Media.Brushes.Transparent; }

    /// <summary>Lights the lines of the pressed buttons, and says whether the changes are used now.</summary>
    public void Tick(Snapshot snap)
    {
        int count = Set.List.Count(e => e != null && Remap.IsSource(e.Button) && Set.Of(e.Button).Kind != RemapKind.Same); string text = !Set.Enabled ? Loc.T("remap.state.off") : count == 0 ? Loc.T("remap.state.none") : !snap.Virtual ? Loc.T("remap.state.idle") : Loc.T("remap.state.on", count); if (status.Text != text) status.Text = text; reset.IsEnabled = count > 0;
        if (pointed is { } was && DateTime.UtcNow > pointedUntil) { pointed = null; Light(was); }
        uint now = snap.Connected ? session.Bridge.RawButtons : 0; if (now == lit) return; lit = now; foreach (var l in lines) Light(l);
    }
}
