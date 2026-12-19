using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaiBasaltTray.UI;

public enum MsgButtons { Ok, OkCancel, YesNo }

/// <summary>Модальные диалоги сообщений (аналог MessageBox): тёмное окно с кнопками.</summary>
public static class MsgBox
{
    public static async Task<bool> ConfirmAsync(Window? owner, string title, string text)
    {
        return await ShowAsync(owner, title, text, MsgButtons.YesNo, true) == true;
    }

    public static async Task InfoAsync(Window? owner, string title, string text)
    {
        await ShowAsync(owner, title, text, MsgButtons.Ok, false);
    }

    public static async Task<bool?> ShowAsync(Window? owner, string title, string text, MsgButtons buttons = MsgButtons.Ok, bool danger = false)
    {
        var win = new Window
        {
            Title = title,
            Width = 500,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(UiTheme.Bg),
            MinHeight = 140,
        };
        bool? result = null;
        var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (buttons == MsgButtons.Ok)
        {
            var ok = Ui.PrimaryBtn("OK", () => { result = true; win.Close(); }, 110);
            btnPanel.Children.Add(ok);
        }
        else if (buttons == MsgButtons.OkCancel)
        {
            btnPanel.Children.Add(Ui.Btn(L.T("common.cancel"), "btn", () => { result = false; win.Close(); }, 110));
            btnPanel.Children.Add(Ui.PrimaryBtn("OK", () => { result = true; win.Close(); }, 110));
        }
        else
        {
            btnPanel.Children.Add(Ui.Btn(L.T("common.no"), "btn", () => { result = false; win.Close(); }, 110));
            btnPanel.Children.Add(danger
                ? Ui.DangerBtn(L.T("common.yes"), () => { result = true; win.Close(); }, 110)
                : Ui.PrimaryBtn(L.T("common.yes"), () => { result = true; win.Close(); }, 110));
        }
        var body = new StackPanel { Spacing = 16, Margin = new Thickness(22, 20, 22, 20) };
        body.Children.Add(Ui.Text(title, size: 16, weight: FontWeight.SemiBold, wrap: true));
        body.Children.Add(Ui.Text(text, size: 13.5, fg: UiTheme.Text2Brush, wrap: true));
        body.Children.Add(btnPanel);
        win.Content = body;
        win.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape) { result = false; win.Close(); }
            else if (e.Key == Avalonia.Input.Key.Enter) { result = true; win.Close(); }
        };
        var tcs = new TaskCompletionSource<bool?>();
        win.Closed += (_, _) => tcs.TrySetResult(result);
        if (owner != null && owner.IsVisible) await win.ShowDialog(owner);
        else win.Show();
        return await tcs.Task;
    }
}
