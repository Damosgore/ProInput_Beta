using System.Threading;
using System.Windows;
namespace ProInput;

public partial class App : Application
{
    Mutex? single;
    Session? session;
    AutoReporter? autoReporter;
    EventWaitHandle? showSignal, quitSignal; bool background; MainWindow? mainWin;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e); Ui.UseAccent(Resources);
        if (e.Args.Any(a => string.Equals(a, "--quit", StringComparison.OrdinalIgnoreCase)))
        {   // used by the installer and uninstaller: ask the running copy to exit cleanly (pad released, settings saved), then leave
            try { if (EventWaitHandle.TryOpenExisting("ProInput.Quit", out var q)) { q.Set(); q.Dispose(); } } catch { }
            Shutdown(); return;
        }
        if (e.Args.Length == 5 && e.Args[0] == LatencyObserver.Arg)
        {   // second process of the latency test: no window, no settings, no log
            SystemTuning.Begin();      // no power throttling: it has no window
            var th = new Thread(() => { try { LatencyObserver.Run(e.Args); } catch { } finally { Environment.Exit(0); } }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "ProInput latency observer" };
            th.Start(); return;
        }
#if UICHECK
        if (e.Args.Length == 2 && e.Args[0] == "--ui-check") { UiCheck.Run(e.Args[1]); return; }      // only in the copy built by the tests
        if (e.Args.Length == 2 && e.Args[0] == "--ghost-check") { GhostCheck.Run(Path.GetFullPath(e.Args[1])); return; }
        if (e.Args.Length > 1 && e.Args[0] == "--ghost-make") { _ = Task.Run(() => { try { GhostCheck.Make(e.Args[1..]); } catch (Exception x) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "proinput-ghosts-error.txt"), x.ToString()); Environment.Exit(9); } }); return; }
#endif
        background = e.Args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        AppPaths.EnsureAll(); Log.Init(AppPaths.Logs);
        DispatcherUnhandledException += (_, a) => { Log.Error("Unhandled UI exception", a.Exception); a.Handled = true; Ui.Error(a.Exception.Message + "\n\n" + Loc.T("diag.log") + ": " + AppPaths.Logs); };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Fatal", a.ExceptionObject as Exception);

        // the mouse wheel must scroll the page, not change a closed drop-down by accident
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ComboBox), UIElement.PreviewMouseWheelEvent, new System.Windows.Input.MouseWheelEventHandler(OnComboWheel));

        var settings = AppSettings.Load();
        Loc.Instance.Language = settings.Language == "" ? Loc.DetectSystemLanguage() : settings.Language;
        Ui.UsePalette(Palettes.Parse(settings.Display.Palette)); Ui.UseTextSize(settings.Display.TextSize);

        if (e.Args.Any(a => string.Equals(a, "--recovery", StringComparison.OrdinalIgnoreCase)))
        {   // ProInput Recovery: its own small window, no input engine, no session
            var rw = new RecoveryWindow(); MainWindow = rw; rw.Show(); return;
        }

        single = new Mutex(false, AppPaths.SingleInstanceName);
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "ProInput.ShowWindow");
        bool first;
        try { first = single.WaitOne(TimeSpan.FromMilliseconds(300)); }
        catch (AbandonedMutexException) { first = true; }
        if (!first)
        {   // already running (probably in the notification area): bring it to the front; when it is just restarting, take over after it exits
            if (!background) showSignal.Set();
            try { first = single.WaitOne(TimeSpan.FromSeconds(4)); } catch (AbandonedMutexException) { first = true; }
            if (!first) { Shutdown(); return; }
        }

        if (!Admin.IsElevated()) { Log.Warn("Not elevated; manifest should have requested it."); }

        SystemTuning.Begin();
        session = new Session(settings);
        autoReporter = new AutoReporter(session);
        Log.Info($"ProInput {AppPaths.Version} starting, elevated={Admin.IsElevated()}, lang={Loc.Instance.Language}, args=[{string.Join(" ", e.Args)}], exe={Environment.ProcessPath}");
        if (settings.StartWithWindows) _ = RepairStartupTaskAsync();
        if (e.Args.Any(a => string.Equals(a, global::ProInput.Startup.ResumeArg, StringComparison.OrdinalIgnoreCase))) _ = ForgetResumeAsync();

        // crash recovery: a journal, an ownership file or a power backup means a previous run did not finish cleaning up
        try { await session.RecoverFromCrashAsync(); }
        catch (Exception ex) { Log.Error("Crash recovery failed", ex); }

        var win = new MainWindow(session);
        MainWindow = win; mainWin = win;
        ThreadPool.RegisterWaitForSingleObject(showSignal!, (_, _) => Dispatcher.BeginInvoke(() => mainWin?.ShowFromTray()), null, -1, false);
        quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "ProInput.Quit");
        ThreadPool.RegisterWaitForSingleObject(quitSignal, (_, _) => Dispatcher.BeginInvoke(() => { Log.Info("Quit requested by --quit (installer)"); mainWin?.RequestQuit(); }), null, -1, false);
        SessionEnding += (_, _) =>
        {
            try { session.FlushCurrent(); } catch (Exception e) { Log.Handled("Saving the profile at Windows shutdown", e); }
            // Windows gives a program a few seconds here, and nothing afterwards: a virtual pad still there when the PC stops comes back with it, without an owner
            try { if (session.Bridge.Snapshot.Virtual) Log.Info("Windows is closing; virtual pad removed: " + session.Bridge.StopVirtual().Wait(4000)); Log.Flush(); } catch (Exception e) { Log.Handled("Removing the virtual pad at Windows shutdown", e); }
            win.RequestQuit();
        };
        if (!background || !settings.CloseToTray) win.Show();
        _ = win.InitAsync();
    }

    /// <summary>Keeps the logon task in step with the setting (e.g. the program folder was moved, or the task was deleted).</summary>
    static async Task RepairStartupTaskAsync()
    {
        try { await global::ProInput.Startup.SetAsync(true); Log.Info("Startup task refreshed"); }
        catch (Exception ex) { Log.Warn("Startup task refresh failed: " + ex.Message); }
    }

    /// <summary>Started once after the restart of the first installation: the task has done its job.</summary>
    static async Task ForgetResumeAsync() { try { await global::ProInput.Startup.ResumeOnceAsync(false); } catch (Exception ex) { Log.Handled("Removing the one-time start", ex); } }

    static void OnComboWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox cb || cb.IsDropDownOpen || e.Handled) return;
        e.Handled = true;                                   // swallow it for the combo...
        if (System.Windows.Media.VisualTreeHelper.GetParent(cb) is UIElement parent)    // ...but let the page scroll
            parent.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = cb });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        autoReporter?.Dispose();
        SystemTuning.End(); Log.Flush();
        try { single?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
