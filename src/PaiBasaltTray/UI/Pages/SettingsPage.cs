using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PaiBasaltTray.UI;

/// <summary>Страница «Настройки»: общие параметры, пути, сервер и движок basalt_config.json.</summary>
public sealed class SettingsPage : PageBase
{
    private ToggleSwitch _tgAutoStart = null!, _tgStartOnLaunch = null!, _tgStopOnExit = null!, _tgAutoRestart = null!,
        _tgMinToTray = null!, _tgCheckUpdates = null!, _tgNotify = null!, _tgResident = null!;
    private ComboBox _cmbLang = null!;
    private readonly List<string> _langCodes = new();

    private TextBlock _lblPyDeps = null!;
    private Button _btnPyDeps = null!;
    private int _pyDepsGen;
    private bool _pyDepsBusy;

    private TextBox _inServerDir = null!, _inPython = null!, _inModelsDir = null!, _inLog = null!;
    private TextBox _inHost = null!, _inPort = null!, _inKey = null!, _inVram = null!, _inIdle = null!;
    private Button _btnShowKey = null!, _btnSave = null!, _btnSaveRestart = null!;
    private TextBlock _lblSaved = null!, _lblServerHint = null!;

    private bool _loading, _saving, _keyHidden = true;

    protected override string TitleText => L.T("nav.settings");
    protected override string SubtitleText => L.T("set.sub");

    public SettingsPage(TrayApp app) : base(app)
    {
        BuildGeneralCard();
        BuildPathsCard();
        BuildServerCard();
        BuildEngineCard();
        BuildFooter();
        App.ConfigChanged += () => { if (!_saving && !_loading) LoadFromModel(); };
        LoadFromModel();
    }

    public override void OnNavigatedTo()
    {
        if (!_saving) LoadFromModel();
    }

    // ------------------------------------------------------------------ построение

    private static StackPanel CardStack(string caption)
    {
        var sp = new StackPanel { Spacing = 2 };
        sp.Children.Add(Ui.Caption(caption));
        sp.Children.Add(new Border { Height = 6 });
        return sp;
    }

    private void BuildGeneralCard()
    {
        _tgAutoStart = Ui.Toggle(false);
        _tgStartOnLaunch = Ui.Toggle(false);
        _tgStopOnExit = Ui.Toggle(false);
        _tgAutoRestart = Ui.Toggle(false);
        _tgMinToTray = Ui.Toggle(false);
        _tgCheckUpdates = Ui.Toggle(false);
        _tgNotify = Ui.Toggle(false);

        var stack = CardStack(L.T("set.gen.caption"));

        _cmbLang = new ComboBox { Width = 230 };
        _langCodes.Add("");
        _cmbLang.Items.Add(L.AutoName);
        foreach (var loc in L.Locales)
        {
            _langCodes.Add(loc.Code);
            _cmbLang.Items.Add(loc.Native);
        }
        _cmbLang.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            int idx = _cmbLang.SelectedIndex;
            if (idx < 0 || idx >= _langCodes.Count) return;
            var code = _langCodes[idx];
            Dispatcher.UIThread.Post(() => App.SetLanguage(code));
        };
        stack.Children.Add(Ui.Row(L.T("set.gen.language"), L.T("set.gen.languageHint"), _cmbLang));
        stack.Children.Add(Ui.Row(L.T("set.gen.autostart"), L.T("set.gen.autostartHint"), _tgAutoStart));
        stack.Children.Add(Ui.Row(L.T("set.gen.startOnLaunch"), null, _tgStartOnLaunch));
        stack.Children.Add(Ui.Row(L.T("set.gen.stopOnExit"), null, _tgStopOnExit));
        stack.Children.Add(Ui.Row(L.T("set.gen.autoRestart"), L.T("set.gen.autoRestartHint"), _tgAutoRestart));
        stack.Children.Add(Ui.Row(L.T("set.gen.minToTray"), null, _tgMinToTray));
        stack.Children.Add(Ui.Row(L.T("set.gen.checkUpdates"), null, _tgCheckUpdates));
        stack.Children.Add(Ui.Row(L.T("set.gen.notify"), L.T("set.gen.notifyHint"), _tgNotify));
        Stack.Children.Add(Ui.CardRaw(stack));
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

