using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace PaiBasaltTray.UI;

/// <summary>Небольшое всплывающее уведомление в правом нижнем углу (замена трей-балунов).</summary>
public static class Toast
{
    private static readonly List<Window> Open = new();

    public static void Show(string title, string text, bool error = false)
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeight.SemiBold));
        stack.Children.Add(Ui.Text(text, size: 12.5, fg: UiTheme.Text2Brush, wrap: true));
        var border = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#171C22")),
            BorderBrush = new SolidColorBrush(error ? UiTheme.ErrCol : Color.Parse("#2A333C")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10),
            Width = 360,
            Child = stack,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 24, OffsetY = 6, Color = Color.FromArgb(120, 0, 0, 0) }),
        };
        var win = new Window
        {
            SystemDecorations = SystemDecorations.None,
            ShowInTaskbar = false,
            CanResize = false,
            Topmost = true,
            ShowActivated = false,
            SizeToContent = SizeToContent.Height,
            Width = 360,
            Background = Brushes.Transparent,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            Content = border,
        };
        win.PointerPressed += (_, _) => win.Close();
        Open.Add(win);
        win.Closed += (_, _) => Open.Remove(win);
        win.Show();

        var screen = win.Screens.Primary;
        if (screen != null)
        {
            var scale = screen.Scaling;
            var wa = screen.WorkingArea;
            int offset = 12 + Open.IndexOf(win) * 92;
            double h = win.Bounds.Height > 10 ? win.Bounds.Height : 74;
            win.Position = new PixelPoint(
                wa.Right - (int)(360 * scale) - 12,
                wa.Bottom - (int)(h * scale) - offset);
        }
        DispatcherTimer.RunOnce(() =>
        {
            try { win.Close(); } catch { }
        }, TimeSpan.FromSeconds(7));
    }
}
