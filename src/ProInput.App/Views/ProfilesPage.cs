using System.Windows;
using System.Windows.Controls;
namespace ProInput;

/// <summary>Built-in presets plus user profiles: save, load, delete, import, export.</summary>
internal sealed class ProfilesPage : Grid
{
    readonly Session session;
    readonly Action<Profile> onLoaded;
    readonly StackPanel presetList = new(), userList = new();
    readonly TextBox name = new() { MinWidth = 220, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(6, 6, 6, 6) };
    readonly TextBlock status = Ui.Label("", 12, false, Ui.Ok);
    readonly Button undoBtn; readonly SwitchCards switches;

    public ProfilesPage(Session s, Action<Profile> loaded)
    {
        session = s; onLoaded = loaded;
        name.Text = session.ActiveName.StartsWith("preset", StringComparison.Ordinal) ? "" : session.ActiveName;
        var save = Ui.Btn(Loc.T("btn.save"), (_, _) => Save(), true);
        undoBtn = Ui.Btn(Loc.T("btn.undo"), (_, _) => { if (session.UndoLast()) { onLoaded(session.Bridge.Settings); status.Foreground = Ui.Ok; status.Text = Loc.T("prof.undone"); undoBtn!.Visibility = System.Windows.Visibility.Collapsed; } });
        undoBtn.Visibility = System.Windows.Visibility.Collapsed;
        var import = Ui.Btn(Loc.T("btn.import"), (_, _) => Import());
        var paste = Ui.Btn(Loc.T("share.paste"), (_, _) => Paste());
        var folder = Ui.Btn(Loc.T("btn.open_folder"), (_, _) => { try { Directory.CreateDirectory(session.Store.Directory); System.Diagnostics.Process.Start("explorer.exe", session.Store.Directory); } catch (Exception e) { Log.Warn(e.Message); } });

        var page = Ui.Stack(Ui.Title("prof.title"), new Border { Height = 10 },
            Ui.Mark(Ui.Card(Ui.Stack(Ui.H2("prof.builtin"), presetList)), "prof.builtin"),
            Ui.Mark(Ui.Card(Ui.Stack(Ui.H2("prof.mine"), userList,
                Ui.Mark(Ui.Stack(Ui.Label(Loc.T("prof.name"), 12, false, Ui.Muted), Ui.Row(name, save)), "prof.save"), new Border { Height = 8 }, Ui.Row(paste, import, folder, Ui.Mark(undoBtn, "prof.undo")), status)), "prof.mine"));
        switches = new SwitchCards(s); page.Children.Add(switches); Children.Add(Ui.Scroll(page));
        Rebuild();
    }

    void Rebuild()
    {
        presetList.Children.Clear(); userList.Children.Clear();
        foreach (var p in Presets.All)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = Ui.Stack(Ui.Label(Loc.T(p.NameKey), 14, true), Ui.Label(Loc.T(p.DescKey), 12, false, Ui.Muted));
            var b = Ui.Row(Ui.Btn(Loc.T("btn.load"), (_, _) => Load(p.Profile, Loc.T(p.NameKey))), Ui.Btn(Loc.T("share.copy"), (_, _) => CopyCode(Loc.T(p.NameKey), p.Profile)));
            SetColumn(b, 1); row.Children.Add(t); row.Children.Add(b); presetList.Children.Add(row);
        }
        var files = session.Store.List();
        if (files.Count == 0) userList.Children.Add(Ui.Label(Loc.T("prof.none"), 13, false, Ui.Muted));
        foreach (var f in files)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = Ui.Label(f.Name, 14, true);
            var btns = Ui.Row(
                Ui.Btn(Loc.T("btn.load"), (_, _) => { name.Text = f.Name; Load(f.Settings, f.Name); }),
                Ui.Btn(Loc.T("share.copy"), (_, _) => CopyCode(f.Name, f.Settings)),
                Ui.Btn(Loc.T("btn.export"), (_, _) => Export(f)),
                Ui.Btn(Loc.T("btn.delete"), (_, _) => { if (Ui.Confirm(Loc.T("prof.confirmdelete", f.Name))) { session.Store.Delete(f.Name); session.ForgetProfile(f.Name); Rebuild(); } }));
            SetColumn(btns, 1); row.Children.Add(t); row.Children.Add(btns); userList.Children.Add(row);
        }
        switches.Refill();
    }

    /// <summary>Another page saved a profile, or one was loaded from the pad: the list and the name are up to date when the page is shown.</summary>
    public void Refresh() { Rebuild(); if (!name.IsKeyboardFocused) name.Text = session.ActiveId.StartsWith("preset:", StringComparison.Ordinal) ? "" : session.ActiveName; }

    void CopyCode(string display, Profile p) { HealthCard.Copy(ShareCode.Make(display, p)); status.Foreground = Ui.Ok; status.Text = Loc.T("share.copied", display); }

    void Paste()
    {
        string clip = ""; try { clip = Clipboard.GetText(); } catch (Exception e) { Log.Handled("Reading the clipboard", e); }
        var w = new ShareWindow(ShareCode.Read(clip).Error == ShareError.NotACode ? "" : clip) { Owner = Window.GetWindow(this) }; if (w.ShowDialog() != true || w.Found is not { } f) return;
        string n = f.Name; for (int i = 2; session.Store.Load(n) != null || session.Choices().Any(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase)); i++) n = $"{f.Name} ({i})";      // nothing is ever replaced
        try { var saved = session.Store.Save(n, f.Settings); Rebuild(); status.Foreground = Ui.Ok; status.Text = Loc.T("share.added", saved.Name); } catch (Exception e) { status.Foreground = Ui.Err; status.Text = e.Message; }
    }

    void Load(Profile p, string display)
    {
        if (session.Dirty && !Ui.Confirm(Loc.T("prof.confirmreplace", session.ActiveName))) return;      // unsaved edits would be lost
        try { session.ApplyProfile(p, display); onLoaded(p); status.Foreground = Ui.Ok; status.Text = Loc.T("prof.loaded", display); undoBtn.Visibility = System.Windows.Visibility.Visible; }
        catch (Exception e) { status.Foreground = Ui.Err; status.Text = e.Message; }
    }

    void Save()
    {
        string n = ProfileStore.Sanitize(name.Text);
        if (string.IsNullOrWhiteSpace(n)) { name.Focus(); return; }
        try { session.Store.Save(n, session.Bridge.Settings); session.MarkSaved(n); status.Foreground = Ui.Ok; status.Text = Loc.T("prof.saved", n); Rebuild(); }
        catch (Exception e) { status.Foreground = Ui.Err; status.Text = e.Message; }
    }

    void Export(ProfileFile f)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = f.Name + ".rlprofile.json", Filter = "RL Input Lab profile|*.rlprofile.json|JSON|*.json" };
        if (dlg.ShowDialog() == true) { try { ProfileStore.Export(dlg.FileName, f); } catch (Exception e) { Ui.Error(e.Message); } }
    }

    void Import()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "RL Input Lab profile|*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var f = ProfileStore.Import(dlg.FileName);
            session.Store.Save(f.Name, f.Settings, f.Notes); Rebuild();
            status.Foreground = Ui.Ok; status.Text = Loc.T("prof.saved", f.Name);
        }
        catch (Exception e) { status.Foreground = Ui.Err; status.Text = Loc.T("prof.badfile", e.Message); }
    }
}
