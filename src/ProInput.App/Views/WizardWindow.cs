using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace ProInput;

/// <summary>First-install assistant: install (one button, both components are needed) → restart Windows, only when it is needed → pick the pad by moving a stick → activate and check that games see a single pad.
/// It opens again by itself at the right step after the restart. The profile is not its business: whatever is in use stays in use.</summary>
internal sealed class WizardWindow : Window
{
    readonly Session session;
    readonly Border body = new() { Padding = new Thickness(4) };
    readonly TextBlock stepText = Ui.Label("", 12, false, Ui.Muted), titleText = Ui.Label("", 22, true);
    readonly Button back, next, cancel, recovery;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    SetupStep step; bool working, withRestart;
    // pad
    Device[] devices = []; Device? chosen; bool moved, searching; ComboBox? padBox; TextBlock? moveText; int openToken, ticks, turn;
    // activation
    TextBlock? activationText; Button? fix; ActivateResult? result; string? failure;

    /// <summary>For the interface check: shows a step without looking at the machine.</summary>
    internal SetupStep? Forced { get; init; }

    public WizardWindow(Session s)
    {
        session = s; Title = Loc.T("wiz.title");
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Bg; Foreground = Ui.Text;
        back = Ui.Btn(Loc.T("wiz.back"), async (_, _) => await GoAsync(step == SetupStep.Activate ? SetupStep.Pad : SetupStep.Install));
        next = Ui.Btn(Loc.T("wiz.next"), async (_, _) => await NextAsync(), true, 130);
        cancel = Ui.Btn(Loc.T("wiz.cancel"), (_, _) => { if (step != SetupStep.Restart) session.SaveSettings(x => x with { General = x.General with { SetupPending = false } }); Close(); });
        recovery = Ui.Btn("ProInput Recovery…", (_, _) => { try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--recovery") { UseShellExecute = true }); } catch (Exception e) { Log.Warn("Recovery launch: " + e.Message); } });
        var buttons = Ui.Row(recovery, back, next, cancel); buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var root = new DockPanel { Margin = new Thickness(20) };
        var head = Ui.Stack(stepText, titleText, new Border { Height = 10 }); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        root.Children.Add(Ui.Scroll(body));
        Ui.Fill(this, root, 660, 580, 520, 440);
        timer.Tick += async (_, _) => await OnTickAsync();
        Closing += (_, e) => { if (working) e.Cancel = true; };        // installing and activating change the system: never interrupted half-way
        Closed += (_, _) => { timer.Stop(); openToken++; };
        Loaded += async (_, _) => { withRestart = session.RestartNeeded; await GoAsync(Forced ?? await session.LookAtSetupAsync()); };
    }

    async Task GoAsync(SetupStep to)
    {
        step = to; timer.Stop(); if (to == SetupStep.Restart) withRestart = true;
        int total = withRestart ? 4 : 3, at = to switch { SetupStep.Install => 1, SetupStep.Restart => 2, SetupStep.Pad => total - 1, _ => total };
        stepText.Text = Loc.T("wiz.step", at, total); titleText.Text = Loc.T("setup." + to.ToString().ToLowerInvariant() + ".title");
        back.Visibility = UpdateView.If(to is SetupStep.Activate); back.IsEnabled = next.IsEnabled = cancel.IsEnabled = true; recovery.Visibility = Visibility.Collapsed; next.Visibility = Visibility.Visible; cancel.Content = Loc.T(to == SetupStep.Restart ? "setup.later" : "wiz.cancel");
        switch (to)
        {
            case SetupStep.Install: body.Child = StepInstall(); next.Content = Loc.T("setup.install"); next.IsEnabled = Admin.IsElevated(); break;
            case SetupStep.Restart: body.Child = StepRestart(); next.Content = Loc.T("setup.restartnow"); break;
            case SetupStep.Pad: body.Child = StepPad(); next.Content = Loc.T("wiz.next"); next.IsEnabled = false; await LoadDevicesAsync(); timer.Start(); break;
            case SetupStep.Activate: body.Child = StepActivate(); next.Content = Loc.T(Running ? "wiz.finish" : "wiz.activate"); break;
        }
    }

    bool Running => session.Bridge.Snapshot.Virtual && result != null;

    async Task NextAsync()
    {
        switch (step)
        {
            case SetupStep.Install: await InstallAsync(); break;
            case SetupStep.Restart:
                next.IsEnabled = cancel.IsEnabled = false;
                try { await session.RestartWindowsAsync(); }
                catch (Exception e) { Log.Error("Restarting Windows", e); next.IsEnabled = cancel.IsEnabled = true; Ui.Error(Loc.T("setup.restart.fail") + "\n\n" + e.Message); }
                break;
            case SetupStep.Pad: if (chosen != null) await GoAsync(SetupStep.Activate); break;
            case SetupStep.Activate: if (Running) Finish(); else await ActivateAsync(); break;
        }
    }

    void Finish() { session.SaveSettings(x => x with { General = x.General with { SetupPending = false } }); Close(); }

    // ---- 1: components ----------------------------------------------------------------------------------------------------------------------
    TextBlock? installText;
    UIElement StepInstall()
    {
        bool admin = Admin.IsElevated(), hm = session.MaestroInstalled, hh = session.HidHide != null;
        UIElement Row(string name, bool ok, string why) => Ui.Card(Ui.Stack(Ui.Label((ok ? "✔ " : "• ") + name + "  –  " + Loc.T(ok ? "comp.installed" : "setup.missing"), 14, true, ok ? Ui.Ok : Ui.Warn), Ui.Label(Loc.T(why), 13, false, Ui.Muted)), 12);
        installText = Ui.HideEmpty(Ui.Label("", 14, true, Ui.Accent));
        var panel = Ui.Stack(Ui.Label(Loc.T("setup.install.text"), 14), new Border { Height = 12 }, Row("HIDMaestro", hm, "setup.hm.role"), Row("HidHide", hh, "setup.hh.role"), Ui.Label(Loc.T("setup.install.note"), 12, false, Ui.Muted), new Border { Height = 10 }, installText);
        if (!admin) panel.Children.Insert(0, Ui.Label("✖ " + Loc.T("state.needadmin"), 14, true, Ui.Err));
        return panel;
    }

    async Task InstallAsync()
    {
        working = true; next.IsEnabled = cancel.IsEnabled = false; installText!.Foreground = Ui.Accent; string? why;
        try { why = await session.InstallComponentsAsync(new Progress<string>(k => installText.Text = "… " + Loc.T(k))); } catch (Exception e) { Log.Error("Installation", e); why = e.Message; } finally { working = false; }
        if (why == null) { await GoAsync(await session.LookAtSetupAsync()); return; }
        await session.LookAtSetupAsync(); await GoAsync(SetupStep.Install); installText!.Foreground = Ui.Err; installText.Text = "✖ " + why; next.Content = Loc.T("wiz.retry");
    }

    // ---- 2: restart -------------------------------------------------------------------------------------------------------------------------
    UIElement StepRestart()
    {
        var big = Ui.Label("⟳", 64, true, Ui.Accent); big.HorizontalAlignment = HorizontalAlignment.Center; var say = Ui.Label(Loc.T("setup.restart.text"), 18, true); say.TextAlignment = TextAlignment.Center;
        var how = Ui.Label(Loc.T("setup.restart.how"), 14, false, Ui.Muted); how.TextAlignment = TextAlignment.Center;
        var panel = Ui.Stack(new Border { Height = 24 }, big, new Border { Height = 12 }, say, new Border { Height = 12 }, how);
        if (!session.RestartNeeded) { var again = Ui.Label(Loc.T("setup.restart.again"), 13, false, Ui.Warn); again.TextAlignment = TextAlignment.Center; again.Margin = new Thickness(0, 16, 0, 0); panel.Children.Add(again); }
        return panel;
    }

    // ---- 3: pad -----------------------------------------------------------------------------------------------------------------------------
    UIElement StepPad()
    {
        padBox = new ComboBox { MinWidth = 320, Margin = new Thickness(0, 4, 8, 8) };
        System.Windows.Automation.AutomationProperties.SetName(padBox, Loc.T("setup.pad.title"));
        moveText = Ui.Label(Loc.T("setup.pad.move"), 18, true, Ui.Warn);
        padBox.SelectionChanged += async (_, _) => { if (padBox.SelectedItem is Device d && !ReferenceEquals(d, chosen)) { searching = false; await ChooseAsync(d); } };
        return Ui.Stack(Ui.Label(Loc.T("setup.pad.text"), 14), new Border { Height = 16 }, moveText, new Border { Height = 16 }, Ui.Row(padBox, Ui.Btn(Loc.T("pad.rescan"), async (_, _) => await LoadDevicesAsync())), Ui.Label(Loc.T("setup.pad.hint"), 12, false, Ui.Muted));
    }

    async Task LoadDevicesAsync()
    {
        if (padBox == null) return;
        await session.Bridge.Scan();
        devices = [.. session.Bridge.Devices.Where(d => !d.LooksVirtual)];      // never offer a virtual pad as the source
        chosen = null; moved = false; padBox.Items.Clear(); foreach (var d in devices) padBox.Items.Add(d);
        if (devices.Length == 0) { moveText!.Text = "✖ " + Loc.T("pad.none"); moveText.Foreground = Ui.Err; next.IsEnabled = false; return; }
        searching = devices.Length > 1; var last = session.Settings.LastPad;      // several pads: each one is listened to in turn, until one moves
        padBox.SelectedItem = chosen = (last != null ? devices.OrderByDescending(d => d.Signature.Score(last)).First() : null) ?? devices[0]; await ChooseAsync(chosen);
    }

    async Task ChooseAsync(Device d)
    {
        chosen = d; moved = false; int token = ++openToken; ticks = 0;
        bool ok = false; try { ok = await session.Bridge.Open(d.Id); } catch (Exception e) { Log.Warn("Assistant, opening the pad: " + e.Message); }
        if (token != openToken || step != SetupStep.Pad) return;
        moveText!.Text = ok || searching ? Loc.T("setup.pad.move") : "✖ " + Loc.T("wiz.s2.openfail"); moveText.Foreground = ok || searching ? Ui.Warn : Ui.Err; next.IsEnabled = ok && !searching;
    }

    async Task OnTickAsync()
    {
        if (step != SetupStep.Pad || moveText == null || chosen == null || moved) return;
        var s = session.Bridge.Snapshot;
        bool m = Math.Abs(s.Raw.L.X) > .5 || Math.Abs(s.Raw.L.Y) > .5 || Math.Abs(s.Raw.R.X) > .5 || Math.Abs(s.Raw.R.Y) > .5 || s.Raw.LT > .5 || s.Raw.RT > .5 || s.Raw.Buttons != 0;
        if (m && s.Connected && session.Bridge.Current?.Path == chosen.Path)
        { moved = true; searching = false; padBox!.SelectedItem = chosen; moveText.Text = "✔ " + Loc.T("setup.pad.found", string.IsNullOrWhiteSpace(chosen.Name) ? chosen.ToString() : chosen.Name); moveText.Foreground = Ui.Ok; next.IsEnabled = true; return; }
        if (!searching || ++ticks < 6 || padBox is { IsDropDownOpen: true }) return;
        ticks = 0; turn = (turn + 1) % devices.Length; await ChooseAsync(devices[turn]);
    }

    // ---- 4: activation ---------------------------------------------------------------------------------------------------------------------
    UIElement StepActivate()
    {
        activationText = Ui.HideEmpty(Ui.Label("", 16, true)); fix = Ui.Btn(Loc.T("diag.fix"), async (_, _) => await FixAsync(), true); fix.Visibility = Visibility.Collapsed;
        var panel = Ui.Stack(Ui.Label(Loc.T("setup.activate.text"), 14), new Border { Height = 14 }, activationText, new Border { Height = 8 }, Ui.Row(fix), new Border { Height = 8 }, Ui.Label(Loc.T("wiz.s4.undo"), 12, false, Ui.Muted)); ShowVerdict(); return panel;
    }

    /// <summary>What was really checked, in words.</summary>
    void ShowVerdict()
    {
        if (activationText == null) return;
        if (failure != null) { activationText.Text = "✖ " + failure; activationText.Foreground = Ui.Err; recovery.Visibility = Visibility.Visible; fix!.Visibility = Visibility.Collapsed; return; }
        if (!Running) { activationText.Text = ""; return; }
        var v = session.LastVerdict ?? result!.Verdict;
        (activationText.Text, activationText.Foreground) = v switch
        {
            VisibilityVerdict.Ok => ("✔ " + Loc.T("setup.activate.ok"), Ui.Ok), VisibilityVerdict.StillVisible => ("✖ " + Loc.T("diag.still"), Ui.Err),
            VisibilityVerdict.Leftover => ("▲ " + Session.LeftoverText.What + "\n" + Session.LeftoverText.How, Ui.Warn),
            VisibilityVerdict.VirtualMissing => ("▲ " + Loc.T("diag.virtmissing"), Ui.Warn), _ => ("▲ " + Loc.T("diag.unknown"), Ui.Warn),
        };
        if (v == VisibilityVerdict.StillVisible && result!.Warnings.Contains("msg.persist_reboot")) activationText.Text += "\n" + Loc.T("msg.persist_reboot");
        if (result!.Warnings.Contains("msg.allowlist_apps")) activationText.Text += "\n\n" + Loc.T("msg.allowlist_apps", HidHideModel.AppNames(session.AllowedApps));
        fix!.Visibility = UpdateView.If(v is VisibilityVerdict.StillVisible or VisibilityVerdict.Leftover);
    }

    async Task ActivateAsync()
    {
        if (chosen == null) { await GoAsync(SetupStep.Pad); return; }
        if (!Admin.IsElevated()) { Ui.Error(Loc.T("state.needadmin")); return; }
        working = true; failure = null; recovery.Visibility = fix!.Visibility = Visibility.Collapsed; back.IsEnabled = next.IsEnabled = cancel.IsEnabled = false;
        activationText!.Foreground = Ui.Accent; activationText.Text = "… " + Loc.T("state.starting");
        try
        {
            session.SaveSettings(x => x with { AcceptedDriverNotice = true, LastPad = chosen.Signature });
            var progress = new Progress<string>(k => { if (working) activationText.Text = "… " + Loc.T(k); });      // the real step being carried out, not an animation
            if (session.Bridge.Snapshot.Virtual) await session.DeactivateAsync();
            result = await session.ActivateAsync(chosen, progress);
            for (int i = 0; i < 40 && !session.Bridge.Snapshot.Virtual; i++) await Task.Delay(50);
            if (!session.Bridge.Snapshot.Virtual) { failure = result.Warnings.Contains("msg.pad_reboot") ? Loc.T("msg.pad_reboot") : Loc.T("wiz.s4.notstarted"); result = null; }
        }
        catch (Exception e) { Log.Error("Assistant, activation", e); failure = e.Message; result = null; }
        finally { working = false; }
        back.IsEnabled = next.IsEnabled = cancel.IsEnabled = true; next.Content = Loc.T(failure != null ? "wiz.retry" : "wiz.finish"); ShowVerdict();
    }

    async Task FixAsync()
    {
        working = true; fix!.IsEnabled = next.IsEnabled = back.IsEnabled = cancel.IsEnabled = false; activationText!.Foreground = Ui.Accent; activationText.Text = "… " + Loc.T("diag.fixing");
        try { await session.FixAsync(new Progress<string>(k => { if (working) activationText.Text = "… " + Loc.T(k); })); } catch (Exception e) { Log.Error("Assistant, fix", e); failure = e.Message; } finally { working = false; }
        fix.IsEnabled = next.IsEnabled = back.IsEnabled = cancel.IsEnabled = true; ShowVerdict(); failure = null;
    }
}
