using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PaiBasaltTray.UI;

/// <summary>Страница «Обновления»: проверка релизов на GitHub, загрузка и установка новой версии.</summary>
public sealed class UpdatesPage : PageBase
{
    private readonly TextBlock _lblInstalled, _lblLatest, _lblStatus, _lblDir, _lblProgress;
    private readonly Button _btnCheck, _btnInstall, _lnkRelease;
    private readonly ToggleSwitch _tgDeleteOld, _tgRestart;
    private readonly ProgressBar _progress;
    private readonly TextBox _txtNotes;

    private bool _busy;
    private bool _autoChecked;

    protected override string TitleText => L.T("nav.updates");
    protected override string SubtitleText => L.T("upd.sub");

    public UpdatesPage(TrayApp app) : base(app)
    {
        _lblInstalled = Ui.Text("", size: 20, weight: FontWeight.Bold);
        _lblLatest = Ui.Text("", size: 14, fg: UiTheme.Text2Brush);
        _lblDir = Ui.Text("", size: 11.5, fg: UiTheme.Text3Brush);
        _lblDir.TextTrimming = TextTrimming.CharacterEllipsis;
        _lblDir.TextAlignment = TextAlignment.Right;
        _lblDir.VerticalAlignment = VerticalAlignment.Center;
        var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        titleRow.Children.Add(_lblInstalled);
        Grid.SetColumn(_lblDir, 1);
        titleRow.Children.Add(_lblDir);

        _lblStatus = Ui.Text("", size: 12.5, fg: UiTheme.Text2Brush, wrap: true);

        _btnCheck = Ui.Btn(L.T("upd.btn.check"), "btn", async () => await CheckAsync());
        _btnInstall = Ui.PrimaryBtn(L.T("upd.btn.install"), async () => await InstallAsync());
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        btnRow.Children.Add(_btnCheck);
        btnRow.Children.Add(_btnInstall);

        _tgDeleteOld = Ui.Toggle(false);
        _tgRestart = Ui.Toggle(true);
        var tg1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        tg1.Children.Add(Ui.Text(L.T("upd.tg.deleteOld"), size: 12.5, fg: UiTheme.Text2Brush));
        tg1.Children.Add(_tgDeleteOld);
        var tg2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        tg2.Children.Add(Ui.Text(L.T("upd.tg.restart"), size: 12.5, fg: UiTheme.Text2Brush));
        tg2.Children.Add(_tgRestart);
        var tgRow = new WrapPanel { Orientation = Orientation.Horizontal };
        tg1.Margin = new Thickness(0, 0, 24, 0);
        tgRow.Children.Add(tg1);
        tgRow.Children.Add(tg2);

        _progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8 };
        _lblProgress = Ui.Text("", size: 12, fg: UiTheme.Text2Brush, wrap: true);

        var head = new StackPanel { Spacing = 10 };
        head.Children.Add(titleRow);
        head.Children.Add(_lblLatest);
        head.Children.Add(_lblStatus);
        head.Children.Add(btnRow);
        head.Children.Add(tgRow);
        head.Children.Add(_progress);
        head.Children.Add(_lblProgress);
        Stack.Children.Add(Ui.CardRaw(head));

