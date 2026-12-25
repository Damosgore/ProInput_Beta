using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace ProInput;

/// <summary>Frequencies: software read/output rates (up to 8000 Hz), live measurements, a source-rate test, the SDL read mode and the HIDUSBF integration.</summary>
internal sealed class RatePanel : Grid
{
    static readonly int[] ReadRates = [250, 500, 1000, 2000, 4000, 8000], OutRates = [0, 125, 250, 500, 1000, 2000, 4000, 8000];
    readonly Session session;
    readonly ComboBox readHz, outHz, mode, prio, perf;
    readonly TextBlock live = Ui.Label("", 13), source = Ui.Label("", 13, true), sdl = Ui.Label("", 12, false, Ui.Muted), testResult = Ui.Label("", 13, true, Ui.Accent), cpu = Ui.Label("", 12, false, Ui.Muted);
    readonly Button test, restart, applyRate; int suggested; readonly StackPanel perfSection;
    readonly TextBlock usbfStatus = Ui.Label("", 13, true), usbfWarn = Ui.Label("", 12, false, Ui.Warn), usbfMsg = Ui.Label("", 12, false, Ui.Warn);
    readonly TextBox folder;
    readonly TextBlock loadNote = Ui.Label("", 12, false, Ui.Warn), autoNote = Ui.Label("", 12, false, Ui.Muted);
    readonly Button outFix;
    readonly Expander? expert;
    bool loading;
    TimeSpan lastCpu; long lastLiveAt, lastStatsAt;
    DispatcherTimer? testTimer;
    // 5 s source-rate test
    Stopwatch? testClock; readonly List<double> samples = [];
    public event Action? Changed;

    public int ReadHz => ReadRates[Math.Max(0, readHz.SelectedIndex)];
    public int OutputHz => OutRates[Math.Max(0, outHz.SelectedIndex)];

