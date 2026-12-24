using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace ProInput;

/// <summary>Small UI toolkit: colours and factory helpers. Pages are rebuilt on language change, so plain Loc.T() strings are enough.</summary>
internal static class Ui
{
    public static SolidColorBrush B(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
    /// <summary>Windows high-contrast mode: the system colours replace the theme so text and borders always have the contrast the user asked for.</summary>
    static readonly bool HighContrast = SystemParameters.HighContrast;
    static Brush Pick(string hex, Brush system) => HighContrast ? system : B(hex);
    public static readonly Brush Bg = Pick("#010104", SystemColors.WindowBrush), Panel = Pick("#050A1B", SystemColors.WindowBrush), Panel2 = Pick("#111B30", SystemColors.ControlBrush),
        Line = Pick("#25314C", SystemColors.WindowTextBrush), Text = Pick("#E9ECF2", SystemColors.WindowTextBrush), Muted = Pick("#A3ADC2", SystemColors.GrayTextBrush),
        Accent = Pick("#04DECC", SystemColors.HighlightBrush), AccentDark = Pick("#003631", SystemColors.ControlBrush),
        Ok = Pick("#10E878", SystemColors.WindowTextBrush), Warn = Pick("#FEC53C", SystemColors.WindowTextBrush), Err = Pick("#FD7676", SystemColors.WindowTextBrush), Raw = Pick("#A3ADC2", SystemColors.GrayTextBrush);

    /// <summary>The accent as a transparent fill.</summary>
    public static SolidColorBrush AccentTint(byte alpha) { var c = ((SolidColorBrush)Accent).Color; var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); b.Freeze(); return b; }

