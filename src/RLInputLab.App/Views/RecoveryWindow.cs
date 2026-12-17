using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace RLInputLab;

/// <summary>ProInput Recovery window (start menu entry and Diagnostic page). Opens with a read-only inspection; changes are made only on request.</summary>
internal sealed class RecoveryWindow : Window
{
    readonly StackPanel list = new();
    readonly TextBlock banner = Ui.Label("", 13, true, Ui.Warn), status = Ui.Label("", 12, false, Ui.Muted);
    readonly Button inspect, restore, close, export, quitApp;
    List<RecItem> last = [];
    Mutex? held; bool busy;

    public RecoveryWindow()
    {
        Title = "ProInput Recovery"; Width = 640; Height = 600; MinWidth = 520; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Ui.Bg; Foreground = Ui.Text;
        inspect = Ui.Btn(Loc.T("rec.inspect"), async (_, _) => await InspectAsync());
        restore = Ui.Btn(Loc.T("rec.restore"), async (_, _) => await RestoreAsync(), true);
        export = Ui.Btn(Loc.T("rec.export"), (_, _) => Export());
        close = Ui.Btn(Loc.T("rec.close"), (_, _) => Close());
        quitApp = Ui.Btn(Loc.T("rec.quitapp"), async (_, _) => await QuitMainAppAsync());
        quitApp.Visibility = Visibility.Collapsed;
        Content = new Grid
        {
            Margin = new Thickness(20),
            RowDefinitions = { new() { Height = GridLength.Auto }, new() { Height = new GridLength(1, GridUnitType.Star) }, new() { Height = GridLength.Auto } },
            Children =
            {
                Row0(), Place(Ui.Scroll(list), 1), Place(Ui.Stack(status, new Border { Height = 8 }, Ui.Row(quitApp, inspect, restore, export, close)), 2),
            },
        };
        Closed += (_, _) => { try { held?.ReleaseMutex(); } catch { } };
        Loaded += async (_, _) => { TryHold(); await InspectAsync(); };
    }

    UIElement Row0() => Ui.Stack(Ui.Label("ProInput Recovery", 24, true), Ui.Sub(Loc.T("rec.intro")), new Border { Height = 6 }, banner, new Border { Height = 8 });
    static UIElement Place(UIElement e, int row) { Grid.SetRow(e, row); return e; }

    /// <summary>Recovery must not run while the main program is: it holds the same single-instance lock for as long as it is open.</summary>
    bool TryHold()
    {
        if (held != null) return true;
        var m = new Mutex(false, "RLInputLab.SingleInstance");
        bool got; try { got = m.WaitOne(TimeSpan.FromMilliseconds(200)); } catch (AbandonedMutexException) { got = true; }
        if (got) { held = m; banner.Text = ""; }
        else { m.Dispose(); banner.Text = Loc.T("rec.running"); }
        quitApp.Visibility = got ? Visibility.Collapsed : Visibility.Visible;
        restore.IsEnabled = got;
        return got;
    }

    /// <summary>Asks the running ProInput to quit the normal way (it gives the pad back itself), then waits for it to be gone.</summary>
    async Task QuitMainAppAsync()
    {
        if (busy) return; busy = true; SetBusy(true); quitApp.IsEnabled = false;
        try
        {
            try { if (EventWaitHandle.TryOpenExisting("ProInput.Quit", out var q)) { q.Set(); q.Dispose(); } } catch { }
            for (int i = 0; i < 40 && !TryHold(); i++) await Task.Delay(250);
            status.Text = held != null ? "" : Loc.T("rec.running");
        }
        finally { busy = false; SetBusy(false); quitApp.IsEnabled = true; }
        if (held != null) await InspectAsync();
    }

    async Task InspectAsync()
    {
        if (busy) return; busy = true; SetBusy(true);
        try { TryHold(); Show(await Recovery.InspectAsync()); status.Text = Loc.T("rec.inspected"); }
        catch (Exception e) { Log.Error("Recovery inspect", e); status.Text = e.Message; }
        finally { busy = false; SetBusy(false); }
    }

    async Task RestoreAsync()
    {
        if (busy || !TryHold()) return;
        if (!Ui.Confirm(Loc.T("rec.confirm"))) return;
        busy = true; SetBusy(true);
        try { Show(await Recovery.RestoreAsync()); status.Text = Loc.T("rec.done"); }
        catch (Exception e) { Log.Error("Recovery restore", e); status.Text = e.Message; }
        finally { busy = false; SetBusy(false); }
    }

    void SetBusy(bool b) { inspect.IsEnabled = !b; restore.IsEnabled = !b && held != null; export.IsEnabled = !b; }

    void Show(List<RecItem> items)
    {
        last = items; list.Children.Clear();
        foreach (var i in items)
        {
            var (mark, brush) = i.Status switch { RecStatus.Ok => ("✔", Ui.Ok), RecStatus.Problem => ("✖", Ui.Err), RecStatus.Action => ("●", Ui.Warn), _ => ("•", Ui.Muted) };
            list.Children.Add(Ui.Card(Ui.Stack(Ui.Label(mark + "  " + i.Title, 14, true, brush), Ui.Label(i.Detail, 12, false, Ui.Muted)), 12));
            list.Children.Add(new Border { Height = 8 });
        }
    }

    void Export()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Reports);
            string path = Path.Combine(AppPaths.Reports, $"recovery-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, Recovery.ToReport(last), new System.Text.UTF8Encoding(true));
            status.Text = Loc.T("diag.reportdone", path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception e) { status.Text = e.Message; }
    }
}
