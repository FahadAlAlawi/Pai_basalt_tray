using System.Diagnostics;
using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;

namespace PaiBasaltTray.UI;

public enum PageId { Dashboard, Chat, Models, Settings, Updates, Log }

/// <summary>Контроллер приложения: трей-иконка и меню, опрос сервера, окна, обновления, язык.</summary>
public sealed class TrayApp
{
    public AppSettings Settings { get; }
    public BasaltConfig Config { get; private set; }
    public string? ConfigError { get; private set; }
    public ServerController Server { get; }
    public SystemMonitor Monitor { get; }
    public ModelStore Store { get; }
    public Updater Updater { get; }
    public HttpClient Http { get; }
    public bool IsExiting { get; private set; }

    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;
    private readonly SynchronizationContext _ui;
    private TrayIcon? _trayIcon;
    private NativeMenu _menu = null!;
    private MainWindow? _main;
    private SetupWindow? _setup;
    private DispatcherTimer _timer = null!;
    private IconState _lastIconState = (IconState)(-1);
    private string _lastTooltip = "";
    private bool _balloonOnUpdate;
    private bool _updateNotified;
    private bool _tickBusy;
    private DateTime _configStamp;

    /// <summary>Конфигурация перечитана (после сохранения настроек, добавления модели, обновления).</summary>
    public event Action? ConfigChanged;

    public Window? ActiveOwner => _main is { IsVisible: true } ? _main : null;

    public TrayApp(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        _lifetime = lifetime;
        _ui = SynchronizationContext.Current ?? new AvaloniaSynchronizationContext();

        var args = lifetime.Args ?? Array.Empty<string>();
        bool minimized = args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        bool forceSetup = args.Any(a => string.Equals(a, "--setup", StringComparison.OrdinalIgnoreCase));
        var startPage = PageId.Dashboard;
        int pi = Array.FindIndex(args, a => string.Equals(a, "--page", StringComparison.OrdinalIgnoreCase));
        if (pi >= 0 && pi + 1 < args.Length)
        {
            startPage = args[pi + 1].ToLowerInvariant() switch
            {
                "chat" => PageId.Chat,
                "models" => PageId.Models,
                "settings" => PageId.Settings,
                "updates" => PageId.Updates,
                "log" => PageId.Log,
                _ => PageId.Dashboard,
            };
        }

        Settings = AppSettings.Load();
        L.Init(Settings.Language);
        Settings.AutoDetect(overwrite: false);
        Settings.ApplyAutoStart();
        Settings.Save();

        Http = CreateHttp();
        Config = BasaltConfig.Load(Settings.ConfigFile);
        ConfigError = Config.LoadError;
        EnsureServerFiles();

        Server = new ServerController(Settings, _ui, () => Config);
        Server.Changed += () => UpdateTray();
        Server.Crashed += OnCrashed;

        Monitor = new SystemMonitor();
        Store = new ModelStore(Settings, Http);
        Updater = new Updater(Http);

        InitTray();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) => await TickAsync();
        _timer.Start();

        if (Settings.StartServerOnLaunch) _ = StartOnLaunchAsync();
        if (Settings.CheckUpdatesOnLaunch) _ = DelayedUpdateCheckAsync();

