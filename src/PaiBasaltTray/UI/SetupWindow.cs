using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using AEllipse = Avalonia.Controls.Shapes.Ellipse;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PaiBasaltTray.UI;

/// <summary>Мастер первичной настройки: язык → проверка компонентов (GPU, Python, FFmpeg, Basalt, модели) → папки и запуск.</summary>
public sealed class SetupWindow : Window
{
    private readonly TrayApp _app;
    private int _step;
    private bool _langFilling;
    private bool _finished;

    // черновики шага «Папки и запуск»
    private string _modelsDir = "";
    private string _pythonDir = "";
    private string _installParent = "";
    private string _port = "";
    private bool _autoStart;
    private bool _startAfter = true;

    private sealed class CheckRowUi
    {
        public string Key = "";
        public AEllipse Dot = null!;
        public TextBlock Title = null!;
        public TextBlock Detail = null!;
        public TextBlock Status = null!;
        public StackPanel Actions = null!;
        public Border Root = null!;

        public void SetOk(string detail) { Dot.Fill = UiTheme.OkBrush; Status.Text = L.T("check.okStatus"); Status.Foreground = UiTheme.OkBrush; Detail.Text = detail; }
        public void SetOptional(string detail) { Dot.Fill = UiTheme.Text3Brush; Status.Text = L.T("check.optionalStatus"); Status.Foreground = UiTheme.Text3Brush; Detail.Text = detail; }
        public void SetProblem(string detail, bool warning = false)
        {
            Dot.Fill = warning ? UiTheme.WarnBrush : UiTheme.ErrBrush;
            Status.Text = warning ? L.T("check.gpuWarnStatus") : L.T("check.needAction");
            Status.Foreground = warning ? UiTheme.WarnBrush : UiTheme.ErrBrush;
            Detail.Text = detail;
        }
        public void SetWork(string detail) { Dot.Fill = UiTheme.WarnBrush; Status.Text = "…"; Status.Foreground = UiTheme.WarnBrush; Detail.Text = detail; }
    }

    private CheckRowUi _rowGpu = null!, _rowCuda = null!, _rowPython = null!, _rowPyDeps = null!, _rowFfmpeg = null!, _rowBasalt = null!, _rowModels = null!;
    private bool _checking, _installingDeps;

    public SetupWindow(TrayApp app)
    {
        _app = app;
        _modelsDir = string.IsNullOrWhiteSpace(app.Settings.ModelsDir) ? Platform.DefaultModelsDir() : app.Settings.ModelsDir;
        _pythonDir = app.Settings.PythonPath;
        _installParent = Platform.DefaultInstallParentDir;
        _port = app.Config.Port.ToString();
        _autoStart = app.Settings.AutoStartWithWindows;

        Title = L.T("setup.title");
        Width = 760;
        Height = 700;
        MinWidth = 700;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UiTheme.BgBrush;
        try { Icon = TrayIconRenderer.GetIcon(IconState.Busy, 64); } catch { }

        Closed += (_, _) =>
        {
            if (!_finished && !_app.IsExiting && _app.ActiveOwner == null) _app.ShowMain(PageId.Dashboard);
        };
        Render();
    }

    // ------------------------------------------------------------------ каркас

