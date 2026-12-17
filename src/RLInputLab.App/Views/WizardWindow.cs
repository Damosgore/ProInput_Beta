using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace RLInputLab;

/// <summary>First-launch assistant: components → source pad (with a movement test) → profile → activation (with the real progress) → live test.
/// It can be cancelled at any step (except while the activation itself is running), run again at any time, and never reinstalls what is already there.</summary>
internal sealed class WizardWindow : Window
{
    const int Steps = 5;
    readonly Session session;
    readonly Border body = new() { Padding = new Thickness(4) };
    readonly TextBlock stepText = Ui.Label("", 12, false, Ui.Muted), titleText = Ui.Label("", 20, true);
    readonly Button back, next, cancel, recovery;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    int step; bool activating;
    // step 2
    Device[] devices = []; Device? chosen; bool moved; ComboBox? padBox; TextBlock? moveText; int openToken;
    // step 3
    Preset selectedPreset = Presets.All[0];
    // step 4/5
    TextBlock? activationText, liveText, verdictText; ActivateResult? result; string? failure;

    public WizardWindow(Session s)
    {
        session = s;
        Title = Loc.T("wiz.title"); Width = 640; Height = 560; MinWidth = 520; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Bg; Foreground = Ui.Text;
        back = Ui.Btn(Loc.T("wiz.back"), async (_, _) => await GoAsync(step - 1));
        next = Ui.Btn(Loc.T("wiz.next"), async (_, _) => await NextAsync(), true, 110);
        cancel = Ui.Btn(Loc.T("wiz.cancel"), (_, _) => Close());
        recovery = Ui.Btn("ProInput Recovery…", (_, _) => { try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--recovery") { UseShellExecute = true }); } catch (Exception e) { Log.Warn("Recovery launch: " + e.Message); } });
        recovery.Visibility = Visibility.Collapsed;
        var buttons = Ui.Row(recovery, back, next, cancel); buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var root = new DockPanel { Margin = new Thickness(20) };
        var head = Ui.Stack(stepText, titleText, new Border { Height = 10 }); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        root.Children.Add(Ui.Scroll(body));
        Content = root;
        timer.Tick += (_, _) => OnTick();
        Closing += (_, e) => { if (activating) e.Cancel = true; };        // the activation changes the system: it is never interrupted half-way
        Closed += (_, _) => timer.Stop();
        Loaded += async (_, _) => { await GoAsync(0); };
    }

    async Task GoAsync(int n)
    {
        step = Math.Clamp(n, 0, Steps - 1); timer.Stop();
        stepText.Text = Loc.T("wiz.step", step + 1, Steps);
        titleText.Text = Loc.T("wiz.s" + (step + 1) + ".title");
        back.IsEnabled = step > 0 && !activating; next.IsEnabled = true; next.Content = Loc.T(step == Steps - 1 ? "wiz.finish" : "wiz.next");
        recovery.Visibility = Visibility.Collapsed;
        switch (step)
        {
            case 0: body.Child = StepComponents(); break;
            case 1: body.Child = StepSource(); next.IsEnabled = false; await LoadDevicesAsync(); break;
            case 2: body.Child = StepProfile(); break;
            case 3:
                body.Child = StepActivate();
                next.Content = Loc.T(session.Bridge.Snapshot.Virtual && result != null ? "wiz.next" : "wiz.activate");
                break;
            case 4: body.Child = StepTest(); timer.Start(); break;
        }
    }

    async Task NextAsync()
    {
        switch (step)
        {
            case 2:
                try { session.ApplyProfile(selectedPreset.Profile, Loc.T(selectedPreset.NameKey)); }
                catch (Exception e) { Ui.Error(e.Message); return; }
                break;
            case 3:
                if (!(session.Bridge.Snapshot.Virtual && result != null)) { await ActivateAsync(); return; }
                break;
            case 4: Close(); return;
        }
        await GoAsync(step + 1);
    }

    // ---- 1: components ----------------------------------------------------------------------------------------------------------------------
    UIElement StepComponents()
    {
        bool admin = Admin.IsElevated(), hm = Components.IsHidMaestroDriverInstalled(); session.RefreshComponents(); bool hh = session.HidHide != null;
        var panel = Ui.Stack(Ui.Label(Loc.T("wiz.s1.intro"), 13, false, Ui.Muted), new Border { Height = 8 });
        UIElement Row(string name, bool ok, string need, string why, UIElement? action = null)
        {
            var t = Ui.Stack(Ui.Label((ok ? "✔ " : "✖ ") + name + "  –  " + need, 14, true, ok ? Ui.Ok : Ui.Warn), Ui.Label(why, 12, false, Ui.Muted));
            if (action != null) t.Children.Add(action);
            return Ui.Card(t, 12);
        }
        panel.Children.Add(Row(Loc.T("comp.admin"), admin, Loc.T("wiz.required"), Loc.T(admin ? "wiz.admin.ok" : "state.needadmin")));
        panel.Children.Add(Row(Loc.T("comp.hidmaestro"), hm, Loc.T("wiz.required"), Loc.T(hm ? "wiz.hm.ok" : "wiz.hm.why")));
        Button? install = null;
        if (!hh)
        {
            install = Ui.Btn(Loc.T("comp.install"), async (_, _) =>
            {
                var b = install!; b.IsEnabled = false; b.Content = Loc.T("comp.installing");
                try { var r = await Components.InstallHidHideAsync(); if (r == InstallOutcome.RebootRequired) Ui.Info(Loc.T("comp.reboot")); else if (r is InstallOutcome.Failed or InstallOutcome.NotFound) Ui.Error(Loc.T(r == InstallOutcome.NotFound ? "comp.nofile" : "comp.installfail")); }
                catch (Exception e) { Log.Warn("HidHide install: " + e.Message); Ui.Error(e.Message); }
                body.Child = StepComponents();
            });
        }
        panel.Children.Add(Row("HidHide", hh, Loc.T("wiz.recommended"), Loc.T(hh ? "wiz.hh.ok" : "wiz.hh.why"), install));
        next.IsEnabled = admin;
        return panel;
    }

    // ---- 2: source -------------------------------------------------------------------------------------------------------------------------
    UIElement StepSource()
    {
        padBox = new ComboBox { MinWidth = 320, Margin = new Thickness(0, 4, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(padBox, Loc.T("wiz.s2.title"));
        moveText = Ui.Label(Loc.T("wiz.s2.move"), 14, true, Ui.Warn);
        padBox.SelectionChanged += async (_, _) => { if (padBox.SelectedItem is Device d) await ChooseAsync(d); };
        return Ui.Stack(Ui.Label(Loc.T("wiz.s2.intro"), 13, false, Ui.Muted), new Border { Height = 8 }, padBox,
            Ui.Btn(Loc.T("pad.rescan"), async (_, _) => await LoadDevicesAsync()), new Border { Height = 8 }, moveText,
            Ui.Label(Loc.T("wiz.s2.hint"), 12, false, Ui.Muted));
    }

    async Task LoadDevicesAsync()
    {
        if (padBox == null) return;
        await session.Bridge.Scan();
        devices = [.. session.Bridge.Devices.Where(d => !d.LooksVirtual)];      // never offer a virtual pad as the source
        padBox.Items.Clear(); foreach (var d in devices) padBox.Items.Add(d);
        if (devices.Length == 0) { moveText!.Text = "✖ " + Loc.T("pad.none"); moveText.Foreground = Ui.Err; next.IsEnabled = false; return; }
        var last = session.Settings.LastPad;
        padBox.SelectedItem = (last != null ? devices.OrderByDescending(d => d.Signature.Score(last)).First() : null) ?? devices[0];
    }

    async Task ChooseAsync(Device d)
    {
        chosen = d; moved = false; int token = ++openToken;
        bool ok = false; try { ok = await session.Bridge.Open(d.Id); } catch (Exception e) { Log.Warn("Wizard open: " + e.Message); }
        if (token != openToken) return;
        if (!ok) { moveText!.Text = "✖ " + Loc.T("wiz.s2.openfail"); moveText.Foreground = Ui.Err; next.IsEnabled = false; return; }
        moveText!.Text = Loc.T("wiz.s2.move"); moveText.Foreground = Ui.Warn; next.IsEnabled = true;
        timer.Start();
    }

    // ---- 3: profile ------------------------------------------------------------------------------------------------------------------------
    UIElement StepProfile()
    {
        var panel = Ui.Stack(Ui.Label(Loc.T("wiz.s3.intro"), 13, false, Ui.Muted), new Border { Height = 8 });
        foreach (var p in Presets.All)
        {
            var pp = p;
            var rb = new RadioButton { GroupName = "preset", IsChecked = pp.Id == selectedPreset.Id, Margin = new Thickness(0, 4, 0, 4), Content = Ui.Stack(Ui.Label(Loc.T(pp.NameKey) + (pp.Id == "native" ? "  (" + Loc.T("wiz.s3.rec") + ")" : ""), 14, true), Ui.Label(Loc.T(pp.DescKey), 12, false, Ui.Muted)) };
            rb.Checked += (_, _) => selectedPreset = pp;
            panel.Children.Add(rb);
        }
        panel.Children.Add(new Border { Height = 8 }); panel.Children.Add(Ui.Label(Loc.T("wiz.s3.note"), 12, false, Ui.Muted));
        return panel;
    }

    // ---- 4: activation ---------------------------------------------------------------------------------------------------------------------
    UIElement StepActivate()
    {
        activationText = Ui.Label(result != null && session.Bridge.Snapshot.Virtual ? "✔ " + Loc.T("wiz.s4.done") : "", 14, true, Ui.Ok);
        if (failure != null) { activationText.Text = "✖ " + failure; activationText.Foreground = Ui.Err; recovery.Visibility = Visibility.Visible; }
        return Ui.Stack(Ui.Label(Loc.T("wiz.s4.intro"), 13, false, Ui.Muted), new Border { Height = 8 },
            Ui.Card(Ui.Stack(Ui.Label("• " + Loc.T("wiz.s4.a1"), 13), Ui.Label("• " + Loc.T("wiz.s4.a2"), 13), Ui.Label("• " + Loc.T("wiz.s4.a3"), 13)), 12),
            Ui.Label(Loc.T("wiz.s4.undo"), 12, false, Ui.Muted), new Border { Height = 8 }, activationText);
    }

    async Task ActivateAsync()
    {
        if (chosen == null) { await GoAsync(1); return; }
        if (!Admin.IsElevated()) { Ui.Error(Loc.T("state.needadmin")); return; }
        activating = true; failure = null; recovery.Visibility = Visibility.Collapsed;
        back.IsEnabled = next.IsEnabled = cancel.IsEnabled = false;
        activationText!.Foreground = Ui.Muted; activationText.Text = Loc.T("state.starting");
        try
        {
            session.SaveSettings(x => x with { AcceptedDriverNotice = true, LastPad = chosen.Signature });
            var progress = new Progress<string>(k => activationText.Text = "… " + Loc.T(k));      // the real step being carried out, not an animation
            result = await session.ActivateAsync(chosen, progress);
            if (!session.Bridge.Snapshot.Virtual) { failure = Loc.T("wiz.s4.notstarted"); result = null; }
        }
        catch (Exception e) { Log.Error("Wizard activation", e); failure = e.Message; result = null; }
        finally { activating = false; cancel.IsEnabled = true; }
        if (failure != null)
        {
            activationText.Foreground = Ui.Err; activationText.Text = "✖ " + failure; recovery.Visibility = Visibility.Visible;
            back.IsEnabled = true; next.IsEnabled = true; next.Content = Loc.T("wiz.retry"); return;
        }
        activationText.Foreground = Ui.Ok; activationText.Text = "✔ " + Loc.T("wiz.s4.done");
        await GoAsync(4);
    }

    // ---- 5: live test ----------------------------------------------------------------------------------------------------------------------
    UIElement StepTest()
    {
        liveText = Ui.Label("", 13); verdictText = Ui.Label("", 14, true);
        return Ui.Stack(Ui.Label(Loc.T("wiz.s5.intro"), 13, false, Ui.Muted), new Border { Height = 8 }, Ui.Card(liveText, 12), verdictText, new Border { Height = 8 },
            Ui.Label(Loc.T("wiz.s5.help"), 12, false, Ui.Muted));
    }

    void OnTick()
    {
        var s = session.Bridge.Snapshot;
        if (step == 1 && moveText != null && chosen != null && !moved)
        {
            bool m = Math.Abs(s.Raw.L.X) > .35 || Math.Abs(s.Raw.L.Y) > .35 || Math.Abs(s.Raw.R.X) > .35 || Math.Abs(s.Raw.R.Y) > .35 || s.Raw.LT > .35 || s.Raw.RT > .35 || s.Raw.Buttons != 0;
            if (m && s.Connected) { moved = true; moveText.Text = "✔ " + Loc.T("wiz.s2.moved"); moveText.Foreground = Ui.Ok; }
        }
        else if (step == 4 && liveText != null && verdictText != null)
        {
            string P(Vec q) => $"X {q.X * 100:+0;-0;0} %  Y {q.Y * 100:+0;-0;0} %";
            liveText.Text = $"{Loc.T("wiz.s5.raw")}: {P(s.Raw.L)}   |   {P(s.Raw.R)}\n{Loc.T("wiz.s5.calc")}: {P(s.Output.L)}   |   {P(s.Output.R)}\n" +
                            $"{Loc.T("wiz.s5.virt")}: {(s.Virtual ? "✔ " + Loc.T("dash.engine.active", $"{s.Submits:0}") : "✖ " + Loc.T("dash.engine.idle"))}";
            var v = session.LastVerdict ?? result?.Verdict;
            (verdictText.Text, verdictText.Foreground) = v switch
            {
                VisibilityVerdict.Ok => ("✔ " + Loc.T("diag.ok"), Ui.Ok),
                VisibilityVerdict.StillVisible => ("✖ " + Loc.T("diag.still"), Ui.Err),
                VisibilityVerdict.VirtualMissing => ("• " + Loc.T("diag.virtmissing"), Ui.Warn),
                VisibilityVerdict.Unknown => ("• " + Loc.T("diag.unknown"), Ui.Warn),
                _ => ("• " + Loc.T("dash.ver.none"), Ui.Muted),
            };
        }
    }
}