        bool hasServer = !string.IsNullOrEmpty(Settings.ServerDir) && File.Exists(Settings.ExePath);
        if (!minimized)
        {
            if (forceSetup || (!Settings.FirstRunDone && !hasServer)) ShowWizard();
            else ShowMain(startPage);
        }
        else if (forceSetup) ShowWizard();
    }

    private static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    // ------------------------------------------------------------------ трей

    private void InitTray()
    {
        _menu = new NativeMenu();
        _menu.NeedsUpdate += (_, _) => BuildMenu();

        _trayIcon = new TrayIcon
        {
            ToolTipText = "Pai Basalt Tray",
            IsVisible = true,
            Menu = _menu,
        };
        _trayIcon.Clicked += (_, _) =>
        {
            // левый клик открывает окно на текущей странице (или поднимает уже открытое)
            ShowMain(_main?.CurrentPage ?? PageId.Dashboard);
        };
        var icons = new TrayIcons();
        icons.Add(_trayIcon);
        TrayIcon.SetIcons(Application.Current!, icons);
        UpdateTray(force: true);
    }

    private static NativeMenuItem Mi(string header, Action onClick, bool enabled = true)
    {
        var item = new NativeMenuItem(header) { IsEnabled = enabled };
        item.Click += (_, _) => onClick();
        return item;
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();
        var s = Server.Snapshot;
        bool running = s.HttpUp;

        _menu.Items.Add(new NativeMenuItem($"Pai Basalt Tray · {ShortState(s)}") { IsEnabled = false });
        _menu.Items.Add(new NativeMenuItemSeparator());

        _menu.Items.Add(Mi(L.T("tray.open"), () => ShowMain(PageId.Dashboard)));
        _menu.Items.Add(new NativeMenuItemSeparator());

        if (s.Phase is ServerPhase.Stopped or ServerPhase.Error)
            _menu.Items.Add(Mi(L.T("tray.start"), async () => await StartServerUiAsync()));
        else
        {
            _menu.Items.Add(Mi(L.T("tray.stop"), async () => await Server.StopAsync()));
            _menu.Items.Add(Mi(L.T("tray.restart"), async () => await RestartServerUiAsync()));
        }
        _menu.Items.Add(new NativeMenuItemSeparator());

        var modelMenu = new NativeMenu();
        var models = Config.Models;
        if (models.Count == 0)
            modelMenu.Items.Add(new NativeMenuItem(L.T("tray.noModels")) { IsEnabled = false });
        else
        {
            foreach (var m in models)
            {
                var info = s.FindModel(m.Alias);
                string suffix;
                if (info == null) suffix = "";
                else suffix = info.Status switch
                {
                    "loaded" => info.Asleep ? L.T("tray.m.asleep") : L.T("tray.m.loaded"),
                    "loading" => L.T("tray.m.loading"),
                    "failed" => L.T("tray.m.failed"),
                    _ => "",
                };
                var alias = m.Alias;
                modelMenu.Items.Add(Mi($"{alias}{suffix}", async () => await LoadModelFromTrayAsync(alias), running && info?.Status != "loading"));
            }
        }
        _menu.Items.Add(new NativeMenuItem(L.T("tray.models")) { Menu = modelMenu });

        var ctlMenu = new NativeMenu();
        var cur = s.Model;
        var curInfo = cur != null ? s.FindModel(cur) : null;
        if (running && cur != null)
        {
            var id = cur;
            ctlMenu.Items.Add(Mi(L.T("tray.unload"), async () => await TrayControlAsync(Server.UnloadModelAsync(id), L.T("tray.err.unload")), curInfo?.IsLoaded == true && !s.Busy && !s.Loading && !s.AnyLoading));
            if (curInfo?.Asleep == true)
                ctlMenu.Items.Add(Mi(L.T("tray.wake"), async () => await TrayControlAsync(Server.WakeModelAsync(id), L.T("tray.err.wake"))));
            else
                ctlMenu.Items.Add(Mi(L.T("tray.sleep"), async () => await TrayControlAsync(Server.SleepModelAsync(id), L.T("tray.err.sleep")), curInfo?.IsLoaded == true && !s.Busy));
            ctlMenu.Items.Add(new NativeMenuItemSeparator());
            if (s.Paused)
                ctlMenu.Items.Add(Mi(L.T("tray.resumeItem"), async () => await TrayControlAsync(Server.ResumeAsync(), L.T("tray.err.resume"))));
            else
                ctlMenu.Items.Add(Mi(L.T("tray.pauseItem"), async () => await TrayControlAsync(Server.PauseAsync(), L.T("tray.err.pause"))));
        }
        if (ctlMenu.Items.Count == 0)
            ctlMenu.Items.Add(new NativeMenuItem(L.T("tray.serverDown")) { IsEnabled = false });
        _menu.Items.Add(new NativeMenuItem(L.T("tray.manage")) { Menu = ctlMenu, IsEnabled = running });
        _menu.Items.Add(new NativeMenuItemSeparator());

        _menu.Items.Add(Mi(L.T("tray.console"), () => OpenUrl(Config.BaseUrl), running));
        _menu.Items.Add(Mi(L.T("tray.serverDir"), () => OpenFolder(Settings.ServerDir), Directory.Exists(Settings.ServerDir)));
        _menu.Items.Add(Mi(L.T("tray.log"), () => ShowMain(PageId.Log)));
        _menu.Items.Add(Mi(L.T("tray.settings"), () => ShowMain(PageId.Settings)));
        _menu.Items.Add(Mi(L.T("tray.setup"), ShowWizard));

        var langMenu = new NativeMenu();
        var autoItem = new NativeMenuItem(L.AutoName) { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = string.IsNullOrEmpty(Settings.Language) };
        autoItem.Click += (_, _) => SetLanguage("");
        langMenu.Items.Add(autoItem);
        langMenu.Items.Add(new NativeMenuItemSeparator());
        foreach (var loc in L.Locales)
        {
            var code = loc.Code;
            var li = new NativeMenuItem(loc.Native)
            {
                ToggleType = NativeMenuItemToggleType.CheckBox,
                IsChecked = string.Equals(Settings.Language, code, StringComparison.OrdinalIgnoreCase),
            };
            li.Click += (_, _) => SetLanguage(code);
            langMenu.Items.Add(li);
        }
        _menu.Items.Add(new NativeMenuItem(L.T("tray.language")) { Menu = langMenu });

        var autoStart = new NativeMenuItem(L.T("tray.autostart")) { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = Settings.AutoStartWithWindows };
        autoStart.Click += (_, _) =>
        {
            Settings.AutoStartWithWindows = !Settings.AutoStartWithWindows;
            Settings.ApplyAutoStart();
            Settings.Save();
            UpdateTray();
        };
        _menu.Items.Add(autoStart);
        _menu.Items.Add(new NativeMenuItemSeparator());
        _menu.Items.Add(Mi(L.T("tray.exit"), ExitApp));
        _menuSig = MenuSignature(s);
    }

    // ------------------------------------------------------------------ язык

    public void SetLanguage(string code)
    {
        code ??= "";
        if (string.Equals(Settings.Language ?? "", code, StringComparison.OrdinalIgnoreCase)) return;
        Settings.Language = code;
        Settings.Save();
        L.Set(L.Resolve(code));
        _lastTooltip = "";
        UpdateTray(force: true);
        RebuildMainWindow();
    }

    private void RebuildMainWindow()
    {
        if (_main == null) return;
        var page = _main.CurrentPage;
        bool wasVisible = _main.IsVisible;
        try { _main.CloseForRebuild(); } catch { }
        _main = null;
        if (!wasVisible || IsExiting) return;
        _main = new MainWindow(this);
        _main.Show();
        _main.Navigate(page);
    }

    // ------------------------------------------------------------------ состояние / иконка

    public static IconState ComputeIconState(ServerSnapshot s) => s.Phase switch
    {
        ServerPhase.Error => IconState.Error,
        ServerPhase.Stopped => IconState.Stopped,
        ServerPhase.Stopping => IconState.Starting,
        ServerPhase.Starting => IconState.Starting,
        ServerPhase.Running => s.Paused ? IconState.Paused
            : (s.Loading || s.AnyLoading) ? IconState.Starting
            : s.Asleep ? IconState.Asleep
            : s.Busy ? IconState.Busy
            : IconState.Ready,
        _ => IconState.Stopped,
    };

    public static string ShortState(ServerSnapshot s)
    {
        switch (s.Phase)
        {
            case ServerPhase.Stopped: return L.T("state.stopped");
            case ServerPhase.Stopping: return L.T("state.stopping");
            case ServerPhase.Error: return L.T("common.error");
            case ServerPhase.Starting:
                return s.Loading ? L.T("state.loadingPct", s.LoadPercent ?? 0) : L.T("state.starting");
            case ServerPhase.Running:
                if (s.Paused) return L.T("state.paused");
                if (s.Loading || s.AnyLoading) return L.T("state.loadingModelPct", s.SwapTo ?? s.Model ?? "", s.LoadPercent ?? 0);
                if (s.Asleep) return L.T("state.modelAsleep", s.Model ?? "");
                if (s.Busy) return $"{s.Model} · {(s.TokPerSec ?? 0):0} tok/s";
                return s.Model ?? L.T("state.ready");
            default: return "";
        }
    }

    private void UpdateTray(bool force = false)
    {
        try
        {
            var s = Server.Snapshot;
            var state = ComputeIconState(s);
            if (_trayIcon != null && (force || state != _lastIconState))
            {
                _trayIcon.Icon = TrayIconRenderer.GetIcon(state, 32);
                _lastIconState = state;
            }
            string tip = "Basalt · " + ShortState(s);
            if (tip.Length > 127) tip = tip[..127];
            if (_trayIcon != null && (force || tip != _lastTooltip))
            {
                _trayIcon.ToolTipText = tip;
                _lastTooltip = tip;
            }
            SyncMenu(s, force);
        }
        catch { /* иконка не критична */ }
    }

    private string _menuSig = "";

    /// <summary>
    /// На Windows (Avalonia Win32) трей-меню не вызывает NativeMenu.NeedsUpdate перед показом —
    /// при правом клике берётся текущее содержимое NativeMenu. Поэтому держим меню актуальным заранее:
    /// пересобираем при изменении состояния/моделей/языка и при каждом тике, если подпись изменилась.
    /// </summary>
    private void SyncMenu(ServerSnapshot s, bool force)
    {
        if (_trayIcon == null || _menu == null) return;
        if (!force && MenuSignature(s) == _menuSig) return;
        if (IsTrayPopupOpen()) return; // меню сейчас открыто — не трогаем, пересоберём на следующем тике
        BuildMenu();
    }

    private string MenuSignature(ServerSnapshot s)
    {
        var sb = new StringBuilder(128);
        sb.Append((int)s.Phase).Append('|').Append(s.HttpUp).Append('|').Append(s.Paused).Append('|')
          .Append(s.Busy).Append('|').Append(s.Loading).Append('|').Append(s.AnyLoading).Append('|')
          .Append(s.Asleep).Append('|').Append(s.Model).Append('|').Append(s.SwapTo).Append('|')
          .Append(Settings.AutoStartWithWindows).Append('|').Append(Settings.Language).Append('|')
          .Append(Settings.ServerDir).Append('|');
        foreach (var m in Config.Models)
        {
            var info = s.FindModel(m.Alias);
            sb.Append(m.Alias).Append(':').Append(info?.Status ?? "").Append(':').Append(info?.Asleep == true).Append(';');
        }
        return sb.ToString();
    }

    /// <summary>Открыто ли всплывающее меню трея (Avalonia создаёт для него окно TrayPopupRoot).</summary>
    private bool IsTrayPopupOpen()
    {
        try
        {
            foreach (var w in _lifetime.Windows)
                if (w.IsVisible && w.GetType().Name == "TrayPopupRoot") return true;
        }
        catch { }
        return false;
    }

    private async Task TickAsync()
    {
        if (_tickBusy) return;
        _tickBusy = true;
        try
        {
            RefreshConfigIfChanged();
            await Server.PollAsync();
            await Monitor.PollAsync();
            UpdateTray();
        }
        catch { }
        finally { _tickBusy = false; }
    }

    // ------------------------------------------------------------------ действия

    public async Task StartServerUiAsync()
    {
        var r = await Server.StartAsync();
        if (!r.ok) ShowError(L.T("dash.err.startTitle"), r.error ?? L.T("common.unknownError"));
    }

    public async Task RestartServerUiAsync()
    {
        await Server.RestartAsync();
    }

    private async Task LoadModelFromTrayAsync(string alias)
    {
        var r = await Server.LoadModelAsync(alias);
        if (!r.Ok) ShowBalloon(L.T("tray.err.switch"), r.Error ?? L.T("common.error"), error: true);
        await Server.PollAsync();
    }

    private async Task TrayControlAsync(Task<ApiResult> op, string failTitle)
    {
        var r = await op;
        if (!r.Ok) ShowBalloon(failTitle, r.Error ?? L.T("common.error"), error: true);
        await Server.PollAsync();
    }

    public void OpenUrl(string url)
    {
        try
        {
            if (Platform.IsWindows) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo("xdg-open", url) { UseShellExecute = false });
        }
        catch { }
    }

    public void OpenFolder(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return;
            if (Platform.IsWindows) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo("xdg-open", path) { UseShellExecute = false });
        }
        catch { }
    }

    public void ShowError(string title, string text) => _ = MsgBox.InfoAsync(ActiveOwner, title, text);

    public Task<bool> ConfirmAsync(string title, string text) => MsgBox.ConfirmAsync(ActiveOwner, title, text);

    public void ShowBalloon(string title, string text, bool error = false)
    {
        try
        {
            if (Settings.Notifications || error) Toast.Show(title, text, error);
        }
        catch { }
    }

    private void OnCrashed(string message)
    {
        if (!Settings.Notifications) return;
        _balloonOnUpdate = false;
        string extra = Settings.AutoRestartOnCrash ? L.T("tray.crashRestart") : L.T("tray.crashOpen");
        ShowBalloon(L.T("tray.crashTitle"), message + extra, error: true);
    }

    private async Task StartOnLaunchAsync()
    {
        await Task.Delay(400);
        if (IsExiting) return;
        await Server.PollAsync();
        if (!Server.Snapshot.HttpUp && File.Exists(Settings.ExePath)) await Server.StartAsync();
    }

    private async Task DelayedUpdateCheckAsync()
    {
        await Task.Delay(5000);
        if (IsExiting) return;
        var rel = await Updater.CheckAsync();
        if (rel == null || IsExiting) return;
        if (Updater.IsNewer(rel.Version, Settings.Version)) NotifyUpdateAvailable(rel);
    }

    public void NotifyUpdateAvailable(ReleaseInfo rel)
    {
        if (_updateNotified || !Settings.Notifications) return;
        _updateNotified = true;
        _balloonOnUpdate = true;
        var installed = string.IsNullOrEmpty(Settings.Version) ? "?" : Settings.Version;
        ShowBalloon(L.T("tray.updTitle"), L.T("tray.updText", installed, rel.Version));
        _ = _balloonOnUpdate;
    }

    // ------------------------------------------------------------------ окна

    public void ShowMain(PageId page)
    {
        if (IsExiting) return;
        if (_main == null)
        {
            _main = new MainWindow(this);
            _main.Show();
        }
        else if (!_main.IsVisible) _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Navigate(page);
        _main.Activate();
    }

    public void ShowWizard()
    {
        if (_setup != null && _setup.IsVisible)
        {
            _setup.Activate();
            return;
        }
        _setup = new SetupWindow(this);
        _setup.Closed += (_, _) => _setup = null;
        if (ActiveOwner != null) _ = _setup.ShowDialog(ActiveOwner);
        else _setup.Show();
    }

    public void OnWizardFinished(bool startServer)
    {
        try { if (!string.IsNullOrWhiteSpace(Settings.ModelsDir)) Directory.CreateDirectory(Settings.ModelsDir); } catch { }
        Settings.FirstRunDone = true;
        Settings.Save();
        ReloadConfig();
        ShowMain(PageId.Dashboard);
        if (startServer && !Server.Snapshot.HttpUp && File.Exists(Settings.ExePath)) _ = Server.StartAsync();
    }

    private bool _mainExists => _main != null;

    public void ExitApp()
    {
        if (IsExiting) return;
        IsExiting = true;
        _timer.Stop();
        _ = ExitCoreAsync();
    }

    private async Task ExitCoreAsync()
    {
        try
        {
            if (Settings.StopServerOnExit) await Server.StopAsync();
        }
        catch { }
        try { if (_setup != null) _setup.Close(); } catch { }
        try { _main?.CloseForRebuild(); } catch { }
        _lifetime.Shutdown();
    }

    // ------------------------------------------------------------------ конфигурация / лог

    public void ReloadConfig()
    {
        Config = BasaltConfig.Load(Settings.ConfigFile);
        ConfigError = Config.LoadError;
        _configStamp = ConfigStamp();
        EnsureServerFiles();
        ConfigChanged?.Invoke();
        UpdateTray();
    }

    private DateTime ConfigStamp()
    {
        try { return File.Exists(Settings.ConfigFile) ? File.GetLastWriteTimeUtc(Settings.ConfigFile) : default; }
        catch { return default; }
    }

    /// <summary>
    /// Перечитывает basalt_config.json, если его изменили на диске (правили руками, другой программой, сервером).
    /// Без этого трей держал бы в памяти старую копию и при любом сохранении (настройки, страница «Модели») затёр бы
    /// чужие правки — так уже терялись per-model флаги (max-context, kv, spec, vision). Битый/недописанный файл не
    /// трогаем: держим последнюю удачно прочитанную копию.
    /// </summary>
    public void RefreshConfigIfChanged()
    {
        try
        {
            var stamp = ConfigStamp();
            if (stamp == default || stamp == _configStamp) return;
            var fresh = BasaltConfig.Load(Settings.ConfigFile);
            if (fresh.LoadError != null) return;
            _configStamp = stamp;
            if (string.Equals(fresh.ToJson(), Config.ToJson(), StringComparison.Ordinal)) return;
            Config = fresh;
            ConfigError = null;
            ConfigChanged?.Invoke();
            UpdateTray();
        }
        catch { }
    }

    /// <summary>
    /// В архиве Basalt-RTX40 нет basalt_config.json и basalt-key.txt — создаём их при первом запуске
    /// с установленным сервером (пустой v2-конфиг и новый API-ключ), чтобы «Запуск» и «Настройки» работали сразу.
    /// </summary>
    private void EnsureServerFiles()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Settings.ServerDir) || !File.Exists(Settings.ExePath)) return;
            if (!File.Exists(Settings.ConfigFile) && string.IsNullOrEmpty(Config.LoadError))
                Config.Save();
            if (!File.Exists(Settings.KeyFile))
            {
                var dir = Path.GetDirectoryName(Settings.KeyFile);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(Settings.KeyFile, ServerController.NewApiKey() + "\n");
            }
        }
        catch { /* не критично: сервер сам сообщит об ошибке, если файлы создать не удалось */ }
    }

    public void NotifyConfigChanged()
    {
        ConfigChanged?.Invoke();
        UpdateTray();
    }

    public string LogTail(int maxLines, int maxBytes = 48 * 1024)
    {
        try
        {
            var path = Settings.LogFile;
            if (!File.Exists(path)) return "";
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long len = fs.Length;
            long start = Math.Max(0, len - maxBytes);
            fs.Seek(start, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var text = sr.ReadToEnd();
            var lines = text.Replace("\r\n", "\n").Split('\n');
            int skip = start > 0 ? 1 : 0;
            var take = lines.Skip(skip).Where(l => l.Length > 0).TakeLast(maxLines);
            return string.Join(Environment.NewLine, take);
        }
        catch
        {
            return "";
        }
    }

    // ------------------------------------------------------------------ обновление

    /// <summary>Скачать и распаковать релиз Basalt-RTX40 в parentDir (используется апдейтером и мастером настройки).</summary>
    public async Task<string> DownloadAndExtractReleaseAsync(ReleaseInfo rel, string parentDir, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        var asset = rel.Asset ?? throw new Exception(L.T("upd.err.noAsset"));
        var archivePath = Path.Combine(Path.GetTempPath(), "PaiBasaltTray", "updates", asset.Name);
        await Updater.DownloadAsync(asset, archivePath, progress, ct);
        var newDir = await Updater.ExtractAsync(archivePath, parentDir, progress, ct);
        // FFmpeg, скачанный заранее (до установки Basalt), кладём в bin нового сервера
        if (Platform.IsWindows)
        {
            try { Ffmpeg.CopyStagedTo(Path.Combine(newDir, "bin")); } catch { }
        }
        return newDir;
    }

    /// <summary>
    /// Полный цикл обновления или первой установки: остановка → загрузка → распаковка → перенос настроек → переключение → запуск.
    /// Если Basalt ещё не установлен, архив распаковывается в installParent (или рядом с настроенной папкой / в папку по умолчанию).
    /// </summary>
    public async Task<string> InstallUpdateAsync(ReleaseInfo rel, IProgress<UpdateProgress> progress, bool deleteOld, bool restartServer, CancellationToken ct, string? installParent = null)
    {
        if (rel.Asset == null) throw new Exception(L.T("upd.err.noAsset"));
        var oldDir = Settings.ServerDir.TrimEnd('\\', '/');
        bool hasOld = oldDir.Length > 0 && File.Exists(Platform.BasaltExePath(oldDir));
        string parent;
        if (hasOld)
            parent = Path.GetDirectoryName(oldDir) ?? throw new Exception(L.T("upd.err.badDir"));
        else if (!string.IsNullOrWhiteSpace(installParent))
            parent = installParent!.Trim();
        else if (oldDir.Length > 0 && Path.GetDirectoryName(oldDir) is { Length: > 0 } oldParent)
            parent = oldParent;
        else
            parent = Platform.DefaultInstallParentDir;
        bool wasRunning = Server.Snapshot.HttpUp || Server.Snapshot.Phase is ServerPhase.Running or ServerPhase.Starting;
        bool stopped = false;
        try
        {
            if (wasRunning)
            {
                progress.Report(new UpdateProgress { Stage = "stop", Percent = -1, Message = L.T("updprog.stop") });
                await Server.StopAsync();
                stopped = true;
            }

            var newDir = await DownloadAndExtractReleaseAsync(rel, parent, progress, ct);

            if (hasOld)
            {
                progress.Report(new UpdateProgress { Stage = "migrate", Percent = -1, Message = L.T("updprog.migrate") });
                foreach (var file in new[] { "basalt_config.json", "basalt-key.txt" })
                {
                    var src = Path.Combine(oldDir, file);
                    var dst = Path.Combine(newDir, file);
                    if (File.Exists(src) && !File.Exists(dst)) File.Copy(src, dst);
                }
                try
                {
                    foreach (var t in Directory.GetFiles(oldDir, "basalt_config.totals*.json"))
                        File.Copy(t, Path.Combine(newDir, Path.GetFileName(t)), overwrite: true);
                }
                catch { }
                // пользовательские файлы в bin (например, DLL FFmpeg на Windows), которых нет в новом релизе
                try
                {
                    var oldBin = Path.Combine(oldDir, "bin");
                    var newBin = Path.Combine(newDir, "bin");
                    if (Directory.Exists(oldBin) && Directory.Exists(newBin))
                    {
                        foreach (var f in Directory.GetFiles(oldBin))
                        {
                            var dst = Path.Combine(newBin, Path.GetFileName(f));
                            if (!File.Exists(dst)) File.Copy(f, dst);
                        }
                    }
                }
                catch { }
            }
            try { WriteStartScript(newDir); } catch { }

            string? warn = null;
            try
            {
                var cfgPath = Path.Combine(newDir, "basalt_config.json");
                if (File.Exists(cfgPath))
                {
                    var (ok, errors, _) = await BasaltCli.ConfigCheckAsync(newDir, Settings.EffectivePythonDir(), cfgPath);
                    if (!ok && errors.Length > 0) warn = L.T("updprog.cfgCheck", string.Join("; ", errors));
                }
            }
            catch { }

            Settings.ServerDir = newDir;
            Settings.Save();
            ReloadConfig();

            if (hasOld && stopped && restartServer)
            {
                progress.Report(new UpdateProgress { Stage = "restart", Percent = -1, Message = L.T("updprog.restart") });
                var r = await Server.StartAsync();
                if (!r.ok) warn = (warn == null ? "" : warn + "\n") + L.T("updprog.startFailed", r.error ?? "");
            }

            string? oldDeleteError = null;
            if (hasOld && deleteOld && !string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase))
            {
                try { Directory.Delete(oldDir, recursive: true); }
                catch (Exception ex) { oldDeleteError = L.T("updprog.deleteOldFailed", ex.Message); }
            }

            var msg = hasOld ? L.T("updprog.done", rel.Version, newDir) : L.T("updprog.doneInstall", rel.Version, newDir);
            if (warn != null) msg += "\n\n" + L.T("updprog.warnPrefix") + warn;
            if (oldDeleteError != null) msg += "\n\n" + oldDeleteError;
            return msg;
        }
        catch
        {
            if (stopped && restartServer && !Server.Snapshot.HttpUp)
            {
                try { await Server.StartAsync(); } catch { }
            }
            throw;
        }
    }

    /// <summary>Скрипт ручного запуска сервера рядом с папкой сервера (.bat на Windows, .sh на Linux).</summary>
    public void WriteStartScript(string dir)
    {
        var pyDir = Settings.EffectivePythonDir();
        if (Platform.IsWindows)
        {
            if (string.IsNullOrEmpty(pyDir)) pyDir = @"C:\Python314";
            var log = Settings.LogFile;
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine($"rem Start Basalt-RTX40 server. Log: {log}");
            sb.AppendLine($"set \"PATH={pyDir};%PATH%\"");
            sb.AppendLine($"cd /d \"{dir}\"");
            sb.AppendLine($"bin\\basalt.exe serve --config basalt_config.json --api-key-file \"{Path.Combine(dir, "basalt-key.txt")}\" >> \"{log}\" 2>&1");
            File.WriteAllText(Path.Combine(dir, "start-server.bat"), sb.ToString(), new UTF8Encoding(false));
        }
        else
        {
            var log = Settings.LogFile;
            var sb = new StringBuilder();
            sb.AppendLine("#!/bin/sh");
            sb.AppendLine($"# Start Basalt-RTX40 server. Log: {log}");
            if (!string.IsNullOrEmpty(pyDir)) sb.AppendLine($"export PATH=\"{pyDir}:$PATH\"");
            sb.AppendLine($"cd \"{dir}\" || exit 1");
            sb.AppendLine($"exec ./bin/basalt serve --config basalt_config.json --api-key-file \"{dir}/basalt-key.txt\" >> \"{log}\" 2>&1");
            var path = Path.Combine(dir, "start-server.sh");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Platform.MakeExecutable(path);
        }
    }
}
