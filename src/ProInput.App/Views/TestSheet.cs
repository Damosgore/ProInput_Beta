using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ProInput;

/// <summary>The result of a test as one picture: which pad, the graphs, the figures. Shown in the page and saved as it is, for a video or a comparison.</summary>
internal sealed class TestSheet : Border
{
    readonly TextBlock title = Ui.Label("", 18, true), pad = Ui.Label("", 13, false, Ui.Muted), note = Ui.HideEmpty(Ui.Label("", 12, false, Ui.Muted)); readonly WrapPanel tiles = new() { Margin = new Thickness(0, 12, 0, 0) }, middle = new(); readonly TextBlock middleTitle = Ui.HideEmpty(Ui.Label("", 14, true)); string what = ""; DateTime when;

    public TestSheet(UIElement graphs)
    {
        Background = Ui.Panel; BorderBrush = Ui.Line; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(10); Padding = new Thickness(16); Margin = new Thickness(0, 0, 0, 12);
        var brand = Ui.Label("ProInput", 18, true, Ui.Accent); var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) }; DockPanel.SetDock(brand, Dock.Right); head.Children.Add(brand); head.Children.Add(Ui.Stack(title, pad));
        Child = Ui.Stack(head, graphs, tiles, middleTitle, middle, note);
    }

    public string About { get; private set; } = "";
    public void Head(string name, string padName, DateTime date) { (what, when) = (name, date); Rename(padName); }
    public void Rename(string padName) { title.Text = what; pad.Text = padName + "   ·   " + when.ToString("d"); About = what + " " + padName; }
    /// <summary>While the test runs, only the graph has something to show.</summary>
    public void Live(bool on) => tiles.Visibility = middle.Visibility = UpdateView.If(!on);
    /// <summary>The middle of the latest tests, under the figures of this one; an empty title = none.</summary>
    public void Middles(string name, params (string Label, string Value, string Under)[] all) { middleTitle.Text = name; middleTitle.Margin = new Thickness(0, 8, 0, 8); Fill(middle, all); }
    public void Note(string text) => note.Text = text;
    public void Tiles(params (string Label, string Value, string Under)[] all) => Fill(tiles, all);
    static void Fill(WrapPanel box, (string Label, string Value, string Under)[] all)
    {
        box.Children.Clear();
        foreach (var (label, value, under) in all)
            box.Children.Add(new Border { Background = Ui.Panel2, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 0, 8, 8), Width = 168, MinHeight = 84, Child = Ui.Stack(Ui.Label(label, 12, false, Ui.Muted), Ui.Label(value, 20, true), Ui.HideEmpty(Ui.Label(under, 11.5, false, Ui.Muted))) });
    }

    /// <summary>Twice the size on screen: sharp in a 1440p video.</summary>
    internal BitmapSource Picture()
    {
        const double k = 2; double w = ActualWidth + 24, h = ActualHeight + 24; var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * k), (int)Math.Ceiling(h * k), 96 * k, 96 * k, PixelFormats.Pbgra32); var v = new DrawingVisual(); var at = VisualTreeHelper.GetOffset(this);      // a brush sees the visual where its parent puts it
        using (var dc = v.RenderOpen()) { dc.DrawRectangle(Ui.Bg, null, new Rect(0, 0, w, h)); dc.DrawRectangle(new VisualBrush(this) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(at.X, at.Y, ActualWidth, ActualHeight) }, null, new Rect(12, 12, ActualWidth, ActualHeight)); }
        bmp.Render(v); return bmp;
    }

    public void Save()
    {
        string name = new([.. About.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' ? c : ' ')]); name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = $"ProInput {name} {DateTime.Now:yyyy-MM-dd HH-mm}.png", Filter = "PNG|*.png", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dlg.ShowDialog() != true) return;
        try { var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(Picture())); using var f = File.Create(dlg.FileName); png.Save(f); } catch (Exception e) { Log.Handled("Saving a test picture", e); Ui.Error(e.Message); }
    }
}