    private void BuildPathsCard()
    {
        _inServerDir = Ui.Input();
        _inPython = Ui.Input();
        _inModelsDir = Ui.Input();
        _inLog = Ui.Input();

        var btnFind = Ui.Btn(L.T("set.paths.find"), "btn", async () =>
        {
            var found = Platform.FindServerDir();
            if (found == null)
            {
                await App.ConfirmAsync("Pai Basalt Tray", L.T("set.paths.notFound"));
                return;
            }
            _inServerDir.Text = found;
            _inLog.Text = "";
            var py = Platform.DetectPythonDir();
            if (py != null) _inPython.Text = py;
            var md = Platform.DefaultModelsDir();
            if (Directory.Exists(md)) _inModelsDir.Text = md;
        });
        var btnBrowseServer = Ui.Btn(L.T("common.browse"), "btn", async () =>
        {
            var p = await PickFolderAsync(L.T("set.paths.pickFolder"), _inServerDir.Text ?? "");
            if (p != null) _inServerDir.Text = p;
        });
        var btnPython = Ui.Btn(L.T("set.paths.auto"), "btn", async () =>
        {
            var py = Platform.DetectPythonDir();
            _inPython.Text = py ?? "";
            if (py == null) await App.ConfirmAsync("Pai Basalt Tray", L.T("set.paths.pythonNotFound"));
        });
        var btnBrowseModels = Ui.Btn(L.T("common.browse"), "btn", async () =>
        {
            var p = await PickFolderAsync(L.T("set.paths.pickFolder"), _inModelsDir.Text ?? "");
            if (p != null) _inModelsDir.Text = p;
        });

        _lblPyDeps = Ui.Text("", size: 12.5, fg: UiTheme.Text2Brush, wrap: true);
        _lblPyDeps.VerticalAlignment = VerticalAlignment.Center;
        _btnPyDeps = Ui.Btn(L.T("check.pydepsInstall"), "btn", async () => await InstallPyDepsAsync());

        var stack = CardStack(L.T("set.paths.caption"));
        stack.Children.Add(Ui.FieldRow(L.T("set.paths.serverDir"), _inServerDir, btnFind, btnBrowseServer));
        stack.Children.Add(Ui.FieldRow(L.T("set.paths.python"), _inPython, btnPython));
        stack.Children.Add(Ui.FieldRow(L.T("check.pydeps"), _lblPyDeps, _btnPyDeps));
        stack.Children.Add(Ui.FieldRow(L.T("set.paths.modelsDir"), _inModelsDir, btnBrowseModels));
        stack.Children.Add(Ui.FieldRow(L.T("set.paths.log"), _inLog));
        stack.Children.Add(Ui.Small(L.T("set.paths.hint"), wrap: true));
        Stack.Children.Add(Ui.CardRaw(stack));
    }

    private void BuildServerCard()
    {
        _inHost = Ui.Input();
        _inPort = Ui.Input();
        _inKey = Ui.Input(password: true);

        _btnShowKey = Ui.Btn(L.T("set.srv.show"), "btn", () =>
        {
            _keyHidden = !_keyHidden;
            _inKey.PasswordChar = _keyHidden ? '●' : '\0';
            _btnShowKey.Content = _keyHidden ? L.T("set.srv.show") : L.T("set.srv.hide");
        });
        var btnCopyKey = Ui.Btn(L.T("set.srv.copy"), "btn", async () =>
        {
            try
            {
                var clip = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clip != null) await clip.SetTextAsync(_inKey.Text ?? "");
            }
            catch { }
        });
        var btnGenKey = Ui.Btn(L.T("set.srv.generate"), "btn", () =>
        {
            _inKey.Text = ServerController.NewApiKey();
            _keyHidden = false;
            _inKey.PasswordChar = '\0';
            _btnShowKey.Content = L.T("set.srv.hide");
        });

        _lblServerHint = Ui.Small("", wrap: true);

