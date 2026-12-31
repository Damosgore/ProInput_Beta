using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;
namespace ProInput;

/// <summary>The guided tour of one page: the window is dimmed except for the element being explained, with a bubble beside it. "Next" and "Back" walk through, "Skip" or Escape leaves.
/// While it is open the page under it cannot be clicked, but goes on living (the stick graph follows the controller).</summary>
internal sealed class TourOverlay : Canvas
{
    readonly FrameworkElement root; readonly string page; readonly Action<bool> closed; readonly List<TourStep> steps = [];
    readonly Path shade = new() { Fill = new SolidColorBrush(Color.FromArgb(175, 0, 0, 0)) };
    readonly Border ring = new() { BorderBrush = Ui.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8) }, bubble;
    readonly TextBlock title = Ui.Label("", 17, true), text = Ui.Label("", 14), count = Ui.Label("", 12, false, Ui.Muted);
    readonly Button back, next, skip;
    readonly DispatcherTimer follow = new() { Interval = TimeSpan.FromMilliseconds(250) };
    int index; readonly IReadOnlyList<TourStep> all; readonly bool news; FrameworkElement? target; Rect? hole; bool done; readonly HashSet<ScrollViewer> scrolled = [];

    /// <param name="content">What the marked elements are looked for in: the whole window's content.</param>
    /// <param name="onClosed">True when the tour was followed to its end, false when it was skipped.</param>
    /// <param name="wanted">The bubbles to show, all those of the page when it is null; otherwise they are said to be new.</param>
    public TourOverlay(FrameworkElement content, string pageKey, Action<bool> onClosed, IReadOnlyList<TourStep>? wanted = null)
    {
        root = content; page = pageKey; closed = onClosed; all = wanted ?? Tours.All[pageKey]; news = wanted != null; Background = Brushes.Transparent; ClipToBounds = true;      // transparent, not empty: it takes the clicks
        back = Ui.Btn(Loc.T("tour.back"), (_, _) => Go(-1)); next = Ui.Btn(Loc.T("tour.next"), (_, _) => Go(1), true, 100); skip = Ui.Btn(Loc.T("tour.skip"), (_, _) => Close(false));
        next.Margin = new Thickness(0);
        var right = Ui.Row(back, next); var foot = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(skip, Dock.Left); DockPanel.SetDock(right, Dock.Right); foot.Children.Add(skip); foot.Children.Add(right);
        bubble = Ui.Card(Ui.Stack(count, title, new Border { Height = 6 }, text, new Border { Height = 14 }, foot), 18);
        bubble.Margin = new Thickness(0); bubble.BorderBrush = Ui.Accent; bubble.BorderThickness = new Thickness(2); bubble.Background = Ui.Panel2;
        KeyboardNavigation.SetTabNavigation(bubble, KeyboardNavigationMode.Cycle); KeyboardNavigation.SetControlTabNavigation(bubble, KeyboardNavigationMode.Cycle);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(text, System.Windows.Automation.AutomationLiveSetting.Assertive);
        ring.IsHitTestVisible = shade.IsHitTestVisible = false;
        Children.Add(shade); Children.Add(ring); Children.Add(bubble);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close(false); else if (e.Key == Key.Right) Go(1); else if (e.Key == Key.Left) Go(-1); else return;
            e.Handled = true;
        };
        SizeChanged += (_, _) => Place(); follow.Tick += (_, _) => { if (Where() != hole) Place(); };
        Loaded += (_, _) => Start(); Unloaded += (_, _) => follow.Stop();
    }

    void Start()
    {
        if (done || steps.Count > 0) return;
        root.UpdateLayout();
        // settings of the advanced mode are only explained when they are shown
        steps.AddRange(Shown(root, all)); if (steps.Count == 0) { Close(true); return; }
        follow.Start(); Show();
    }
    /// <summary>Those of these bubbles that have something to point at now.</summary>
    public static IEnumerable<TourStep> Shown(FrameworkElement content, IEnumerable<TourStep> of) => of.Where(s => !s.Optional || Find(content, s.Targets[0]) != null);

    public int Count => steps.Count;
    public TourStep Current => steps[index];
    /// <summary>Element pointed at, bubble and hole in the coordinates of the window's content (for the automatic check of the interface).</summary>
    public (FrameworkElement? Target, Rect? Hole, Rect Bubble) Layout => (target, hole, new Rect(GetLeft(bubble), GetTop(bubble), bubble.Width, bubble.DesiredSize.Height));

    public void Go(int by)
    {
        if (steps.Count == 0 || done) return;
        int to = index + by; if (to < 0) return;
        if (to >= steps.Count) { Close(true); return; }
        index = to; Show();
    }

    public void Close(bool finished)
    {
        if (done) return;
        done = true; follow.Stop(); foreach (var s in scrolled) s.ScrollToTop();
        closed(finished);
    }

    void Show()
    {
        var s = Current;
        title.Text = Loc.T(Tours.Key(page, s.Id, "title")); text.Text = Colored(Loc.T(Tours.Key(page, s.Id, "text"))); count.Text = (news ? Loc.T("tour.new") + "  ·  " : "") + Loc.T("tour.count", index + 1, steps.Count);
        back.Visibility = index > 0 ? Visibility.Visible : Visibility.Collapsed; next.Content = Loc.T(index == steps.Count - 1 ? "tour.done" : "tour.next");
        System.Windows.Automation.AutomationProperties.SetName(next, (string)next.Content); System.Windows.Automation.AutomationProperties.SetHelpText(next, title.Text + ". " + text.Text);
        target = s.Targets.Select(t => Find(root, t)).FirstOrDefault(e => e != null);
        Place(true); next.Focus();
        UIElementAutomationPeer.FromElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Texts that name a colour follow the palette: {0} to {3} are the zones of the graph, {4} the colour of "all is well".</summary>
    static string Colored(string t)
    {
        if (!t.Contains('{')) return t;
        var names = Ui.Colors.Names.Select(n => Loc.T(n)).ToArray();
        if (Loc.Instance.Language == "fr") names[4] = names[4].ToLowerInvariant();      // in the middle of a sentence in French, at its start in English
        return string.Format(t, names);
    }

    /// <summary>The element with this mark that is really on screen (several may have the same one: the left stick comes first).</summary>
    static FrameworkElement? Find(DependencyObject from, string mark)
    {
        if (from is FrameworkElement { IsVisible: true, ActualWidth: > 1, ActualHeight: > 1 } f && f.Uid == mark) return f;
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(from); i < n; i++) if (Find(VisualTreeHelper.GetChild(from, i), mark) is { } found) return found;
        return null;
    }

    static ScrollViewer? Scroller(DependencyObject e)
    {
        for (var p = VisualTreeHelper.GetParent(e); p != null; p = VisualTreeHelper.GetParent(p)) if (p is ScrollViewer { ScrollableHeight: > 0 } s) return s;
        return null;
    }

    Rect Bounds(FrameworkElement e) => e.TransformToVisual(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    /// <summary>The visible part of the target, with a small margin; null when there is nothing to point at.</summary>
    Rect? Where()
    {
        if (target is not { IsVisible: true } || PresentationSource.FromVisual(target) == null) return null;
        var r = Bounds(target); r.Inflate(6, 6);
        if (Scroller(target) is { } s) r.Intersect(Bounds(s));
        r.Intersect(new Rect(2, 2, Math.Max(0, ActualWidth - 4), Math.Max(0, ActualHeight - 4)));
        return r.IsEmpty || r.Width < 2 || r.Height < 2 ? null : r;
    }

    void Place(bool scroll = false)
    {
        if (steps.Count == 0 || done || ActualWidth < 10 || ActualHeight < 10) return;
        bubble.Width = Math.Min(430, ActualWidth - 2 * TourLayout.Edge); bubble.UpdateLayout();      // a new text only counts in the height once the layout has run
        bubble.Measure(new Size(bubble.Width, double.PositiveInfinity));
        if (scroll && target != null && Scroller(target) is { } s) Reveal(target, s, bubble.DesiredSize.Height);
        hole = Where();
        (double, double, double, double)? t = hole is { } h ? (h.Left, h.Top, h.Right, h.Bottom) : null;
        var (x, y, _) = TourLayout.Place(ActualWidth, ActualHeight, t, bubble.Width, bubble.DesiredSize.Height);
        SetLeft(bubble, x); SetTop(bubble, y);
        Geometry all = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
        shade.Data = hole is { } r ? new CombinedGeometry(GeometryCombineMode.Exclude, all, new RectangleGeometry(r, 8, 8)) : all;
        ring.Visibility = hole != null ? Visibility.Visible : Visibility.Collapsed;
        if (hole is { } k) { SetLeft(ring, k.Left); SetTop(ring, k.Top); ring.Width = k.Width; ring.Height = k.Height; }
    }

    /// <summary>Scrolls the page only when the element, or the room for the bubble, is missing: the element then goes to the top, the bubble under it.</summary>
    void Reveal(FrameworkElement e, ScrollViewer s, double bubbleHeight)
    {
        var view = Bounds(s); var r = Bounds(e); r.Inflate(6, 6);
        bool whole = r.Top >= view.Top - 1 && r.Bottom <= view.Bottom + 1;
        if (whole && !TourLayout.Place(ActualWidth, ActualHeight, (r.Left, r.Top, r.Right, r.Bottom), bubble.Width, bubbleHeight).Covers) return;
        scrolled.Add(s); s.ScrollToVerticalOffset(s.VerticalOffset + r.Top - view.Top - 4); s.UpdateLayout();
    }
}
