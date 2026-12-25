namespace ProInput;

/// <summary>Notification-area icon: double-click or "Open" shows the window, "Quit" exits for real.</summary>
internal sealed class Tray : IDisposable
{
    readonly System.Windows.Forms.NotifyIcon icon;
    readonly System.Windows.Forms.ToolStripMenuItem open, quit, state;
    readonly System.Drawing.Icon? ico;

    public Tray(Action onOpen, Action onQuit)
    {
        try { ico = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch (Exception e) { Log.Handled("Loading the tray icon", e); }
        var menu = new System.Windows.Forms.ContextMenuStrip();
        state = new System.Windows.Forms.ToolStripMenuItem { Enabled = false };
        open = new System.Windows.Forms.ToolStripMenuItem(); open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
        quit = new System.Windows.Forms.ToolStripMenuItem();
        open.Click += (_, _) => onOpen(); quit.Click += (_, _) => onQuit();
        menu.Items.Add(state); menu.Items.Add(new System.Windows.Forms.ToolStripSeparator()); menu.Items.Add(open); menu.Items.Add(quit);
        icon = new System.Windows.Forms.NotifyIcon { Icon = ico ?? System.Drawing.SystemIcons.Application, ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) onOpen(); };
        icon.BalloonTipClicked += (_, _) => onOpen();
        Refresh(false);
    }

    public void Refresh(bool active)
    {
        open.Text = Loc.T("tray.open"); quit.Text = Loc.T("tray.quit");
        state.Text = Loc.T(active ? "tray.active" : "tray.idle");
        icon.Text = "ProInput — " + state.Text;
    }

    public void Balloon(string text)
    {
        try { icon.ShowBalloonTip(4000, "ProInput", text, System.Windows.Forms.ToolTipIcon.Info); } catch (Exception e) { Log.WarnOnce("tray-balloon", "Tray notification failed: " + e.Message); }
    }

    public void Dispose() { icon.Visible = false; icon.Dispose(); ico?.Dispose(); }
}