        var stack = CardStack(L.T("set.srv.caption"));
        stack.Children.Add(Ui.FieldRow(L.T("set.srv.host"), _inHost));
        stack.Children.Add(Ui.FieldRow(L.T("set.srv.port"), _inPort));
        stack.Children.Add(Ui.FieldRow(L.T("set.srv.key"), _inKey, _btnShowKey, btnCopyKey, btnGenKey));
        stack.Children.Add(_lblServerHint);
        Stack.Children.Add(Ui.CardRaw(stack));
    }

    private void BuildEngineCard()
    {
        _tgResident = Ui.Toggle(false);
        _inVram = Ui.Input();
        _inIdle = Ui.Input();

        var open = Ui.LinkBtn(L.T("set.eng.open"), () =>
        {
            try
            {
                var path = App.Settings.ConfigFile;
                if (!File.Exists(path)) return;
                if (Platform.IsWindows) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open", path) { UseShellExecute = false });
            }
            catch (Exception ex) { App.ShowError(L.T("set.eng.errOpen"), ex.Message); }
        });
        open.HorizontalAlignment = HorizontalAlignment.Left;

        var stack = CardStack(L.T("set.eng.caption"));
        stack.Children.Add(Ui.Row(L.T("set.eng.resident"), L.T("set.eng.residentHint"), _tgResident));
        stack.Children.Add(Ui.FieldRow("vram-reserve-mib", _inVram));
        stack.Children.Add(Ui.FieldRow(L.T("set.eng.idleUnload"), _inIdle));
        stack.Children.Add(Ui.Small(L.T("set.eng.hint"), wrap: true));
        stack.Children.Add(open);
        Stack.Children.Add(Ui.CardRaw(stack));
    }

    private void BuildFooter()
    {
        _btnSave = Ui.PrimaryBtn(L.T("common.save"), async () => await SaveAsync(false), 130);
        _btnSaveRestart = Ui.Btn(L.T("set.btn.saveRestart"), "btn", async () => await SaveAsync(true));
        _lblSaved = Ui.Text("", size: 12.5, fg: UiTheme.Text2Brush, wrap: true);
        _lblSaved.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 10 };
        row.Children.Add(_btnSave);
        Grid.SetColumn(_btnSaveRestart, 1);
        row.Children.Add(_btnSaveRestart);
        Grid.SetColumn(_lblSaved, 2);
        row.Children.Add(_lblSaved);
        Stack.Children.Add(new Border { Child = row, Margin = new Thickness(0, 4, 0, 0) });
    }

    // ------------------------------------------------------------------ модель → поля

    private void LoadFromModel()
    {
        _loading = true;
        try
        {
            var s = App.Settings;
            var cfg = App.Config;

            _tgAutoStart.IsChecked = s.AutoStartWithWindows;
            _tgStartOnLaunch.IsChecked = s.StartServerOnLaunch;
            _tgStopOnExit.IsChecked = s.StopServerOnExit;
            _tgAutoRestart.IsChecked = s.AutoRestartOnCrash;
            _tgMinToTray.IsChecked = s.MinimizeToTrayOnClose;
            _tgCheckUpdates.IsChecked = s.CheckUpdatesOnLaunch;
            _tgNotify.IsChecked = s.Notifications;

            int li = _langCodes.IndexOf(s.Language ?? "");
            _cmbLang.SelectedIndex = li >= 0 ? li : 0;

            _inServerDir.Text = s.ServerDir;
            _inPython.Text = s.PythonPath;
            _inModelsDir.Text = s.ModelsDir;
            _inLog.Text = s.LogPath;

            _inHost.Text = cfg.Host;
            _inPort.Text = cfg.Port.ToString();
            _inKey.Text = App.Server.ReadKey() ?? "";
            _keyHidden = true;
            _inKey.PasswordChar = '●';
            _btnShowKey.Content = L.T("set.srv.show");

            _tgResident.IsChecked = cfg.ResidentExperts;
            _inVram.Text = cfg.VramReserveMib?.ToString() ?? "";
            _inIdle.Text = cfg.IdleUnload?.ToString() ?? "";

            Ui.SetText(_lblServerHint, L.T("set.srv.hint", cfg.FilePath, s.KeyFile));
            Ui.SetText(_lblSaved, "");
        }
        finally { _loading = false; }
        _ = RefreshPyDepsAsync();
    }

    // ------------------------------------------------------------------ Python-пакеты сервера

    private async Task RefreshPyDepsAsync()
    {
        int gen = ++_pyDepsGen;
        var s = App.Settings;
        bool hasServer = !string.IsNullOrEmpty(s.ServerDir) && File.Exists(s.ExePath);
        if (!hasServer)
        {
            Ui.SetText(_lblPyDeps, L.T("check.pydepsNeedBasalt"));
            _btnPyDeps.IsEnabled = false;
            return;
        }
        _btnPyDeps.IsEnabled = false;
        Ui.SetText(_lblPyDeps, L.T("check.pydepsChecking"));
        var pyDir = Platform.PythonExists(s.PythonPath) ? s.PythonPath : Platform.DetectPythonDir() ?? "";
        PyDepsResult r;
        try { r = await PythonEnv.CheckAsync(s.ServerDir, pyDir); }
        catch (Exception ex)
        {
            if (gen == _pyDepsGen) { Ui.SetText(_lblPyDeps, L.T("setup.err", ex.Message)); _btnPyDeps.IsEnabled = !_pyDepsBusy; }
            return;
        }
        if (gen != _pyDepsGen) return;
        if (r.Ok) Ui.SetText(_lblPyDeps, L.T("check.pydepsOk", r.SourceLabel, r.Total, r.Total));
        else if (!r.HasPython) Ui.SetText(_lblPyDeps, L.T("check.pydepsNeedPython"));
        else if (r.Missing.Count > 0) Ui.SetText(_lblPyDeps, L.T("check.pydepsMissing", string.Join(", ", r.Missing)));
        else Ui.SetText(_lblPyDeps, L.T("check.pydepsWrong", string.Join("; ", r.Wrong)));
        _btnPyDeps.IsEnabled = !r.Ok && !_pyDepsBusy;
    }

    private async Task InstallPyDepsAsync()
    {
        if (_pyDepsBusy) return;
        _pyDepsBusy = true;
        _btnPyDeps.IsEnabled = false;
        var s = App.Settings;
        var pyDir = Platform.PythonExists(s.PythonPath) ? s.PythonPath : Platform.DetectPythonDir() ?? "";
        Ui.SetText(_lblPyDeps, L.T("check.pydepsWorking"));
        try
        {
            var (ok, err) = await PythonEnv.InstallAsync(App.Http, s.ServerDir, pyDir,
                line => Dispatcher.UIThread.Post(() => { if (_pyDepsBusy) Ui.SetText(_lblPyDeps, L.T("check.pydepsWorking") + " " + line); }),
                CancellationToken.None);
            if (!ok && err != null) Ui.SetText(_lblPyDeps, L.T("setup.err", err));
        }
        finally
        {
            _pyDepsBusy = false;
            _ = RefreshPyDepsAsync();
        }
    }

    // ------------------------------------------------------------------ сохранение

    private async Task SaveAsync(bool restart)
    {
        if (_saving) return;
        _saving = true;
        _btnSave.IsEnabled = false;
        _btnSaveRestart.IsEnabled = false;
        try
        {
            var s = App.Settings;

            s.AutoStartWithWindows = _tgAutoStart.IsChecked == true;
            s.StartServerOnLaunch = _tgStartOnLaunch.IsChecked == true;
            s.StopServerOnExit = _tgStopOnExit.IsChecked == true;
            s.AutoRestartOnCrash = _tgAutoRestart.IsChecked == true;
            s.MinimizeToTrayOnClose = _tgMinToTray.IsChecked == true;
            s.CheckUpdatesOnLaunch = _tgCheckUpdates.IsChecked == true;
            s.Notifications = _tgNotify.IsChecked == true;

            var newServerDir = (_inServerDir.Text ?? "").Trim();
            bool dirChanged = !string.Equals(s.ServerDir.TrimEnd('\\', '/'), newServerDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
            s.ServerDir = newServerDir;
            s.PythonPath = (_inPython.Text ?? "").Trim();
            s.ModelsDir = (_inModelsDir.Text ?? "").Trim();
            s.LogPath = (_inLog.Text ?? "").Trim();
            s.ApplyAutoStart();
            s.Save();
            // папка моделей могла быть указана вручную — создаём, если её ещё нет
            try { if (s.ModelsDir.Length > 0 && !Directory.Exists(s.ModelsDir)) Directory.CreateDirectory(s.ModelsDir); } catch { }

            // API-ключ
            var keyText = (_inKey.Text ?? "").Trim();
            if (keyText.Length > 0)
            {
                try
                {
                    var current = App.Server.ReadKey() ?? "";
                    if (!string.Equals(current, keyText, StringComparison.Ordinal))
                    {
                        var keyDir = Path.GetDirectoryName(s.KeyFile);
                        if (!string.IsNullOrEmpty(keyDir)) Directory.CreateDirectory(keyDir);
                        File.WriteAllText(s.KeyFile, keyText + "\n");
                    }
                }
                catch (Exception ex)
                {
                    await App.ConfirmAsync("Pai Basalt Tray", L.T("set.msg.keyErr", ex.Message));
                }
            }

            if (dirChanged)
            {
                App.ReloadConfig();
                LoadFromModel();
                Ui.SetText(_lblSaved, L.T("set.msg.dirChanged"));
                if (restart)
                {
                    Ui.SetText(_lblSaved, L.T("set.msg.restarting"));
                    await App.Server.RestartAsync();
                    Ui.SetText(_lblSaved, L.T("set.msg.restarted"));
                }
                return;
            }

            // перед записью подтягиваем свежий конфиг с диска: в памяти могла остаться копия, если файл правили извне
            App.RefreshConfigIfChanged();
            var cfg = App.Config;
            if (!int.TryParse((_inPort.Text ?? "").Trim(), out var port) || port < 1 || port > 65535)
            {
                await App.ConfirmAsync("Pai Basalt Tray", L.T("set.msg.badPort"));
                return;
            }
            int? vram = ParseOptInt(_inVram.Text ?? "");
            if (!string.IsNullOrWhiteSpace(_inVram.Text) && (vram == null || vram <= 0))
            {
                await App.ConfirmAsync("Pai Basalt Tray", L.T("set.msg.badVram"));
                return;
            }
            int? idle = ParseOptInt(_inIdle.Text ?? "");
            if (!string.IsNullOrWhiteSpace(_inIdle.Text) && (idle == null || idle < 0))
            {
                await App.ConfirmAsync("Pai Basalt Tray", L.T("set.msg.badIdle"));
                return;
            }

            cfg.Host = (_inHost.Text ?? "").Trim();
            cfg.Port = port;
            cfg.ResidentExperts = _tgResident.IsChecked == true;
            cfg.VramReserveMib = vram;
            cfg.IdleUnload = idle;

            string? err = null;
            var configPath = App.Settings.ConfigFile;
            try
            {
                // без моделей Basalt CLI всегда отклоняет конфиг («models must be a list of at least one»),
                // поэтому проверяем только когда есть что проверять — порт/движок можно сохранить и до добавления модели
                if (File.Exists(App.Settings.ExePath) && cfg.Models.Count > 0)
                {
                    var cfgDir = Path.GetDirectoryName(configPath);
                    var tmp = Path.Combine(string.IsNullOrEmpty(cfgDir) ? App.Settings.ServerDir : cfgDir, ".pai-basalt-tray-check.json");
                    File.WriteAllText(tmp, cfg.ToJson());
                    var (ok, errors, _) = await BasaltCli.ConfigCheckAsync(App.Settings.ServerDir, App.Settings.EffectivePythonDir(), tmp);
                    try { File.Delete(tmp); } catch { }
                    if (!ok) err = string.Join("\n", errors);
                }
            }
            catch (Exception ex) { err = ex.Message; }

            if (err != null)
            {
                await App.ConfirmAsync("Pai Basalt Tray", L.T("set.msg.checkFailed", err));
                App.ReloadConfig();
                LoadFromModel();
                return;
            }

            try
            {
                cfg.Save();
            }
            catch (Exception ex)
            {
                await App.ConfirmAsync("Pai Basalt Tray", ex.Message);
                return;
            }

            App.NotifyConfigChanged();
            Ui.SetText(_lblSaved, L.T("set.msg.saved", DateTime.Now) + (restart ? "" : L.T("set.msg.needRestart")));

            if (restart)
            {
                Ui.SetText(_lblSaved, L.T("set.msg.savedRestarting"));
                await App.Server.RestartAsync();
                Ui.SetText(_lblSaved, L.T("set.msg.savedRestarted", DateTime.Now));
            }
        }
        finally
        {
            _saving = false;
            _btnSave.IsEnabled = true;
            _btnSaveRestart.IsEnabled = true;
            _ = RefreshPyDepsAsync();
        }
    }

    private static int? ParseOptInt(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        return int.TryParse(text, out var v) ? v : null;
    }
}
