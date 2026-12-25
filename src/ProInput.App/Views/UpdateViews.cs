using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>What the update views share: they follow the updater only while they are on screen, since the pages are rebuilt when the language or the colours change.</summary>
internal static class UpdateView
{
    public static void Follow(FrameworkElement view, Updater updater, Action refresh)
    {
        view.Loaded += (_, _) => { updater.Changed -= refresh; updater.Changed += refresh; refresh(); };
        view.Unloaded += (_, _) => updater.Changed -= refresh;
        refresh();
    }

    public static ProgressBar Bar() => new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 4) };

    /// <summary>What is going on, in words.</summary>
    public static string Text(Updater u) => u.Step switch
    {
        UpdateStep.Checking => Loc.T("upd.checking"),
        UpdateStep.UpToDate => Loc.T("upd.uptodate", u.CheckedAt.ToString("t")),
        UpdateStep.CheckFailed => "▲ " + Loc.T("upd.checkfail", u.Error),
        UpdateStep.Available when u.Info is { } i => "● " + Loc.T("upd.available", i.Version, AppPaths.Version),
        UpdateStep.Downloading when u.Info is { } i => Loc.T("upd.downloading", i.Version, (int)(u.Progress * 100)),
        UpdateStep.Verifying => Loc.T("upd.verifying"),
        UpdateStep.Installing when u.Info is { } i => Loc.T("upd.installing", i.Version),
        UpdateStep.Failed => "▲ " + Loc.T("upd.fail", u.Error),
        _ => "",
    };
    public static System.Windows.Media.Brush Color(Updater u) => u.Step switch { UpdateStep.UpToDate => Ui.Ok, UpdateStep.CheckFailed or UpdateStep.Failed => Ui.Warn, UpdateStep.Available => Ui.Accent, _ => Ui.Text };
    public static Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>The bar under the header that announces a new version, then shows the download.</summary>
internal sealed class UpdateBanner : Border
{
    public UpdateBanner(Updater u, Action install)
    {
        Background = Ui.AccentDark; BorderBrush = Ui.Accent; BorderThickness = new Thickness(0, 0, 0, 1); Padding = new Thickness(16, 10, 16, 10);
        var text = Ui.Label("", 14, true); var bar = UpdateView.Bar();
        System.Windows.Automation.AutomationProperties.SetLiveSetting(text, System.Windows.Automation.AutomationLiveSetting.Polite);
        bool can = UpdateFeed.CanInstallOver(AppPaths.Version);
        var go = Ui.Btn(Loc.T("upd.install"), (_, _) => install(), true); var open = Ui.Btn(Loc.T("upd.open"), (_, _) => Updater.OpenPage(can ? u.Info?.Page ?? UpdateFeed.Releases : UpdateFeed.Releases), !can);
        var news = Ui.Btn(Loc.T("upd.news"), (_, _) => Updater.OpenPage(u.Info?.Page ?? UpdateFeed.Releases));
        var later = Ui.Btn(Loc.T("upd.later"), (_, _) => { u.Postponed = true; Visibility = Visibility.Collapsed; });
        var cancel = Ui.Btn(Loc.T("btn.cancel"), (_, _) => u.Cancel());
        var buttons = Ui.Row(go, open, news, later, cancel); buttons.Margin = new Thickness(0, 8, 0, 0);
        Child = Ui.Stack(text, bar, buttons);
        UpdateView.Follow(this, u, () =>
        {
            Visibility = UpdateView.If(u.Working || !u.Postponed && u.Step is UpdateStep.Available or UpdateStep.Failed);
            text.Text = UpdateView.Text(u); bar.Value = u.Progress; bar.Visibility = cancel.Visibility = UpdateView.If(u.Step == UpdateStep.Downloading);
            buttons.Visibility = UpdateView.If(u.Step is UpdateStep.Available or UpdateStep.Failed or UpdateStep.Downloading);
            go.Visibility = UpdateView.If(can && !u.Working); open.Visibility = UpdateView.If(!u.Working && (!can || u.Step == UpdateStep.Failed)); news.Visibility = later.Visibility = UpdateView.If(!u.Working);
        });
    }
}

/// <summary>The "Updates" part of the settings.</summary>
internal static class UpdateCard
{
    public static Border Make(Session s, Updater u, Action install)
    {
        bool can = UpdateFeed.CanInstallOver(AppPaths.Version);
        var status = Ui.HideEmpty(Ui.Label("", 13)); var bar = UpdateView.Bar();
        var check = Ui.Btn(Loc.T("upd.check"), async (_, _) => { u.Postponed = false; await u.CheckAsync(false); });
        var go = Ui.Btn(Loc.T("upd.install"), (_, _) => install(), true); var open = Ui.Btn(Loc.T("upd.open"), (_, _) => Updater.OpenPage(can ? u.Info?.Page ?? UpdateFeed.Releases : UpdateFeed.Releases)); var cancel = Ui.Btn(Loc.T("btn.cancel"), (_, _) => u.Cancel());
        var body = Ui.Stack(Ui.H2("upd.title"), Ui.Label(Loc.T("upd.current", AppPaths.Version), 13, false, Ui.Muted),
            Ui.Check(Loc.T("upd.auto"), s.Settings.Updates.Check, v => s.SaveSettings(x => x with { Updates = x.Updates with { Check = v } }), Loc.T("upd.auto.hint")));
        if (!can) body.Children.Add(Ui.Label(Loc.T("upd.special", AppPaths.Version), 12, false, Ui.Warn));
        foreach (var e in new UIElement[] { new Border { Height = 8 }, status, bar, new Border { Height = 4 }, Ui.Row(go, check, open, cancel) }) body.Children.Add(e);
        var card = Ui.Card(body);
        UpdateView.Follow(card, u, () =>
        {
            status.Text = UpdateView.Text(u); status.Foreground = UpdateView.Color(u); bar.Value = u.Progress; bar.Visibility = cancel.Visibility = UpdateView.If(u.Step == UpdateStep.Downloading);
            go.Visibility = UpdateView.If(can && u.Info != null && !u.Working); check.Visibility = UpdateView.If(!u.Working); check.IsEnabled = u.Step != UpdateStep.Checking;
            open.Visibility = UpdateView.If(!u.Working && (u.Step is UpdateStep.Failed or UpdateStep.CheckFailed || u.Info != null && !can));
        });
        return card;
    }
}
