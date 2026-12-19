using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaiBasaltTray.UI;

/// <summary>Палитра (как в веб-консоли Basalt) и фабрики контролов Avalonia.</summary>
public static class UiTheme
{
    public static readonly Color Bg = Color.Parse("#090B0D");
    public static readonly Color Surface = Color.Parse("#0C0F12");
    public static readonly Color Surface2 = Color.Parse("#12161A");
    public static readonly Color Raised = Color.Parse("#1E252B");
    public static readonly Color Line = Color.Parse("#1A2026");
    public static readonly Color TextCol = Color.Parse("#E9ECEE");
    public static readonly Color Text2Col = Color.Parse("#A7B0B8");
    public static readonly Color Text3Col = Color.Parse("#7E8993");
    public static readonly Color Ember = Color.Parse("#F2662B");
    public static readonly Color EmberHot = Color.Parse("#FFB547");
    public static readonly Color AccentCol = Color.Parse("#FF7A3D");
    public static readonly Color OkCol = Color.Parse("#A3B84B");
    public static readonly Color WarnCol = Color.Parse("#E9C341");
    public static readonly Color ErrCol = Color.Parse("#D93A5B");
    public static readonly Color InfoCol = Color.Parse("#6E9CC9");

    public static readonly IBrush BgBrush = new SolidColorBrush(Bg);
    public static readonly IBrush SurfaceBrush = new SolidColorBrush(Surface);
    public static readonly IBrush Surface2Brush = new SolidColorBrush(Surface2);
    public static readonly IBrush RaisedBrush = new SolidColorBrush(Raised);
    public static readonly IBrush TextBrush = new SolidColorBrush(TextCol);
    public static readonly IBrush Text2Brush = new SolidColorBrush(Text2Col);
    public static readonly IBrush Text3Brush = new SolidColorBrush(Text3Col);
    public static readonly IBrush EmberBrush = new SolidColorBrush(Ember);
    public static readonly IBrush OkBrush = new SolidColorBrush(OkCol);
    public static readonly IBrush WarnBrush = new SolidColorBrush(WarnCol);
    public static readonly IBrush ErrBrush = new SolidColorBrush(ErrCol);
    public static readonly IBrush InfoBrush = new SolidColorBrush(InfoCol);
    public static readonly IBrush AccentBrush = new SolidColorBrush(AccentCol);

    public static readonly FontFamily MonoFont = new("Consolas,DejaVu Sans Mono,Liberation Mono,Menlo,monospace");
}

/// <summary>Фабрики контролов с классами из App.axaml.</summary>
public static class Ui
{
    public static TextBlock Text(string text, string? cls = null, double? size = null, IBrush? fg = null, FontWeight? weight = null, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (cls != null) t.Classes.Add(cls);
        if (size != null) t.FontSize = size.Value;
        if (fg != null) t.Foreground = fg;
        if (weight != null) t.FontWeight = weight.Value;
        return t;
    }

    public static TextBlock Caption(string text) => Text(text, "caption");
    public static TextBlock Title(string text) => Text(text, "h1");
    public static TextBlock Sub(string text) => Text(text, "sub", wrap: true);
    public static TextBlock Muted(string text, bool wrap = false) => Text(text, "muted", wrap: wrap);
    public static TextBlock Small(string text, bool wrap = false) => Text(text, "small", wrap: wrap);

    public static Border Card(Control child, string? caption = null)
    {
        var stack = new StackPanel { Spacing = 12 };
        if (caption != null) stack.Children.Add(Caption(caption));
        stack.Children.Add(child);
        return new Border { Classes = { "card" }, Child = stack };
    }

    public static Border CardRaw(Control child)
    {
        return new Border { Classes = { "card" }, Child = child };
    }

    public static Button Btn(string text, string cls = "btn", Action? onClick = null, double? minWidth = null)
    {
        var b = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Center };
        foreach (var c in cls.Split(' ', StringSplitOptions.RemoveEmptyEntries)) b.Classes.Add(c);
        if (minWidth != null) b.MinWidth = minWidth.Value;
        if (onClick != null) b.Click += (_, _) => onClick();
        return b;
    }

    public static Button PrimaryBtn(string text, Action onClick, double? minWidth = null) => Btn(text, "btn primary", onClick, minWidth);
    public static Button DangerBtn(string text, Action onClick, double? minWidth = null) => Btn(text, "btn danger", onClick, minWidth);
    public static Button LinkBtn(string text, Action onClick) => Btn(text, "btn link", onClick);

    public static TextBox Input(string value = "", string? placeholder = null, bool password = false, string? cls = null)
    {
        var tb = new TextBox { Text = value ?? "", PasswordChar = password ? '●' : '\0', RevealPassword = false };
        if (placeholder != null) tb.Watermark = placeholder;
        if (cls != null) foreach (var c in cls.Split(' ', StringSplitOptions.RemoveEmptyEntries)) tb.Classes.Add(c);
        return tb;
    }

    public static ComboBox Combo(IEnumerable<string> items, int selected = 0)
    {
        var cb = new ComboBox();
        foreach (var i in items) cb.Items.Add(i);
        if (cb.ItemCount > 0) cb.SelectedIndex = Math.Clamp(selected, 0, cb.ItemCount - 1);
        return cb;
    }

    public static ToggleSwitch Toggle(bool isChecked, Action<bool>? changed = null)
    {
        var t = new ToggleSwitch { IsChecked = isChecked };
        if (changed != null) t.IsCheckedChanged += (_, _) => changed(t.IsChecked == true);
        return t;
    }

    /// <summary>Строка «подпись — элемент справа» (настройки).</summary>
    public static Grid Row(string label, string? hint, Control right)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 3) };
        var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Text(label, size: 14));
        if (!string.IsNullOrEmpty(hint)) texts.Children.Add(Small(hint));
        g.Children.Add(texts);
        right.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }

    /// <summary>Строка «подпись слева — поле справа».</summary>
    public static Grid FieldRow(string label, Control input, params Control[] extra)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("180,*"), Margin = new Thickness(0, 3) };
        var lbl = Text(label, size: 13.5, fg: UiTheme.Text2Brush);
        lbl.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(lbl);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        // поле растягивается: кладём в Grid-обёртку с шириной
        var host = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(input, 0);
        host.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        foreach (var e in extra) buttons.Children.Add(e);
        Grid.SetColumn(buttons, 1);
        host.Children.Add(buttons);
        Grid.SetColumn(host, 1);
        g.Children.Add(host);
        return g;
    }

    public static Border Tile(string caption, out TextBlock value, out TextBlock sub, out ProgressBar? bar)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(Caption(caption));
        value = Text("—", "value");
        stack.Children.Add(value);
        sub = Text("", size: 12, fg: UiTheme.Text3Brush);
        stack.Children.Add(sub);
        ProgressBar? pb = null;
        pb = new ProgressBar { Minimum = 0, Maximum = 1, Height = 5, IsVisible = false, Margin = new Thickness(0, 4, 0, 0) };
        stack.Children.Add(pb);
        bar = pb;
        return new Border { Classes = { "tile" }, Child = stack };
    }

    public static void SetText(TextBlock tb, string text)
    {
        if (tb.Text != text) tb.Text = text;
    }

    public static void SetFg(TextBlock tb, IBrush brush)
    {
        if (!ReferenceEquals(tb.Foreground, brush)) tb.Foreground = brush;
    }

    public static Panel HeaderPanel(string title, string subtitle)
    {
        var sp = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 14) };
        sp.Children.Add(Title(title));
        sp.Children.Add(Sub(subtitle));
        return sp;
    }
}