    /// <summary>Windows' Fluent theme paints check boxes, sliders and the like in the accent colour chosen in Windows, blue by default. The theme looks these brushes up by name:
    /// the ones put here, in the application's own resources, come first. Left alone in high-contrast mode.</summary>
    public static void UseAccent(ResourceDictionary app)
    {
        if (HighContrast) return;
        var color = ((SolidColorBrush)Accent).Color;
        void Set(string key, double opacity = 1) { var b = new SolidColorBrush(color) { Opacity = opacity }; b.Freeze(); app[key] = b; }
        foreach (var part in new[] { "CheckBoxCheckBackgroundFill", "CheckBoxCheckBackgroundStroke" })
            foreach (var state in new[] { "Checked", "Indeterminate" }) { Set(part + state); Set(part + state + "PointerOver", .9); Set(part + state + "Pressed", .8); }
        Set("SliderThumbBackground"); Set("SliderThumbBackgroundPointerOver", .9);
        Set("ProgressBarForeground"); Set("ComboBoxItemPillFillBrush"); Set("ComboBoxBorderBrushFocused"); Set("TextControlFocusedBorderBrush"); Set("TextControlSelectionHighlightColor", .6);
        foreach (var key in new[] { "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke" }) Set(key);
        foreach (var key in new[] { "RadioButtonOuterEllipseCheckedStrokePointerOver", "RadioButtonCheckOuterEllipseCheckedFillPointerOver" }) Set(key, .9);
        foreach (var key in new[] { "RadioButtonCheckOuterEllipseCheckedStrokePressed", "RadioButtonCheckOuterEllipseCheckedFillPressed" }) Set(key, .8);
        // the line under the text box being typed in: same gradient as the theme's, a sharp accent edge on the last pixel
        var line = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, 2), RelativeTransform = new ScaleTransform(1, -1, 0, .5) };
        line.GradientStops.Add(new GradientStop(color, 1)); line.GradientStops.Add(new GradientStop(Color.FromArgb(0x12, 255, 255, 255), 1)); line.Freeze(); app["TextControlBorderBrushFocused"] = line;
        app["ComboBoxDropDownBackground"] = Panel2; app["ComboBoxDropDownBorderBrush"] = Line;      // open lists: the cards' blue rather than grey
    }

    public static TextBlock Label(string text, double size = 13, bool bold = false, Brush? color = null, bool wrap = true) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = color ?? Text, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center,
    };
    /// <summary>The text takes no room while it is empty.</summary>
    public static TextBlock HideEmpty(TextBlock t)
    {
        var style = new Style(typeof(TextBlock)); var empty = new Trigger { Property = TextBlock.TextProperty, Value = "" };
        empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed)); style.Triggers.Add(empty); t.Style = style; return t;
    }
    public static TextBlock Title(string key) => Label(Loc.T(key), 24, true);
    public static TextBlock Sub(string text) => Label(text, 13, false, Muted);
    public static TextBlock H2(string key) => Label(Loc.T(key), 15, true, Accent);

    public static Button Btn(string text, RoutedEventHandler onClick, bool primary = false, double minWidth = 0)
    {
        var b = new Button { Content = text, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 8, 0), MinWidth = minWidth, Cursor = System.Windows.Input.Cursors.Hand };
        if (primary) { b.Background = Accent; b.Foreground = B("#06201E"); b.FontWeight = FontWeights.SemiBold; b.BorderBrush = Accent; }
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += onClick; return b;
    }

    public static Border Card(UIElement content, double pad = 16) => new()
    {
        Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(pad), Margin = new Thickness(0, 0, 0, 12), Child = content,
    };

    public static StackPanel Stack(params UIElement[] children)
    {
        var s = new StackPanel();
        foreach (var c in children) s.Children.Add(c);
        return s;
    }

    public static StackPanel Row(params UIElement[] children)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) s.Children.Add(c);
        return s;
    }

    public static ComboBox Combo(params string[] items)
    {
        var c = new ComboBox { MinWidth = 180, Margin = new Thickness(0, 2, 0, 6) };
        foreach (var i in items) c.Items.Add(i);
        if (items.Length > 0) c.SelectedIndex = 0;
        return c;
    }

    public static CheckBox Check(string text, bool value, Action<bool> changed, string? hint = null)
    {
        var cb = new CheckBox { IsChecked = value, Margin = new Thickness(0, 4, 0, 4) };
        if (hint == null) cb.Content = text;
        else cb.Content = Stack(Label(text), Label(hint, 12, false, Muted));
        cb.Click += (_, _) => changed(cb.IsChecked == true);
        return cb;
    }

    public static ScrollViewer Scroll(UIElement content) => new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content, Padding = new Thickness(0, 0, 8, 0) };

    public static void Info(string text, string? titleKey = null) => MessageBox.Show(text, Loc.T(titleKey ?? "msg.info"), MessageBoxButton.OK, MessageBoxImage.Information);
    public static void Error(string text) => MessageBox.Show(text, Loc.T("msg.error"), MessageBoxButton.OK, MessageBoxImage.Error);
    /// <summary>Asks for a short text; null when cancelled or left empty.</summary>
    public static string? Ask(string text, string initial, string okKey = "btn.save")
    {
        var box = new TextBox { Text = initial, MaxLength = 60, Margin = new Thickness(0, 10, 0, 12), Padding = new Thickness(6), Background = Panel2, Foreground = Text, CaretBrush = Text };
        System.Windows.Automation.AutomationProperties.SetName(box, text);
        var w = new Window { Title = "ProInput", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Background = Bg, Foreground = Text };
        if (Application.Current?.MainWindow is { IsVisible: true } owner) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; } else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var ok = Btn(Loc.T(okKey), (_, _) => { if (!string.IsNullOrWhiteSpace(box.Text)) w.DialogResult = true; else box.Focus(); }, true); ok.IsDefault = true;
        var cancel = Btn(Loc.T("wiz.cancel"), (_, _) => w.DialogResult = false); cancel.IsCancel = true;
        var row = Row(ok, cancel); row.HorizontalAlignment = HorizontalAlignment.Right;
        var content = Stack(Label(text, 13), box, row); content.Margin = new Thickness(16); w.Content = content;
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? box.Text.Trim() : null;
    }

    public static bool Confirm(string text) => MessageBox.Show(text, Loc.T("msg.warning"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
}

/// <summary>Slider with label and an editable value box. Raises Changed only for user edits (SetSilently does not). The box accepts a decimal comma or point,
/// with or without the unit, Enter or leaving the box applies it; an invalid entry is flagged and put back. The value shown is the value in force.</summary>
internal sealed class LabeledSlider : Grid
{
    readonly Slider slider = new() { Minimum = 0, Maximum = 1, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox value;
    readonly Button reset;
    readonly Func<double, string> fmt; readonly double defaultValue, baseMax, hardMax; readonly bool percent; bool silent; double? exact;
    public event Action? Changed;

    public LabeledSlider(string label, double min, double max, double init, Func<double, string> format, double step = 0.01, string? hint = null, double? engineMax = null)
    {
        fmt = format; defaultValue = Math.Clamp(init, min, max); baseMax = max; hardMax = Math.Max(max, engineMax ?? max); Margin = new Thickness(0, 4, 0, 6);
        percent = fmt(0.5).Contains('%');      // the box shows percent: typing 5 means 0.05
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var name = Ui.Label(label, 13, false, Ui.Text); SetColumn(name, 0); SetRow(name, 0); SetColumnSpan(name, 3); Children.Add(name);
        slider.Minimum = min; slider.Maximum = max; slider.Value = defaultValue; slider.SmallChange = step; slider.LargeChange = step * 10; slider.TickFrequency = step;
        slider.IsSnapToTickEnabled = true;
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ToolTip = Loc.T("slider.keys");
        SetColumn(slider, 0); SetRow(slider, 1); Children.Add(slider);

        reset = new Button
        {
            Content = "\uE72C", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13,
            Width = 28, Height = 28, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("btn.reset"), Cursor = System.Windows.Input.Cursors.Hand,
        };
        System.Windows.Automation.AutomationProperties.SetName(reset, Loc.T("btn.reset") + " – " + label);
        reset.Click += (_, _) => slider.Value = defaultValue;      // raises ValueChanged → Changed, like a user edit
        SetColumn(reset, 1); SetRow(reset, 1); Children.Add(reset);

        value = new TextBox
        {
            Text = fmt(slider.Value), Foreground = Ui.Accent, Background = Ui.Panel2, BorderBrush = Ui.Line, FontWeight = FontWeights.SemiBold, FontSize = 13,
            TextAlignment = TextAlignment.Right, Padding = new Thickness(4, 3, 4, 3), VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("slider.type"),
        };
        System.Windows.Automation.AutomationProperties.SetName(value, label + " – " + Loc.T("slider.value"));
        value.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Escape) { value.Text = fmt(Value); value.BorderBrush = Ui.Line; e.Handled = true; }
        };
        value.LostKeyboardFocus += (_, _) => Commit();
        SetColumn(value, 2); SetRow(value, 1); Children.Add(value);
        if (hint != null) { var h = Ui.Label(hint, 11, false, Ui.Muted); SetColumn(h, 0); SetRow(h, 2); SetColumnSpan(h, 3); RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Children.Add(h); }
        UpdateReset();
        slider.ValueChanged += (_, _) => { if (!silent) exact = null; value.Text = fmt(slider.Value); value.BorderBrush = Ui.Line; UpdateReset(); if (!silent) Changed?.Invoke(); };
    }

    void Commit()
    {
        var v = NumberInput.Parse(value.Text, percent);
        if (v == null || v < slider.Minimum - 1e-9 || v > hardMax + 1e-9)
        {
            value.BorderBrush = Ui.Err;     // flagged, then put back: the engine keeps the previous value
            value.ToolTip = Loc.T("slider.invalid", fmt(slider.Minimum), fmt(hardMax));
            value.Text = fmt(Value); return;
        }
        value.ToolTip = Loc.T("slider.type"); value.BorderBrush = Ui.Line;
        double x = Math.Clamp(v.Value, slider.Minimum, hardMax);
        if (Math.Abs(x - Value) < 1e-12) { value.Text = fmt(x); return; }
        silent = true;
        try
        {
            slider.Maximum = Math.Clamp(Math.Max(baseMax, x), baseMax, hardMax);
            slider.Value = Math.Clamp(x, slider.Minimum, slider.Maximum);
            exact = Math.Abs(slider.Value - x) > 1e-12 ? x : null;       // a typed value between two ticks is kept as typed
            value.Text = fmt(x); UpdateReset();
        }
        finally { silent = false; }
        Changed?.Invoke();
    }

    void UpdateReset() { bool atDefault = Math.Abs(Value - defaultValue) < 1e-9; reset.IsEnabled = !atDefault; reset.Opacity = atDefault ? .35 : 1; }

    /// <summary>The value in force. A value loaded from a profile (or typed) keeps its exact number until the user moves the slider (the tick grid never rounds it).</summary>
    public double Value => exact ?? slider.Value;
    /// <summary>Shows a value without raising Changed. A value beyond the usual range (an imported profile) widens the track up to the engine's limit instead of being cut.</summary>
    public void SetSilently(double v)
    {
        silent = true;
        try
        {
            slider.Maximum = Math.Clamp(Math.Max(baseMax, v), baseMax, hardMax);
            slider.Value = Math.Clamp(v, slider.Minimum, slider.Maximum);
            exact = v >= slider.Minimum && v <= slider.Maximum && slider.Value != v ? v : null;        // bit-exact: a loaded value is never nudged by the tick grid
            value.Text = fmt(v >= slider.Minimum && v <= slider.Maximum ? v : slider.Value); value.BorderBrush = Ui.Line; UpdateReset();
        }
        finally { silent = false; }
    }
}

