using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using APath = Avalonia.Controls.Shapes.Path;
using AEllipse = Avalonia.Controls.Shapes.Ellipse;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaiBasaltTray.UI;

/// <summary>Главное окно: боковая навигация + страницы.</summary>
public sealed class MainWindow : Window
{
    private readonly TrayApp _app;
    private readonly Dictionary<PageId, Button> _nav = new();
    private readonly Dictionary<PageId, PageBase> _pages = new();
    private readonly Grid _content;
    private Ellipse _statusDot = null!;
    private TextBlock _statusLine1 = null!;
    private TextBlock _statusLine2 = null!;
    private bool _allowClose;

    public PageId CurrentPage { get; private set; } = PageId.Dashboard;

    public MainWindow(TrayApp app)
    {
        _app = app;
        Title = "Pai Basalt Tray";
        Width = 1080;
        Height = 772;
        MinWidth = 960;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UiTheme.BgBrush;
        try { Icon = TrayIconRenderer.GetIcon(IconState.Busy, 64); } catch { }

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("214,*") };

        // ---------- сайдбар ----------
        var sidebar = new Border
        {
            Background = UiTheme.SurfaceBrush,
            BorderBrush = new SolidColorBrush(UiTheme.Line),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = BuildSidebar(),
        };
        Grid.SetColumn(sidebar, 0);
        root.Children.Add(sidebar);

        // ---------- контент ----------
        _content = new Grid { Margin = new Thickness(26, 18, 20, 18) };
        foreach (PageId id in Enum.GetValues<PageId>())
        {
            PageBase page = id switch
            {
                PageId.Dashboard => new DashboardPage(_app),
                PageId.Chat => new ChatPage(_app),
                PageId.Models => new ModelsPage(_app),
                PageId.Settings => new SettingsPage(_app),
                PageId.Updates => new UpdatesPage(_app),
                PageId.Log => new LogPage(_app),
                _ => throw new ArgumentOutOfRangeException(nameof(id)),
            };
            page.IsVisible = false;
            _pages[id] = page;
            _content.Children.Add(page);
        }
        Grid.SetColumn(_content, 1);
        root.Children.Add(_content);

        Content = root;

        _app.Server.Changed += UpdateSideStatus;
        _app.ConfigChanged += UpdateSideStatus;
        UpdateSideStatus();
        Navigate(PageId.Dashboard);
    }

    private Control BuildSidebar()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto") };

        // лого
        var logoRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(22, 24, 12, 22) };
        logoRow.Children.Add(new APath
        {
            Data = HexagonGeometry(15),
            Fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.Parse("#FFB547"), 0),
                    new GradientStop(Color.Parse("#F2662B"), 1),
                },
            },
            Width = 30, Height = 30, Stretch = Stretch.None,
        });
        var logoTxt = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        logoTxt.Children.Add(Ui.Text("Pai Basalt", size: 15, weight: FontWeight.Bold));
        logoTxt.Children.Add(Ui.Text(L.T("logo.sub"), size: 11, fg: UiTheme.Text3Brush));
        logoRow.Children.Add(logoTxt);
        Grid.SetRow(logoRow, 0);
        grid.Children.Add(logoRow);

        // навигация
        var nav = new StackPanel { Spacing = 2, Margin = new Thickness(8, 0) };
        var items = new (PageId id, string text)[]
        {
            (PageId.Dashboard, L.T("nav.dashboard")),
            (PageId.Chat, L.T("nav.chat")),
            (PageId.Models, L.T("tray.models")),
            (PageId.Settings, L.T("nav.settings")),
            (PageId.Updates, L.T("nav.updates")),
            (PageId.Log, L.T("nav.log")),
        };
        foreach (var (id, text) in items)
        {
            var b = Ui.Btn(text, "btn nav", () => Navigate(id));
            _nav[id] = b;
            nav.Children.Add(b);
        }
        Grid.SetRow(nav, 1);
        grid.Children.Add(nav);

        // статус
        var status = new Border
        {
            BorderBrush = new SolidColorBrush(UiTheme.Line),
            BorderThickness = new Thickness(1, 1, 1, 0),
            Padding = new Thickness(18, 12, 12, 14),
            Margin = new Thickness(0, 0, 0, 0),
            Child = BuildStatus(),
        };
        Grid.SetRow(status, 2);
        grid.Children.Add(status);

        // явный выход из приложения (окно с крестиком по умолчанию сворачивается в трей)
        var exit = Ui.Btn(L.T("tray.exit"), "btn", () => _app.ExitApp());
        exit.HorizontalAlignment = HorizontalAlignment.Stretch;
        exit.Margin = new Thickness(8, 0, 8, 10);
        ToolTip.SetTip(exit, L.T("tray.exitHint"));
        Grid.SetRow(exit, 3);
        grid.Children.Add(exit);
        return grid;
    }

    private Control BuildStatus()
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        _statusDot = new AEllipse { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Fill = UiTheme.Text3Brush };
        Grid.SetColumn(_statusDot, 0);
        row.Children.Add(_statusDot);
        var texts = new StackPanel { Spacing = 1 };
        _statusLine1 = Ui.Text("", size: 12.5, weight: FontWeight.SemiBold);
        _statusLine2 = Ui.Text("", size: 11, fg: UiTheme.Text3Brush);
        texts.Children.Add(_statusLine1);
        texts.Children.Add(_statusLine2);
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        return row;
    }

    private static Geometry HexagonGeometry(float r)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (int i = 0; i < 6; i++)
            {
                double a = Math.PI / 180.0 * (60 * i - 90);
                var p = new Point(r + r * Math.Cos(a), r + r * Math.Sin(a));
                if (i == 0) ctx.BeginFigure(p, true);
                else ctx.LineTo(p);
            }
            ctx.EndFigure(true);
        }
        return geo;
    }

    public void Navigate(PageId page)
    {
        CurrentPage = page;
        foreach (var kv in _nav) kv.Value.Classes.Set("active", kv.Key == page);
        foreach (var kv in _pages) kv.Value.IsVisible = kv.Key == page;
        if (_pages.TryGetValue(page, out var ctrl))
        {
            try { ctrl.OnNavigatedTo(); } catch { }
        }
    }

    private void UpdateSideStatus()
    {
        var s = _app.Server.Snapshot;
        var state = TrayApp.ComputeIconState(s);
        _statusDot.Fill = new SolidColorBrush(TrayIconRenderer.ColorOf(state));
        Ui.SetText(_statusLine1, "Pai Basalt Tray · " + TrayApp.ShortState(s));
        var ver = _app.Settings.Version;
        Ui.SetText(_statusLine2, (string.IsNullOrEmpty(ver) ? "" : $"v{ver} · ") + $"{_app.Config.ConnectHost}:{_app.Config.Port}");
    }

    public void CloseForRebuild()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_app.IsExiting || _allowClose)
        {
            base.OnClosing(e);
            return;
        }
        e.Cancel = true;
        if (_app.Settings.MinimizeToTrayOnClose)
        {
            Hide();
            if (_app.Settings.Notifications && !_minimizedHintShown)
            {
                _minimizedHintShown = true;
                _app.ShowBalloon("Pai Basalt Tray", L.T("tray.minimized"));
            }
        }
        else
        {
            _app.ExitApp();
        }
        base.OnClosing(e);
    }

    private static bool _minimizedHintShown;
}
