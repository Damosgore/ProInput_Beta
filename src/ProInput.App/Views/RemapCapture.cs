using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
namespace ProInput;

/// <summary>"Press what this button must do", over the Remapping page. First the button to change (skipped when it was chosen on its line), then what it does: a button of the pad, a key, or a click inside the frame.
/// While it waits, the keys do nothing else, so that Space or the Windows key can be chosen too.</summary>
internal sealed class RemapCapture : Grid
{
    enum Step { Closed, Source, Target, Missed }
    const int Seconds = 10, SettleMs = 60;      // Settle: AltGr arrives as two keys, a moment apart

    readonly Session session; readonly TextBlock title = Ui.Label("", 17, true), text = Ui.Label("", 13), zoneText = Ui.Label("", 15, true, Ui.Accent), count = Ui.Label("", 12, false, Ui.Muted), warn = Ui.HideEmpty(Ui.Label("", 13, false, Ui.Warn));
    readonly Border zone; readonly FlowRow buttons = Ui.Row(); readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    Step step; bool wasActive; int source, keySeen; uint baseline, seen; DateTime until, settle;

    /// <summary>The button and what it must do.</summary>
    public event Action<int, RemapTarget>? Chosen;
    /// <summary>The user wants the list of that button instead.</summary>
    public event Action<int>? ListWanted;
    public bool IsOpen => step != Step.Closed;

    public RemapCapture(Session s)
    {
        session = s; Visibility = Visibility.Collapsed; Background = new SolidColorBrush(Color.FromArgb(200, 1, 1, 4)); zoneText.TextAlignment = count.TextAlignment = TextAlignment.Center; text.Margin = new Thickness(0, 6, 0, 12); warn.Margin = new Thickness(0, 10, 0, 0);
        zone = new Border { Background = Ui.Panel2, BorderBrush = Ui.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), MinHeight = 110, Padding = new Thickness(16), Cursor = Cursors.Hand, Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { zoneText, count } } };
        zone.PreviewMouseDown += (_, e) => { if (step != Step.Target) return; e.Handled = true; Choose(new(RemapKind.Mouse, e.ChangedButton switch { MouseButton.Left => 0, MouseButton.Right => 1, MouseButton.Middle => 2, MouseButton.XButton1 => 3, _ => 4 })); };
        zone.PreviewMouseWheel += (_, e) => { if (step != Step.Target) return; e.Handled = true; Choose(new(RemapKind.Mouse, e.Delta > 0 ? Remap.WheelUp : Remap.WheelDown)); };
        buttons.Margin = new Thickness(0, 14, 0, 0); var card = Ui.Card(Ui.Stack(title, text, zone, warn, buttons), 22); card.MaxWidth = 560; card.Margin = new Thickness(16); card.VerticalAlignment = VerticalAlignment.Center; Children.Add(card);
        timer.Tick += (_, _) => Tick(); Unloaded += (_, _) => Close(); IsVisibleChanged += (_, _) => { if (!IsVisible) Close(); };
    }

    public void AskSource() => Listen(Step.Source);
    public void AskTarget(int button) { source = button; Listen(Step.Target); }

    /// <summary>A button already held counts once it was released and pressed again.</summary>
    void Listen(Step to)
    {
        step = to; Visibility = Visibility.Visible; warn.Text = ""; zone.Visibility = Visibility.Visible; until = DateTime.UtcNow.AddSeconds(Seconds); seen = 0; settle = default; baseline = session.Bridge.RawButtons; wasActive = Window.GetWindow(this)?.IsActive == true;
        title.Text = to == Step.Source ? Loc.T("remap.ask.source") : Loc.T("remap.ask.target", RemapPage.ButtonName(source)); text.Text = Loc.T(to == Step.Source ? "remap.ask.source.text" : "remap.ask.target.text"); zoneText.Text = Loc.T(to == Step.Source ? "remap.ask.source.zone" : "remap.ask.target.zone"); if (!session.Bridge.Snapshot.Connected) warn.Text = Loc.T("remap.ask.nopad");
        buttons.Children.Clear(); if (to == Step.Target) { Add("remap.ask.off", () => Choose(new(RemapKind.Nothing))); Add("remap.ask.same", () => Choose(default)); Add("remap.ask.list", () => { int b = source; Close(); ListWanted?.Invoke(b); }); } Add("btn.cancel", Close);
        Volatile.Write(ref keySeen, -1); session.Bridge.HoldKeys = true; session.Keys.Grab(vk => { if (vk == 0xA5) Volatile.Write(ref keySeen, vk); else Interlocked.CompareExchange(ref keySeen, vk, -1); });      // AltGr arrives as Ctrl, then Alt
        Count(); timer.Start();
    }
    void Add(string key, Action act, bool primary = false) { var b = Ui.Btn(Loc.T(key), (_, _) => act(), primary); b.Margin = new Thickness(0, 0, 8, 6); b.Focusable = step == Step.Missed; buttons.Children.Add(b); }
    void Count() { string t = Loc.T("remap.ask.count", Math.Max(1, (int)Math.Ceiling((until - DateTime.UtcNow).TotalSeconds))); if (count.Text != t) count.Text = t; }
    void Quiet() { timer.Stop(); session.Keys.Grab(null); session.Bridge.HoldKeys = false; }

    void Tick()
    {
        if (wasActive && Window.GetWindow(this)?.IsActive != true) { Close(); return; }      // the user went to another program: the keys are his again
        uint now = session.Bridge.RawButtons & (step == Step.Source ? ~ExtraButtonMap.Touchpad : uint.MaxValue), fresh = now & ~baseline; baseline &= now; seen |= fresh; int key = Volatile.Read(ref keySeen); Count();
        if (seen == 0 && key < 0) { if (DateTime.UtcNow >= until) Miss(); return; }
        if (settle == default) settle = DateTime.UtcNow.AddMilliseconds(SettleMs); if (DateTime.UtcNow < settle) return;
        if (step == Step.Source) GotSource(seen, key); else GotTarget(seen, key);
    }

    /// <summary>The button to change was pressed; a key of the keyboard is not one.</summary>
    internal void GotSource(uint pressed, int key)
    {
        Quiet(); if (pressed == 0) { step = Step.Source; Miss("remap.missed.key"); return; }
        source = BitOperations.TrailingZeroCount(pressed); Listen(Step.Target);
    }
    internal void GotTarget(uint pressed, int key)
    {
        for (uint p = pressed; p != 0; p &= p - 1) if (Remap.TargetOf(BitOperations.TrailingZeroCount(p)) is { } t) { Choose(t); return; }
        if (pressed == 0 && new RemapTarget(RemapKind.Key, key) is { Valid: true } k) { Choose(k); return; }
        Listen(Step.Target); warn.Text = Loc.T("remap.ask.badkey");
    }

    void Miss(string? why = null)
    {
        Quiet(); bool first = step != Step.Target; step = Step.Missed; title.Text = Loc.T(why != null ? why + ".title" : "remap.missed"); text.Text = Loc.T(why ?? (first ? "remap.missed.source" : "remap.missed.target")); warn.Text = ""; zone.Visibility = Visibility.Collapsed;
        buttons.Children.Clear(); Add("remap.ask.again", () => { if (first) AskSource(); else Listen(Step.Target); }, true); Add("btn.close", Close);
    }

    void Choose(RemapTarget t) { int b = source; Close(); if (t.Kind == RemapKind.Pad && Remap.TargetOf(b) == t) t = default; Chosen?.Invoke(b, t); }
    public void Close() { if (step == Step.Closed) return; Quiet(); step = Step.Closed; Visibility = Visibility.Collapsed; }
}
