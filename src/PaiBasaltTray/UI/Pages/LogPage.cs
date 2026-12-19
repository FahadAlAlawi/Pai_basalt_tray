using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace PaiBasaltTray.UI;

/// <summary>Страница «Журнал»: хвост лог-файла сервера.</summary>
public sealed class LogPage : PageBase
{
    private readonly TextBlock _sub;
    private readonly SelectableTextBlock _box;
    private readonly ScrollViewer _scroll;
    private readonly ToggleSwitch _tgAuto;
    private readonly DispatcherTimer _timer;
    private string _lastText = "";

    protected override string TitleText => L.T("nav.log");
    protected override string SubtitleText => L.T("log.sub");

    public LogPage(TrayApp app) : base(app)
    {
        _sub = Ui.Text("", size: 11.5, fg: UiTheme.Text3Brush);
        _sub.TextTrimming = TextTrimming.CharacterEllipsis;
        _sub.VerticalAlignment = VerticalAlignment.Center;
        var refresh = Ui.Btn(L.T("log.refresh"), "btn", () => RefreshLog(true));
        var open = Ui.Btn(L.T("log.openNotepad"), "btn", () =>
        {
            try
            {
                var path = App.Settings.LogFile;
                if (!File.Exists(path))
                {
                    _ = MsgBox.InfoAsync(App.ActiveOwner, "Pai Basalt Tray", L.T("log.notCreated", path));
                    return;
                }
                if (Platform.IsWindows)
                    Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
                else
                    Process.Start(new ProcessStartInfo("xdg-open", path) { UseShellExecute = false });
            }
            catch (Exception ex) { App.ShowError(L.T("log.errOpen"), ex.Message); }
        });
        _tgAuto = Ui.Toggle(true);
        var autoRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        autoRow.Children.Add(Ui.Text(L.T("log.auto"), size: 12.5, fg: UiTheme.Text2Brush));
        autoRow.Children.Add(_tgAuto);

        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 10) };
        toolbar.Children.Add(_sub);
        Grid.SetColumn(refresh, 1);
        toolbar.Children.Add(refresh);
        Grid.SetColumn(open, 2);
        toolbar.Children.Add(open);
        Grid.SetColumn(autoRow, 3);
        toolbar.Children.Add(autoRow);

        _box = new SelectableTextBlock
        {
            FontFamily = UiTheme.MonoFont,
            FontSize = 12,
            Foreground = UiTheme.Text2Brush,
            TextWrapping = TextWrapping.NoWrap,
        };
        _scroll = new ScrollViewer
        {
            Content = _box,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        // компактная раскладка: шапка страницы из PageBase уже есть; прячем внутренний заголовок,
        // чтобы не дублировать, и оставляем панель инструментов над журналом
        var compact = new StackPanel { Spacing = 8 };
        compact.Children.Add(toolbar);
        compact.Children.Add(Ui.CardRaw(_scroll));
        Stack.Children.Add(compact);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => { if (_tgAuto.IsChecked == true) RefreshLog(false); };
    }

    public override void OnNavigatedTo()
    {
        RefreshLog(true);
        _timer.Start();
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_lastText.Length > 0) _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    private void RefreshLog(bool force)
    {
        var path = App.Settings.LogFile;
        Ui.SetText(_sub, L.T("log.file", path));
        var text = App.LogTail(800, 512 * 1024);
        if (text == _lastText && !force) return;
        _lastText = text;
        _box.Text = text;
        Dispatcher.UIThread.Post(() => _scroll.ScrollToEnd(), DispatcherPriority.Background);
    }
}