    public RatePanel(Session s)
    {
        session = s;
        readHz = Ui.Combo([.. ReadRates.Select(r => r + " Hz")]);
        outHz = Ui.Combo([Loc.T("tune.outauto"), .. OutRates.Skip(1).Select(r => r + " Hz")]);
        System.Windows.Automation.AutomationProperties.SetName(readHz, Loc.T("rate.read")); System.Windows.Automation.AutomationProperties.SetName(outHz, Loc.T("rate.out"));
        readHz.SelectionChanged += (_, _) => { RefreshLoadNote(); if (!loading) Changed?.Invoke(); };
        outHz.SelectionChanged += (_, _) => { RefreshLoadNote(); if (!loading) Changed?.Invoke(); };

        test = Ui.Btn(Loc.T("rate.test"), (_, _) => StartTest());
        applyRate = Ui.Btn("", (_, _) =>
        {
            int i = Array.IndexOf(ReadRates, suggested); if (i < 0) return;
            readHz.SelectedIndex = i; applyRate!.Visibility = System.Windows.Visibility.Collapsed;   // SelectionChanged saves it like a manual choice
        });
        applyRate.Visibility = System.Windows.Visibility.Collapsed;
        outFix = Ui.Btn(Loc.T("rate.out2000"), (_, _) => { int i = Array.IndexOf(OutRates, 2000); if (i >= 0) outHz.SelectedIndex = i; });   // saved like a manual choice
        mode = Ui.Combo(Loc.T("rate.mode.auto"), Loc.T("rate.mode.hid"), Loc.T("rate.mode.raw"));
        string[] codes = ["auto", "hid", "raw"];
        mode.SelectedIndex = Math.Max(0, Array.IndexOf(codes, s.Settings.SourceMode));
        restart = Ui.Btn(Loc.T("rate.restart"), (_, _) => { if (Admin.Relaunch()) Application.Current.Shutdown(); });
        restart.Visibility = System.Windows.Visibility.Collapsed;
        mode.SelectionChanged += (_, _) =>
        {
            string code = codes[Math.Max(0, mode.SelectedIndex)];
            if (code == session.Settings.SourceMode) return;
            session.SaveSettings(x => x with { SourceMode = code });
            restart.Visibility = System.Windows.Visibility.Visible;
        };

        prio = Ui.Combo(Loc.T("rate.prio.max"), Loc.T("rate.prio.high"), Loc.T("rate.prio.normal"));
        prio.SelectedIndex = Math.Clamp(s.Settings.InputPriority, 0, 2);
        prio.SelectionChanged += (_, _) => { int v = Math.Max(0, prio.SelectedIndex); if (v != session.Settings.InputPriority) session.SaveSettings(x => x with { InputPriority = v }); };

        perf = Ui.Combo(Loc.T("rate.perf.bal"), Loc.T("rate.perf.perf"), Loc.T("rate.perf.exp"));
        perf.SelectedIndex = LoopMode.Clamp(s.Settings.PerfMode);
        perf.SelectionChanged += (_, _) => { int v = Math.Max(0, perf.SelectedIndex); if (v != session.Settings.PerfMode) session.SaveSettings(x => x with { PerfMode = v }); };
        var pumpCheck = Ui.Check(Loc.T("rate.pump"), s.Settings.SdlPumpThread, v => session.SaveSettings(x => x with { SdlPumpThread = v }), Loc.T("rate.pump.hint"));
        var coreCheck = Ui.Check(Loc.T("rate.core"), s.Settings.PreferredCore, v => session.SaveSettings(x => x with { PreferredCore = v }), Loc.T("rate.core.hint"));
        var btnImmediate = Ui.Check(Loc.T("rate.btnnow"), s.Settings.ButtonsImmediate, v => session.SaveSettings(x => x with { ButtonsImmediate = v }), Loc.T("rate.btnnow.hint"));

        folder = new TextBox { Text = s.Settings.HidUsbfPath, MinWidth = 320, Padding = new Thickness(6), Margin = new Thickness(0, 0, 8, 0) };
        folder.LostFocus += (_, _) => session.SaveSettings(x => x with { HidUsbfPath = folder.Text.Trim() });
        var browse = Ui.Btn(Loc.T("usbf.browse"), (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog();
            if (dlg.ShowDialog() == true) { folder.Text = dlg.FolderName; session.SaveSettings(x => x with { HidUsbfPath = dlg.FolderName }); }
        });
        var launch = Ui.Btn(Loc.T("usbf.launch"), (_, _) =>
        {
            session.SaveSettings(x => x with { HidUsbfPath = folder.Text.Trim() });
            var exe = HidUsbf.FindSetup(folder.Text.Trim());
            if (exe == null) { usbfMsg.Text = Loc.T("usbf.nosetup"); return; }
            usbfMsg.Text = ""; HidUsbf.Launch(exe);
        }, true);
        var page = Ui.Btn(Loc.T("usbf.page"), (_, _) => HidUsbf.OpenOfficialPage());

        var rates = Ui.Row(Ui.Stack(Ui.Label(Loc.T("rate.read"), 13, false, Ui.Muted), readHz), new Border { Width = 16 },
                           Ui.Stack(Ui.Label(Loc.T("rate.out"), 13, false, Ui.Muted), outHz));

        var usbf = Ui.Stack(Ui.H2("usbf.title"), Ui.Label(Loc.T("usbf.desc"), 12, false, Ui.Muted), new Border { Height = 6 },
            usbfStatus, usbfWarn, new Border { Height = 4 },
            Ui.Label(Loc.T("usbf.folder"), 12, false, Ui.Muted), Ui.Row(folder, browse), new Border { Height = 4 },
            Ui.Row(launch, page), usbfMsg, new Border { Height = 4 },
            Ui.Label(Loc.T("usbf.steps"), 12, false, Ui.Muted), Ui.Label(Loc.T("usbf.xinputnote"), 12, false, Ui.Muted));

        // Expert options (advanced mode only, folded by default): everything that trades CPU, latency or risk for rate
        perfSection = Ui.Stack(Ui.Label(Loc.T("rate.perfsection.hint"), 12, false, Ui.Warn), new Border { Height = 6 },
            btnImmediate, new Border { Height = 10 },
            coreCheck, new Border { Height = 10 },
            pumpCheck, new Border { Height = 10 },
            Ui.Label(Loc.T("rate.perf"), 13, true, Ui.Muted), perf, Ui.Label(Loc.T("rate.perf.hint"), 12, false, Ui.Muted), new Border { Height = 10 },
            Ui.Label(Loc.T("rate.prio"), 13, true, Ui.Muted), prio, Ui.Label(Loc.T("rate.prio.hint"), 12, false, Ui.Muted), new Border { Height = 10 },
            Ui.Label(Loc.T("rate.mode"), 13, true, Ui.Muted), mode, Ui.Label(Loc.T("rate.mode.hint"), 12, false, Ui.Muted), restart,
            new Border { Height = 12, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 12) }, usbf);
        expert = new Expander { Header = Loc.T("rate.expert"), IsExpanded = false, Content = perfSection, Margin = new Thickness(0, 12, 0, 0) };
        expert.Visibility = s.Settings.AdvancedMode ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        // order: first measure the pad and take the rate it suggests, then the rates themselves, then the live numbers, then the expert options
        Children.Add(Ui.Card(Ui.Stack(Ui.H2("rate.title"),
            Ui.Mark(Ui.Row(test, applyRate), "tune.rate"), testResult, Ui.Label(Loc.T("rate.test.hint"), 12, false, Ui.Muted), new Border { Height = 12 },
            rates, Ui.Label(Loc.T("tune.rates.hint"), 12, false, Ui.Muted), loadNote, outFix, autoNote, new Border { Height = 8 },
            Ui.Label(Loc.T("rate.live"), 13, true, Ui.Muted), live, source, sdl, cpu,
            expert)));
        RefreshUsbf(); RefreshLoadNote();
    }

    /// <summary>From 4000 Hz up the loop cannot sleep between two reads (Windows cannot wait so little), so it keeps a core busy; with automatic output every
    /// distinct state also goes to the virtual pad's driver. Said where the rates are chosen.</summary>
    void RefreshLoadNote()
    {
        int r = ReadRates[Math.Max(0, readHz.SelectedIndex)], o = OutRates[Math.Max(0, outHz.SelectedIndex)];
        string text = r >= 4000 ? Loc.T("rate.load.read", r) : "";
        if (o > OutputPolicy.AutoCapHz) text += (text.Length > 0 ? "\n" : "") + Loc.T("rate.load.out", o);
        loadNote.Text = text; loadNote.Visibility = text.Length == 0 ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        outFix.Visibility = o > OutputPolicy.AutoCapHz ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        autoNote.Text = o == 0 && OutputPolicy.AutoCap(r) > 0 ? Loc.T("rate.load.autocap") : "";
        autoNote.Visibility = autoNote.Text.Length == 0 ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    }

    /// <summary>Simple mode hides the whole Performance section; nothing in it is reset, the settings keep their values.</summary>
    public void SetAdvanced(bool on) { if (expert != null) expert.Visibility = on ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed; }

    public void Set(int read, int output)
    {
        loading = true;
        try { readHz.SelectedIndex = Math.Max(0, Array.IndexOf(ReadRates, read)); outHz.SelectedIndex = Math.Max(0, Array.IndexOf(OutRates, output)); }
        finally { loading = false; }
    }

    void RefreshUsbf()
    {
        bool inst = HidUsbf.DriverInstalled();
        usbfStatus.Text = (inst ? "✔ " : "• ") + Loc.T(inst ? "usbf.installed" : "usbf.notinstalled");
        usbfStatus.Foreground = inst ? Ui.Ok : Ui.Muted;
        usbfWarn.Text = HidUsbf.MemoryIntegrityOn() ? "⚠ " + Loc.T("usbf.memint") : "";
    }

    void StartTest()
    {
        if (!session.Bridge.Snapshot.Connected || testClock != null) return;
        samples.Clear(); testResult.Text = ""; applyRate.Visibility = System.Windows.Visibility.Collapsed;
        session.Bridge.BeginReadOverride(16000, 8);      // oversample to count every distinct report; separate from the profile, never saved, expires by itself
        testClock = Stopwatch.StartNew(); test.IsEnabled = false;
        testTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };   // owned by the panel: the test ends even if the user leaves the tab
        testTimer.Tick += (_, _) => TestStep();
        testTimer.Start();
    }

    void TestStep()
    {
        if (testClock == null) return;
        var s = session.Bridge.Snapshot; double t = testClock.Elapsed.TotalSeconds;
        if (!s.Connected) { FinishTest(); return; }
        if (t > 1.3) samples.Add(s.Changes);             // one sample per second: the first window still holds pre-test numbers
        testResult.Text = Loc.T("rate.testing", $"{Math.Max(0, 5 - t):0}");
        if (t >= 6.3) FinishTest();
    }

    void FinishTest()
    {
        testTimer?.Stop(); testTimer = null;
        session.Bridge.EndReadOverride(); testClock = null; test.IsEnabled = true;
        if (samples.Count == 0) { testResult.Text = ""; return; }
        testResult.Text = Loc.T("rate.result", $"{samples.Max():0}", $"{samples.Average():0}");
        // the peak is what the pad can send while it is moved: the read rate that covers it is the cheapest one that loses nothing
        if (ReadRate.Recommend(samples.Max()) is int hz && hz != ReadHz)
        {
            suggested = hz; applyRate.Content = Loc.T("rate.apply", hz); applyRate.Visibility = System.Windows.Visibility.Visible;
        }
    }

    public void Tick(Snapshot s)
    {
        long nowT = Stopwatch.GetTimestamp();
        if (nowT - lastLiveAt >= Stopwatch.Frequency / 4)            // the numbers are per-second averages: no need to redraw them at 30 Hz
        {
            lastLiveAt = nowT;
            live.Text = $"{Loc.T("rate.loop")} {s.Reads:0} Hz   ·   {Loc.T("rate.src")} {s.Changes:0} Hz   ·   {Loc.T("rate.send")} {s.Submits:0} Hz";
            var path = session.Bridge.Current?.Path ?? "";
            bool xin = path.StartsWith("XInput", StringComparison.OrdinalIgnoreCase);
            source.Text = s.Connected ? Loc.T("rate.source", Loc.T(xin ? "rate.src.xinput" : "rate.src.hid")) : "";
            source.Foreground = xin ? Ui.Warn : Ui.Ok;
        }
        if (nowT - lastStatsAt >= Stopwatch.Frequency)              // detailed statistics once a second, on a bounded recent window (8192 samples)
        {
            long prev = lastStatsAt; lastStatsAt = nowT;
            var u = Stats.Summarize(session.Bridge.UpdateUs.SnapshotLast(8192));
            sdl.Text = u.Count == 0 ? Loc.T("rate.alloc", $"{session.Bridge.AllocBytesPerSec:N0}") : Loc.T("rate.sdl", $"{u.Median:0}", $"{u.Max:0}", $"{session.Bridge.AllocBytesPerSec:N0}");
            try
            {
                using var proc = Process.GetCurrentProcess();       // disposed: one handle per second would otherwise leak
                var total = proc.TotalProcessorTime;
                if (prev != 0) cpu.Text = Loc.T("rate.cpu", $"{(total - lastCpu).TotalSeconds / ((nowT - prev) / (double)Stopwatch.Frequency) * 100:0}");
                lastCpu = total;
            }
            catch { }
        }
    }
}
