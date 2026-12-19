using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaiBasaltTray.UI;

/// <summary>Базовый класс страницы: заголовок + прокручиваемый стек карточек.</summary>
public abstract class PageBase : UserControl
{
    protected TrayApp App { get; }
    protected StackPanel Stack { get; } = new() { Spacing = 14 };
    protected ScrollViewer Scroller { get; }

    protected PageBase(TrayApp app)
    {
        App = app;
        Scroller = new ScrollViewer
        {
            Padding = new Avalonia.Thickness(0, 0, 8, 0),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = Stack,
        };
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var header = Ui.HeaderPanel(TitleText, SubtitleText);
        Grid.SetRow(header, 0);
        Grid.SetRow(Scroller, 1);
        grid.Children.Add(header);
        grid.Children.Add(Scroller);
        Content = grid;
    }

    protected abstract string TitleText { get; }
    protected abstract string SubtitleText { get; }

    public virtual void OnNavigatedTo() { }

    protected static Grid TableHeader(params (string text, GridLength width)[] cols)
    {
        var g = new Grid { Margin = new Avalonia.Thickness(6, 0, 6, 4) };
        for (int i = 0; i < cols.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(cols[i].width));
            var c = Ui.Caption(cols[i].text);
            Grid.SetColumn(c, i);
            c.Margin = new Avalonia.Thickness(i == 0 ? 0 : 8, 0, 0, 0);
            g.Children.Add(c);
        }
        return g;
    }

    protected static TextBlock Cell(string text, bool secondary = false, bool mono = false)
    {
        var t = Ui.Text(text, size: 13, fg: secondary ? UiTheme.Text2Brush : UiTheme.TextBrush);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.Margin = new Avalonia.Thickness(8, 0, 0, 0);
        if (mono) t.FontFamily = UiTheme.MonoFont;
        return t;
    }
}
