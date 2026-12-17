using System.Text;
using System.Windows;
using System.Windows.Controls;
namespace RLInputLab;

/// <summary>Shows the report exactly as it would be saved, before anything is written. Anonymised by default; "detailed" keeps hardware instance ids, and the
/// profile is added only when asked. Saving writes a local file; nothing is ever sent anywhere by the program.</summary>
internal sealed class ReportPreviewWindow : Window
{
    readonly Func<bool, bool, string> build;
    readonly TextBox preview = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12, Background = Ui.Panel2, Foreground = Ui.Text };
    readonly CheckBox detailed, profile;
    public string? SavedPath { get; private set; }

    public ReportPreviewWindow(Func<bool, bool, string> builder)
    {
        build = builder;
        Title = Loc.T("rep.title"); Width = 820; Height = 620; MinWidth = 520; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Bg; Foreground = Ui.Text;
        detailed = Ui.Check(Loc.T("rep.detailed"), false, _ => Refresh(), Loc.T("rep.detailed.hint"));
        profile = Ui.Check(Loc.T("rep.profile"), false, _ => Refresh(), Loc.T("rep.profile.hint"));
        System.Windows.Automation.AutomationProperties.SetName(preview, Loc.T("rep.title"));
        var save = Ui.Btn(Loc.T("btn.save"), (_, _) => Save(), true);
        var copy = Ui.Btn(Loc.T("rep.copy"), (_, _) => { try { Clipboard.SetText(preview.Text); } catch (Exception e) { Ui.Error(e.Message); } });
        var cancel = Ui.Btn(Loc.T("wiz.cancel"), (_, _) => { DialogResult = false; });
        var buttons = Ui.Row(copy, save, cancel); buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var root = new DockPanel { Margin = new Thickness(16) };
        var top = Ui.Stack(Ui.Label(Loc.T("rep.intro"), 13, false, Ui.Muted), detailed, profile, new Border { Height = 6 }); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        DockPanel.SetDock(buttons, Dock.Bottom); buttons.Margin = new Thickness(0, 8, 0, 0); root.Children.Add(buttons);
        root.Children.Add(preview);
        Content = root;
        Loaded += (_, _) => Refresh();
    }

    void Refresh()
    {
        try { preview.Text = build(detailed.IsChecked == true, profile.IsChecked == true); }
        catch (Exception e) { preview.Text = e.Message; }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Reports);
            string path = Path.Combine(AppPaths.Reports, $"report-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, preview.Text, new UTF8Encoding(true));      // exactly what is on screen
            SavedPath = path; DialogResult = true;
        }
        catch (Exception e) { Ui.Error(e.Message); }
    }
}