/// <summary>Row of selectable chips (a radio group). The chosen chip is highlighted, the others are greyed. Index -1 greys them all
/// (used when the value is set somewhere else, e.g. the advanced shape options). Raises Picked only for user clicks; Select() is silent.</summary>
internal sealed class ChipSelector : Grid
{
    readonly List<(Border Box, TextBlock Text)> chips = [];
    int selected = -1;
    public event Action<int>? Picked;
    public int Selected => selected;

    public ChipSelector(IReadOnlyList<string> items, int columns)
    {
        Margin = new Thickness(0, 2, 0, 6);
        columns = Math.Max(1, Math.Min(columns, items.Count));
        for (int c = 0; c < columns; c++) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < (items.Count + columns - 1) / columns; r++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < items.Count; i++)
        {
            int index = i;
            var text = new TextBlock
            {
                Text = items[i], FontSize = 13, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var box = new Border
            {
                CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5), Padding = new Thickness(6, 8, 6, 8),
                Margin = new Thickness(0, 0, i % columns == columns - 1 ? 0 : 6, 6), Child = text, Cursor = System.Windows.Input.Cursors.Hand,
            };
            void Pick() { if (IsEnabled && index != selected) { selected = index; Paint(); Picked?.Invoke(index); } }
            box.Focusable = true; System.Windows.Input.KeyboardNavigation.SetIsTabStop(box, true);
            System.Windows.Automation.AutomationProperties.SetName(box, items[i]);
            box.KeyDown += (_, e) =>
            {
                if (e.Key is System.Windows.Input.Key.Space or System.Windows.Input.Key.Enter) { Pick(); e.Handled = true; }
                else if (e.Key is System.Windows.Input.Key.Right or System.Windows.Input.Key.Down && index + 1 < chips.Count) { chips[index + 1].Box.Focus(); e.Handled = true; }
                else if (e.Key is System.Windows.Input.Key.Left or System.Windows.Input.Key.Up && index > 0) { chips[index - 1].Box.Focus(); e.Handled = true; }
            };
            box.MouseLeftButtonUp += (_, _) => Pick();
            box.MouseEnter += (_, _) => { if (index != selected && IsEnabled) box.BorderBrush = Ui.Muted; };
            box.MouseLeave += (_, _) => Paint();
            SetColumn(box, i % columns); SetRow(box, i / columns);
            Children.Add(box); chips.Add((box, text));
        }
        IsEnabledChanged += (_, _) => Paint();
        Paint();
    }

    /// <summary>Selects a chip without raising Picked (-1 = none, all greyed).</summary>
    public void Select(int index) { selected = index; Paint(); }

    void Paint()
    {
        for (int i = 0; i < chips.Count; i++)
        {
            bool on = i == selected;
            var (box, text) = chips[i];
            box.Background = on ? Ui.AccentDark : Ui.Panel2;
            box.BorderBrush = on ? Ui.Accent : Ui.Line;
            text.Foreground = on ? Ui.Accent : Ui.Muted;
            text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            box.Opacity = IsEnabled ? 1 : .5;
        }
    }
}