        _txtNotes = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            MinHeight = 200,
            Text = L.T("upd.notes.placeholder"),
        };
        _lnkRelease = Ui.LinkBtn(L.T("upd.notes.open"), () =>
        {
            var url = App.Updater.Latest?.HtmlUrl;
            if (!string.IsNullOrEmpty(url)) App.OpenUrl(url);
        });
        var notesHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        notesHeader.Children.Add(Ui.Caption(L.T("upd.notes.caption")));
        Grid.SetColumn(_lnkRelease, 1);
        notesHeader.Children.Add(_lnkRelease);
        var notes = new StackPanel { Spacing = 8 };
        notes.Children.Add(notesHeader);
        notes.Children.Add(_txtNotes);
        Stack.Children.Add(Ui.CardRaw(notes));

        RefreshLabels();
    }

    public override void OnNavigatedTo()
    {
        RefreshLabels();
        var last = App.Updater.LastCheckedUtc;
        if (!_busy && (!_autoChecked || last == null || DateTime.UtcNow - last.Value > TimeSpan.FromMinutes(10)))
        {
            _autoChecked = true;
            _ = CheckAsync();
        }
    }

    // ------------------------------------------------------------------ логика

    private void RefreshLabels()
    {
        var installed = App.Settings.Version;
        bool hasServer = !string.IsNullOrEmpty(App.Settings.ServerDir) && File.Exists(App.Settings.ExePath);
        Ui.SetText(_lblInstalled, string.IsNullOrEmpty(installed)
            ? (hasServer ? L.T("upd.installed", "?") : L.T("upd.notInstalled"))
            : L.T("upd.installed", installed));
        Ui.SetText(_lblDir, string.IsNullOrEmpty(App.Settings.ServerDir) ? "" : L.T("upd.dir", App.Settings.ServerDir));

        var rel = App.Updater.Latest;
        if (rel == null)
        {
            Ui.SetText(_lblLatest, L.T("upd.latestNever"));
            if (!_busy && string.IsNullOrEmpty(_lblStatus.Text)) Ui.SetText(_lblStatus, L.T("upd.pressCheck"));
            _btnInstall.IsEnabled = false;
            return;
        }
        var pub = rel.PublishedAt == DateTime.MinValue ? "" : L.T("upd.published", rel.PublishedAt);
        Ui.SetText(_lblLatest, L.T("upd.latest", rel.Version, pub));
        _btnInstall.IsEnabled = !_busy && rel.Asset != null && Updater.IsNewer(rel.Version, installed);

        if (_busy) return;
        if (rel.Asset == null)
            Ui.SetText(_lblStatus, L.T("upd.noAsset"));
        else if (Updater.IsNewer(rel.Version, installed))
            Ui.SetText(_lblStatus, string.IsNullOrEmpty(installed)
                ? L.T("upd.availableNew", rel.Version, rel.Asset.Name, ModelStore.FormatBytes(rel.Asset.Size))
                : L.T("upd.available", installed, rel.Version, rel.Asset.Name, ModelStore.FormatBytes(rel.Asset.Size)));
        else
            Ui.SetText(_lblStatus, L.T("upd.latestInstalled"));

        if (!string.IsNullOrEmpty(rel.Body))
            _txtNotes.Text = rel.Body.Replace("\r\n", "\n");
    }

    private async Task<string?> PickFolderAsync(string title, string initial)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage == null) return null;
        IStorageFolder? start = null;
        try { if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial)) start = await storage.TryGetFolderFromPathAsync(initial); } catch { }
        var res = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        if (res.Count == 0) return null;
        return res[0].TryGetLocalPath() ?? res[0].Path.LocalPath;
    }

    private async Task CheckAsync()
    {
        if (_busy) return;
        _btnCheck.IsEnabled = false;
        Ui.SetText(_lblStatus, L.T("upd.checking"));
        try
        {
            var rel = await App.Updater.CheckAsync();
            if (rel == null)
            {
                Ui.SetText(_lblStatus, App.Updater.LastError ?? L.T("upd.checkFailed"));
                return;
            }
            RefreshLabels();
            if (Updater.IsNewer(rel.Version, App.Settings.Version))
                App.NotifyUpdateAvailable(rel);
        }
        finally
        {
            _btnCheck.IsEnabled = true;
        }
    }

    private async Task InstallAsync()
    {
        if (_busy) return;
        var rel = App.Updater.Latest;
        if (rel?.Asset == null) return;
        if (!Updater.IsNewer(rel.Version, App.Settings.Version))
        {
            await MsgBox.InfoAsync(App.ActiveOwner, "Pai Basalt Tray", L.T("upd.latestInstalled"));
            return;
        }
        var asset = rel.Asset;
        bool hasServer = !string.IsNullOrEmpty(App.Settings.ServerDir) && File.Exists(App.Settings.ExePath);
        string? parent = null;
        if (hasServer)
        {
            parent = Path.GetDirectoryName(App.Settings.ServerDir.TrimEnd('\\', '/')) ?? "";
            var ok = await App.ConfirmAsync(L.T("upd.confirmTitle"),
                L.T("upd.confirm", rel.Version, asset.Name, ModelStore.FormatBytes(asset.Size), parent, App.Settings.ServerDir));
            if (!ok) return;
        }
        else
        {
            // сервер ещё не установлен — спрашиваем, в какую папку его поставить
            parent = await PickFolderAsync(L.T("setup.installParent"), Platform.DefaultInstallParentDir);
            if (string.IsNullOrWhiteSpace(parent)) return;
            var ok = await App.ConfirmAsync(L.T("upd.confirmTitle"),
                L.T("upd.confirmInstall", rel.Version, asset.Name, ModelStore.FormatBytes(asset.Size), parent));
            if (!ok) return;
        }

        _busy = true;
        SetBusyUi(true);
        _progress.IsIndeterminate = true;
        Ui.SetText(_lblProgress, L.T("upd.prog.prepare"));
        var progress = new Progress<UpdateProgress>(p =>
        {
            if (p.Percent >= 0 && p.Percent <= 100)
            {
                _progress.IsIndeterminate = false;
                _progress.Value = p.Percent;
            }
            else
            {
                _progress.IsIndeterminate = true;
            }
            Ui.SetText(_lblProgress, p.Message);
        });
        try
        {
            var msg = await App.InstallUpdateAsync(rel, progress, _tgDeleteOld.IsChecked == true, _tgRestart.IsChecked == true, CancellationToken.None, parent);
            _progress.IsIndeterminate = false;
            _progress.Value = 100;
            Ui.SetText(_lblProgress, L.T("upd.prog.done"));
            await MsgBox.InfoAsync(App.ActiveOwner, hasServer ? L.T("upd.installedTitle") : L.T("upd.installDoneTitle"), msg);
        }
        catch (Exception ex)
        {
            _progress.IsIndeterminate = false;
            _progress.Value = 0;
            Ui.SetText(_lblProgress, L.T("upd.prog.error", ex.Message));
            await MsgBox.InfoAsync(App.ActiveOwner, "Pai Basalt Tray", L.T("upd.installFailed", ex.Message));
        }
        finally
        {
            _busy = false;
            SetBusyUi(false);
            _progress.IsIndeterminate = false;
            RefreshLabels();
        }
    }

    private void SetBusyUi(bool busy)
    {
        _btnCheck.IsEnabled = !busy;
        _btnInstall.IsEnabled = !busy;
        _tgDeleteOld.IsEnabled = !busy;
        _tgRestart.IsEnabled = !busy;
    }
}