    private void Render()
    {
        string title = _step switch
        {
            0 => L.T("setup.step1"),
            1 => L.T("setup.step2"),
            2 => L.T("setup.step3"),
            _ => L.T("setup.step4"),
        };
        string hint = _step switch
        {
            0 => L.T("setup.step1Hint"),
            1 => L.T("setup.step2Hint"),
            2 => L.T("setup.step3Hint"),
            _ => L.T("setup.step4Hint"),
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(26, 20, 26, 20) };

        var head = new StackPanel { Spacing = 4 };
        var stepRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        stepRow.Children.Add(Ui.Text("Pai Basalt Tray", size: 13, fg: UiTheme.AccentBrush));
        var counter = Ui.Text($"{_step + 1} / 4", size: 12.5, fg: UiTheme.Text3Brush);
        Grid.SetColumn(counter, 1);
        stepRow.Children.Add(counter);
        head.Children.Add(stepRow);
        head.Children.Add(Ui.Text(title, size: 22, weight: FontWeight.Bold));
        head.Children.Add(Ui.Sub(hint));
        head.Margin = new Thickness(0, 0, 0, 16);
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        Control body = _step switch
        {
            0 => BuildStepLanguage(),
            1 => BuildStepChecks(),
            2 => BuildStepFolders(),
            _ => BuildStepDone(),
        };
        body.Margin = new Thickness(0, 0, 0, 10);
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var nav = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 12, 0, 0) };
        var btnBack = Ui.Btn(L.T("setup.back"), "btn", () => { if (_step > 0) { _step--; Render(); } }, 110);
        btnBack.IsVisible = _step > 0;
        Grid.SetColumn(btnBack, 0);
        nav.Children.Add(btnBack);
        var btnCancel = Ui.Btn(L.T("setup.cancel"), "btn", Close);
        Grid.SetColumn(btnCancel, 1);
        btnCancel.HorizontalAlignment = HorizontalAlignment.Center;
        nav.Children.Add(btnCancel);
        if (_step < 3)
            nav.Children.Add(Place(Ui.PrimaryBtn(L.T("setup.next"), OnNext, 130), 2));
        else
            nav.Children.Add(Place(Ui.PrimaryBtn(L.T("setup.finish"), OnFinish, 130), 2));
        Grid.SetRow(nav, 2);
        root.Children.Add(nav);

        Content = root;

        if (_step == 1) _ = RunChecksAsync();
    }

    private static Control Place(Control c, int col)
    {
        Grid.SetColumn(c, col);
        return c;
    }

    private async void OnNext()
    {
        if (_step == 2)
        {
            ApplyFolderDrafts();
        }
        if (_step < 3)
        {
            _step++;
            Render();
        }
    }

    private void OnFinish()
    {
        ApplyFolderDrafts();
        _app.Settings.ModelsDir = _modelsDir;
        _app.Settings.PythonPath = _pythonDir;
        _app.Settings.AutoStartWithWindows = _autoStart;
        _app.Settings.ApplyAutoStart();
        try
        {
            if (int.TryParse(_port.Trim(), out var port) && port >= 1 && port <= 65535 && port != _app.Config.Port)
            {
                _app.Config.Port = port;
                _app.Config.Save();
            }
        }
        catch { }
        try { if (_modelsDir.Length > 0) Directory.CreateDirectory(_modelsDir); } catch { }
        _app.Settings.FirstRunDone = true;
        _app.Settings.Save();
        _finished = true;
        Close();
        Dispatcher.UIThread.Post(() => _app.OnWizardFinished(_startAfter), DispatcherPriority.Background);
    }

    private void ApplyFolderDrafts()
    {
        _modelsDir = (_modelsDir ?? "").Trim();
        _pythonDir = (_pythonDir ?? "").Trim();
        _port = (_port ?? "").Trim();
    }

    // ------------------------------------------------------------------ шаг 1: язык

    private Control BuildStepLanguage()
    {
        var combo = new ComboBox { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        var codes = new List<string> { "" };
        combo.Items.Add(L.AutoName);
        foreach (var loc in L.Locales)
        {
            codes.Add(loc.Code);
            combo.Items.Add(loc.Native);
        }
        _langFilling = true;
        int cur = codes.IndexOf(_app.Settings.Language ?? "");
        combo.SelectedIndex = cur >= 0 ? cur : 0;
        _langFilling = false;
        combo.SelectionChanged += (_, _) =>
        {
            if (_langFilling) return;
            int idx = combo.SelectedIndex;
            if (idx < 0 || idx >= codes.Count) return;
            var code = codes[idx];
            Dispatcher.UIThread.Post(() =>
            {
                _app.Settings.Language = code;
                _app.Settings.Save();
                L.Set(L.Resolve(code));
                _app.SetLanguage(code);
                Render();
            });
        };

        var card = new StackPanel { Spacing = 10 };
        card.Children.Add(Ui.Text(L.T("set.gen.language"), size: 14));
        card.Children.Add(combo);
        card.Children.Add(Ui.Small(L.T("set.gen.languageHint")));
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(Ui.CardRaw(card));
        return panel;
    }

    // ------------------------------------------------------------------ шаг 2: проверка компонентов

    private CheckRowUi MakeCheckRow(string key)
    {
        var row = new CheckRowUi { Key = key };
        row.Dot = new AEllipse { Width = 10, Height = 10, Fill = UiTheme.Text3Brush, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 10, 0) };
        var textCol = new StackPanel { Spacing = 2 };
        row.Title = Ui.Text(L.T(key), size: 14, weight: FontWeight.SemiBold);
        row.Detail = Ui.Text("", size: 12.5, fg: UiTheme.Text2Brush, wrap: true);
        row.Actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 2, 0, 0) };
        textCol.Children.Add(row.Title);
        textCol.Children.Add(row.Detail);
        textCol.Children.Add(row.Actions);
        row.Status = Ui.Text("", size: 12, fg: UiTheme.Text3Brush, weight: FontWeight.SemiBold);
        row.Status.VerticalAlignment = VerticalAlignment.Top;
        row.Status.Margin = new Thickness(10, 2, 0, 0);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        g.Children.Add(row.Dot);
        Grid.SetColumn(textCol, 1);
        g.Children.Add(textCol);
        Grid.SetColumn(row.Status, 2);
        g.Children.Add(row.Status);
        row.Root = new Border { Classes = { "tile" }, Child = g };
        return row;
    }

    private Control BuildStepChecks()
    {
        var list = new StackPanel { Spacing = 8 };
        _rowGpu = MakeCheckRow("check.gpu");
        _rowCuda = MakeCheckRow("check.cuda");
        _rowPython = MakeCheckRow("check.python");
        _rowBasalt = MakeCheckRow("check.basalt");
        _rowPyDeps = MakeCheckRow("check.pydeps");
        _rowFfmpeg = MakeCheckRow("check.ffmpeg");
        _rowModels = MakeCheckRow("check.models");
        foreach (var r in AllRows())
        {
            r.SetWork("…");
            list.Children.Add(r.Root);
        }
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var recheck = Ui.LinkBtn(L.T("check.recheck"), () => { if (!_checking) _ = RunChecksAsync(); });
        recheck.HorizontalAlignment = HorizontalAlignment.Left;
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(scroll);
        panel.Children.Add(recheck);
        return panel;
    }

    private async Task RunChecksAsync()
    {
        if (_checking) return;
        _checking = true;
        try
        {
            foreach (var r in AllRows())
            {
                r.Actions.Children.Clear();
                r.SetWork("…");
            }

            // --- GPU ---
            var gpuName = await GetGpuNameAsync();
            if (gpuName == null) _rowGpu.SetProblem(L.T("check.gpuMissing"), warning: true);
            else if (IsRtx40Gpu(gpuName)) _rowGpu.SetOk(L.T("check.gpuOk", gpuName));
            else _rowGpu.SetProblem(L.T("check.gpuNot40", gpuName), warning: true);

            // --- CUDA (cuBLAS 13) ---
            CheckCuda();

            // --- Python (Basalt-RTX40 требует 3.12+) ---
            var pyDir = Platform.PythonExists(_pythonDir) ? _pythonDir : Platform.DetectPythonDir() ?? "";
            var pyVer = pyDir.Length > 0 ? Platform.GetPythonVersion(pyDir) : null;
            if (pyVer != null && !Platform.IsPython312Plus(pyVer))
            {
                // возможно, в системе есть другой, более новый Python
                var alt = Platform.DetectPythonDir() ?? "";
                if (alt.Length > 0 && !string.Equals(alt, pyDir, StringComparison.OrdinalIgnoreCase))
                {
                    var altVer = Platform.GetPythonVersion(alt);
                    if (altVer != null && Platform.IsPython312Plus(altVer)) { pyDir = alt; pyVer = altVer; }
                }
            }
            if (pyVer != null && Platform.IsPython312Plus(pyVer))
            {
                _pythonDir = pyDir;
                _rowPython.SetOk(L.T("check.pythonOk", pyVer, pyDir));
            }
            else if (pyVer != null)
            {
                _rowPython.SetProblem(L.T("check.pythonOld", pyVer));
                AddPythonInstallActions(_rowPython);
            }
            else
            {
                _rowPython.SetProblem(L.T("check.pythonMissing"));
                AddPythonInstallActions(_rowPython);
            }

            // --- Basalt ---
            await CheckBasaltAsync();

            // --- Python-пакеты сервера (.venv / uv sync) ---
            await CheckPythonDepsAsync();

            // --- FFmpeg ---
            await CheckFfmpegAsync();

            // --- модели ---
            CheckModels();
        }
        finally
        {
            _checking = false;
        }
    }

    private CheckRowUi[] AllRows() => new[] { _rowGpu, _rowCuda, _rowPython, _rowBasalt, _rowPyDeps, _rowFfmpeg, _rowModels };

    /// <summary>Basalt-RTX40 рассчитан на RTX 40-серию (Ada, sm_89): RTX 4060…4090, RTX 4000 Ada и т.п.</summary>
    private static bool IsRtx40Gpu(string name) => Regex.IsMatch(name, @"\bRTX\s*40\d\d\b", RegexOptions.IgnoreCase);

    // ------------------------------------------------------------------ CUDA 13 (cuBLAS)

    private void CheckCuda()
    {
        _rowCuda.Actions.Children.Clear();
        var dir = _app.Settings.ServerDir;
        var bin = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "bin");
        var lib = Platform.FindCudaLibrary(bin);
        if (lib != null)
        {
            _rowCuda.SetOk(L.T("check.cudaOk", CudaLabel(lib)));
            return;
        }
        _rowCuda.SetProblem(L.T("check.cudaMissing"), warning: true);
        _rowCuda.Actions.Children.Add(Ui.LinkBtn(L.T("check.cudaOpen"), () => _app.OpenUrl("https://developer.nvidia.com/cuda-downloads")));
        if (Platform.IsLinux) _rowCuda.Actions.Children.Add(Ui.Small(L.T("check.cudaLinuxHint")));
    }

    private static string CudaLabel(string libPath)
    {
        var dir = Path.GetDirectoryName(libPath) ?? libPath;
        var m = Regex.Match(dir, @"(?:CUDA[/\\])?(v?\d+\.\d+)(?:[/\\]|$)", RegexOptions.IgnoreCase);
        return m.Success ? "CUDA " + m.Groups[1].Value.TrimStart('v', 'V') + " · " + dir : dir;
    }

    // ------------------------------------------------------------------ Python-пакеты сервера

    private async Task CheckPythonDepsAsync()
    {
        _rowPyDeps.Actions.Children.Clear();
        var srv = _app.Settings.ServerDir;
        bool hasServer = !string.IsNullOrEmpty(srv) && File.Exists(Platform.BasaltExePath(srv));
        if (!hasServer)
        {
            _rowPyDeps.SetOptional(L.T("check.pydepsNeedBasalt"));
            return;
        }
        var pyDir = Platform.PythonExists(_pythonDir) ? _pythonDir : Platform.DetectPythonDir() ?? "";
        _rowPyDeps.SetWork(L.T("check.pydepsChecking"));
        try
        {
            var r = await PythonEnv.CheckAsync(srv, pyDir);
            if (r.Ok)
            {
                _rowPyDeps.SetOk(L.T("check.pydepsOk", r.SourceLabel, r.Total, r.Total));
                return;
            }
            if (!r.HasPython) _rowPyDeps.SetProblem(L.T("check.pydepsNeedPython"));
            else if (r.Missing.Count > 0) _rowPyDeps.SetProblem(L.T("check.pydepsMissing", string.Join(", ", r.Missing)));
            else _rowPyDeps.SetProblem(L.T("check.pydepsWrong", string.Join("; ", r.Wrong)), warning: true);
            _rowPyDeps.Actions.Children.Add(Ui.Btn(L.T("check.pydepsInstall"), "btn", async () => await InstallPythonDepsAsync()));
        }
        catch (Exception ex)
        {
            _rowPyDeps.SetProblem(L.T("setup.err", ex.Message));
        }
    }

    private async Task InstallPythonDepsAsync()
    {
        if (_installingDeps) return;
        _installingDeps = true;
        try
        {
            _rowPyDeps.Actions.Children.Clear();
            _rowPyDeps.SetWork(L.T("check.pydepsWorking"));
            var srv = _app.Settings.ServerDir;
            var pyDir = Platform.PythonExists(_pythonDir) ? _pythonDir : Platform.DetectPythonDir() ?? "";
            var (ok, err) = await PythonEnv.InstallAsync(_app.Http, srv, pyDir,
                line => Dispatcher.UIThread.Post(() => _rowPyDeps.SetWork(L.T("check.pydepsWorking") + " " + line)),
                CancellationToken.None);
            if (!ok && err != null)
            {
                _rowPyDeps.SetProblem(L.T("setup.err", err));
                _rowPyDeps.Actions.Children.Add(Ui.Btn(L.T("check.pydepsInstall"), "btn", async () => await InstallPythonDepsAsync()));
                return;
            }
            await CheckPythonDepsAsync();
        }
        finally { _installingDeps = false; }
    }

    private void AddPythonInstallActions(CheckRowUi row)
    {
        if (Platform.IsWindows)
            row.Actions.Children.Add(Ui.LinkBtn(L.T("check.pythonOpen"), () => _app.OpenUrl("https://www.python.org/downloads/")));
        else
            row.Actions.Children.Add(Ui.Small("sudo apt install python3  /  sudo dnf install python3"));
    }

    private void CheckModels()
    {
        _rowModels.Actions.Children.Clear();
        if (string.IsNullOrWhiteSpace(_modelsDir)) _modelsDir = Platform.DefaultModelsDir();
        bool exists = false;
        int count = 0;
        try
        {
            exists = Directory.Exists(_modelsDir);
            if (exists) count = Directory.EnumerateFiles(_modelsDir, "*.basalt").Count();
        }
        catch { }
        if (count > 0) _rowModels.SetOk(L.T("check.modelsOk", _modelsDir, count));
        else if (!exists) _rowModels.SetOptional(L.T("check.modelsMissing", _modelsDir));
        else _rowModels.SetOptional(L.T("check.modelsEmpty", _modelsDir));

        if (!exists)
            _rowModels.Actions.Children.Add(Ui.Btn(L.T("check.modelsCreate"), "btn", CreateModelsDir));
        _rowModels.Actions.Children.Add(Ui.LinkBtn(L.T("setup.changeFolder"), async () =>
        {
            var p = await PickFolderAsync(_modelsDir);
            if (p != null) { _modelsDir = p; CheckModels(); }
        }));
    }

    private void CreateModelsDir()
    {
        try
        {
            Directory.CreateDirectory(_modelsDir);
        }
        catch (Exception ex)
        {
            _rowModels.SetProblem(L.T("setup.err", ex.Message));
            return;
        }
        CheckModels();
    }

    private async Task<string?> GetGpuNameAsync()
    {
        var smi = Platform.FindNvidiaSmi();
        if (smi == null) return null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = smi,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[] { "--query-gpu=name", "--format=csv,noheader" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return null;
            var outp = await p.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5));
            try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); } catch { try { p.Kill(true); } catch { } }
            var line = outp.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            return string.IsNullOrEmpty(line) ? null : line;
        }
        catch { return null; }
    }

    private async Task CheckBasaltAsync()
    {
        _rowBasalt.Actions.Children.Clear();
        var dir = _app.Settings.ServerDir;
        if (string.IsNullOrEmpty(dir) || !File.Exists(Platform.BasaltExePath(dir)))
        {
            dir = Platform.FindServerDir() ?? "";
            if (dir.Length > 0)
            {
                _app.Settings.ServerDir = dir;
                _app.Settings.Save();
                _app.ReloadConfig();
            }
        }
        if (dir.Length > 0 && File.Exists(Platform.BasaltExePath(dir)))
        {
            _rowBasalt.SetOk(L.T("check.basaltOk", _app.Settings.Version, dir));
            return;
        }
        _rowBasalt.SetProblem(L.T("check.basaltMissing") + "\n" + L.T("setup.installTo", _installParent));
        _rowBasalt.Actions.Children.Add(Ui.PrimaryBtn(L.T("check.basaltDownload"), async () => await DownloadBasaltAsync()));
        _rowBasalt.Actions.Children.Add(Ui.LinkBtn(L.T("setup.changeFolder"), async () =>
        {
            var p = await PickFolderAsync(_installParent);
            if (p == null) return;
            _installParent = p;
            await CheckBasaltAsync();
        }));
    }

    private async Task DownloadBasaltAsync()
    {
        try
        {
            _rowBasalt.Actions.Children.Clear();
            _rowBasalt.SetWork(L.T("check.basaltWorking"));
            var rel = await _app.Updater.CheckAsync();
            if (rel == null) { _rowBasalt.SetProblem(L.T("setup.err", _app.Updater.LastError ?? L.T("upd.checkFailed"))); return; }
            if (rel.Asset == null) { _rowBasalt.SetProblem(L.T("setup.err", L.T("upd.err.noAsset"))); return; }
            var progress = new Progress<UpdateProgress>(p =>
            {
                if (!string.IsNullOrEmpty(p.Message)) _rowBasalt.SetWork(p.Message);
            });
            Directory.CreateDirectory(_installParent);
            var newDir = await _app.DownloadAndExtractReleaseAsync(rel, _installParent, progress, CancellationToken.None);
            _app.Settings.ServerDir = newDir;
            _app.Settings.Save();
            _app.ReloadConfig();
            _rowBasalt.SetOk(L.T("check.basaltDone", newDir));
            _ = CheckPythonDepsAsync();
            _ = CheckFfmpegAsync();
        }
        catch (Exception ex)
        {
            _rowBasalt.SetProblem(L.T("setup.err", ex.Message));
            _rowBasalt.Actions.Children.Add(Ui.LinkBtn(L.T("check.basaltDownload"), async () => await DownloadBasaltAsync()));
        }
    }

    private async Task CheckFfmpegAsync()
    {
        _rowFfmpeg.Actions.Children.Clear();
        if (Platform.IsLinux)
        {
            bool found = FindFileInPath("ffmpeg") != null || Directory.Exists("/usr/lib/x86_64-linux-gnu") && Directory.EnumerateFiles("/usr/lib/x86_64-linux-gnu", "libavformat.so*").Any();
            if (found) _rowFfmpeg.SetOk(L.T("check.ffmpegOkLinux"));
            else
            {
                _rowFfmpeg.SetOptional(L.T("check.ffmpegMissing"));
                _rowFfmpeg.Actions.Children.Add(Ui.Small(L.T("check.ffmpegLinuxHint")));
            }
            return;
        }
        var dir = _app.Settings.ServerDir;
        var bin = string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir, "bin");
        bool hasServer = bin.Length > 0 && File.Exists(Platform.BasaltExePath(dir));
        if (hasServer)
        {
            if (Ffmpeg.HasDlls(bin)) { _rowFfmpeg.SetOk(L.T("check.ffmpegOk")); return; }
            // уже скачанный заранее FFmpeg — переносим в bin сервера
            if (Ffmpeg.CopyStagedTo(bin)) { _rowFfmpeg.SetOk(L.T("check.ffmpegOk")); return; }
        }
        if (Ffmpeg.HasDlls(Ffmpeg.StagingDir))
        {
            _rowFfmpeg.SetOk(L.T("check.ffmpegStaged"));
            return;
        }
        _rowFfmpeg.SetOptional(L.T("check.ffmpegMissing"));
        // кнопка доступна всегда: если папки Basalt ещё нет, DLL подождут в staging и переедут в bin при установке сервера
        _rowFfmpeg.Actions.Children.Add(Ui.Btn(L.T("check.ffmpegInstall"), "btn", async () => await DownloadFfmpegAsync()));
        await Task.CompletedTask;
    }

    private static string? FindFileInPath(string fileName)
    {
        try
        {
            foreach (var part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var p = Path.Combine(part, fileName);
                if (File.Exists(p)) return p;
            }
        }
        catch { }
        return null;
    }

    private async Task DownloadFfmpegAsync()
    {
        try
        {
            _rowFfmpeg.Actions.Children.Clear();
            _rowFfmpeg.SetWork(L.T("check.ffmpegWorking"));
            await Ffmpeg.DownloadAsync(_app.Http, Ffmpeg.StagingDir, info =>
            {
                Dispatcher.UIThread.Post(() => _rowFfmpeg.SetWork(L.T("check.ffmpegWorking") + " " + info));
            });
            var dir = _app.Settings.ServerDir;
            bool copied = !string.IsNullOrEmpty(dir) && File.Exists(Platform.BasaltExePath(dir))
                && Ffmpeg.CopyStagedTo(Path.Combine(dir, "bin"));
            _rowFfmpeg.SetOk(copied ? L.T("check.ffmpegOk") : L.T("check.ffmpegStaged"));
        }
        catch (Exception ex)
        {
            _rowFfmpeg.SetProblem(L.T("setup.err", ex.Message));
            _rowFfmpeg.Actions.Children.Add(Ui.Btn(L.T("check.ffmpegInstall"), "btn", async () => await DownloadFfmpegAsync()));
        }
    }

    // ------------------------------------------------------------------ шаг 3: папки и запуск

    private Control BuildStepFolders()
    {
        var stack = new StackPanel { Spacing = 10 };

        var inModels = Ui.Input(_modelsDir);
        inModels.TextChanged += (_, _) => _modelsDir = inModels.Text ?? "";
        var browseModels = Ui.Btn(L.T("setup.chooseFolder"), "btn", async () =>
        {
            var p = await PickFolderAsync(_modelsDir);
            if (p != null) inModels.Text = p;
        });

        var inPython = Ui.Input(_pythonDir);
        inPython.TextChanged += (_, _) => _pythonDir = inPython.Text ?? "";
        var autoPython = Ui.Btn(L.T("set.paths.auto"), "btn", () => { inPython.Text = Platform.DetectPythonDir() ?? ""; });

        var inPort = Ui.Input(_port);
        inPort.TextChanged += (_, _) => _port = inPort.Text ?? "";
        inPort.Width = 120;
        inPort.HorizontalAlignment = HorizontalAlignment.Left;

        var tgAuto = Ui.Toggle(_autoStart);
        tgAuto.IsCheckedChanged += (_, _) => _autoStart = tgAuto.IsChecked == true;
        var tgStart = Ui.Toggle(_startAfter);
        tgStart.IsCheckedChanged += (_, _) => _startAfter = tgStart.IsChecked == true;

        var card = new StackPanel { Spacing = 10 };
        card.Children.Add(Ui.FieldRow(L.T("set.paths.modelsDir"), inModels, browseModels));
        card.Children.Add(Ui.FieldRow(L.T("set.paths.python"), inPython, autoPython));
        card.Children.Add(Ui.FieldRow(L.T("set.srv.port"), inPort));
        card.Children.Add(Ui.Row(L.T("set.gen.autostart"), null, tgAuto));
        card.Children.Add(Ui.Row(L.T("setup.startAfter"), null, tgStart));
        stack.Children.Add(Ui.CardRaw(card));
        return stack;
    }

    private async Task<string?> PickFolderAsync(string initial)
    {
        var storage = StorageProvider;
        IStorageFolder? start = null;
        try { if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial)) start = await storage.TryGetFolderFromPathAsync(initial); } catch { }
        var res = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("setup.chooseFolder"), AllowMultiple = false, SuggestedStartLocation = start });
        if (res.Count == 0) return null;
        return res[0].TryGetLocalPath() ?? res[0].Path.LocalPath;
    }

    // ------------------------------------------------------------------ шаг 4: готово

    private Control BuildStepDone()
    {
        var stack = new StackPanel { Spacing = 10 };
        var card = new StackPanel { Spacing = 8 };
        card.Children.Add(Ui.Text("✓ " + L.T("setup.step4"), size: 18, weight: FontWeight.Bold, fg: UiTheme.OkBrush));
        card.Children.Add(Ui.Text(L.T("setup.doneText"), size: 13.5, fg: UiTheme.Text2Brush, wrap: true));
        var serverDir = _app.Settings.ServerDir;
        var info = Ui.Small("", wrap: true);
        info.Text = (string.IsNullOrEmpty(serverDir) ? L.T("check.basaltMissing") : serverDir) + "\n" + L.T("set.paths.modelsDir") + ": " + _modelsDir;
        card.Children.Add(info);
        stack.Children.Add(Ui.CardRaw(card));
        return stack;
    }
}
