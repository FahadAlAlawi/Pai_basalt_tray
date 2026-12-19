using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json.Nodes;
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

    private CheckRowUi _rowGpu = null!, _rowPython = null!, _rowFfmpeg = null!, _rowBasalt = null!, _rowModels = null!;
    private bool _checking;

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
        Height = 640;
        MinWidth = 700;
        MinHeight = 560;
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
        _rowPython = MakeCheckRow("check.python");
        _rowFfmpeg = MakeCheckRow("check.ffmpeg");
        _rowBasalt = MakeCheckRow("check.basalt");
        _rowModels = MakeCheckRow("check.models");
        foreach (var r in new[] { _rowGpu, _rowPython, _rowFfmpeg, _rowBasalt, _rowModels })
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
            foreach (var r in new[] { _rowGpu, _rowPython, _rowFfmpeg, _rowBasalt, _rowModels })
            {
                r.Actions.Children.Clear();
                r.SetWork("…");
            }

            // --- GPU ---
            var gpuName = await GetGpuNameAsync();
            if (gpuName != null) _rowGpu.SetOk(L.T("check.gpuOk", gpuName));
            else _rowGpu.SetProblem(L.T("check.gpuMissing"), warning: true);

            // --- Python ---
            var pyDir = Platform.PythonExists(_pythonDir) ? _pythonDir : Platform.DetectPythonDir() ?? "";
            var pyVer = pyDir.Length > 0 ? Platform.GetPythonVersion(pyDir) : null;
            if (pyVer != null)
            {
                var major = pyVer.Split('.')[0];
                if (int.TryParse(major, out var mj) && mj >= 3)
                {
                    _pythonDir = pyDir;
                    _rowPython.SetOk(L.T("check.pythonOk", pyVer, pyDir));
                }
                else _rowPython.SetProblem(L.T("check.pythonOld", pyVer));
            }
            else if (pyVer != null) _rowPython.SetProblem(L.T("check.pythonOld", pyVer));
            else
            {
                _rowPython.SetProblem(L.T("check.pythonMissing"));
                if (Platform.IsWindows)
                    _rowPython.Actions.Children.Add(Ui.LinkBtn(L.T("check.pythonOpen"), () => _app.OpenUrl("https://www.python.org/downloads/")));
                else
                    _rowPython.Actions.Children.Add(Ui.Small("sudo apt install python3  /  sudo dnf install python3"));
            }

            // --- Basalt ---
            await CheckBasaltAsync();

            // --- FFmpeg ---
            await CheckFfmpegAsync();

            // --- модели ---
            if (string.IsNullOrWhiteSpace(_modelsDir)) _modelsDir = Platform.DefaultModelsDir();
            int count = 0;
            try
            {
                if (Directory.Exists(_modelsDir)) count = Directory.EnumerateFiles(_modelsDir, "*.basalt").Count();
            }
            catch { }
            if (count > 0) _rowModels.SetOk(L.T("check.modelsOk", _modelsDir, count));
            else _rowModels.SetOptional(L.T("check.modelsEmpty", _modelsDir));
        }
        finally
        {
            _checking = false;
        }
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
        _rowBasalt.SetProblem(L.T("check.basaltMissing"));
        _rowBasalt.Actions.Children.Add(Ui.LinkBtn(L.T("check.basaltDownload"), async () => await DownloadBasaltAsync()));
        _rowBasalt.Actions.Children.Add(Ui.Small("→ " + _installParent));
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
            _ = CheckFfmpegAsync();
        }
        catch (Exception ex)
        {
            _rowBasalt.SetProblem(L.T("setup.err", ex.Message));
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
        bool ok = false;
        if (bin.Length > 0 && Directory.Exists(bin))
        {
            try
            {
                var files = Directory.GetFiles(bin, "*.dll").Select(Path.GetFileName).ToList();
                ok = files.Any(f => f != null && f.StartsWith("avformat", StringComparison.OrdinalIgnoreCase))
                    && files.Any(f => f != null && f.StartsWith("avcodec", StringComparison.OrdinalIgnoreCase));
            }
            catch { }
        }
        if (ok) _rowFfmpeg.SetOk(L.T("check.ffmpegOk"));
        else
        {
            _rowFfmpeg.SetOptional(L.T("check.ffmpegMissing"));
            if (bin.Length > 0 && File.Exists(_app.Settings.ExePath))
                _rowFfmpeg.Actions.Children.Add(Ui.LinkBtn(L.T("check.ffmpegInstall"), async () => await DownloadFfmpegAsync(bin!)));
            else
                _rowFfmpeg.Actions.Children.Add(Ui.Small(L.T("check.ffmpegNeedBasalt")));
        }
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

    private async Task DownloadFfmpegAsync(string binDir)
    {
        try
        {
            _rowFfmpeg.Actions.Children.Clear();
            _rowFfmpeg.SetWork(L.T("check.ffmpegWorking"));
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/BtbN/FFmpeg-Builds/releases/latest");
            req.Headers.UserAgent.ParseAdd("PaiBasaltTray/1.0");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await _app.Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) throw new Exception($"GitHub API: HTTP {(int)resp.StatusCode}");
            var node = JsonNode.Parse(await resp.Content.ReadAsStringAsync()) as JsonObject;
            string url = "", name = "";
            if (node?["assets"] is JsonArray arr)
            {
                foreach (var a in arr.OfType<JsonObject>())
                {
                    var n = J.S(a["name"]) ?? "";
                    if (n.EndsWith("win64-lgpl-shared.zip", StringComparison.OrdinalIgnoreCase))
                    {
                        url = J.S(a["browser_download_url"]) ?? "";
                        name = n;
                        break;
                    }
                }
            }
            if (url.Length == 0) throw new Exception("FFmpeg asset not found");
            var tmpZip = Path.Combine(Path.GetTempPath(), "PaiBasaltTray", name);
            Directory.CreateDirectory(Path.GetDirectoryName(tmpZip)!);
            using (var r2 = await _app.Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                r2.EnsureSuccessStatusCode();
                var total = r2.Content.Headers.ContentLength ?? 0;
                await using var src = await r2.Content.ReadAsStreamAsync();
                await using var fs = File.Create(tmpZip);
                var buf = new byte[1 << 20];
                long got = 0;
                int n;
                var sw = Stopwatch.StartNew();
                long last = 0;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n));
                    got += n;
                    if (sw.ElapsedMilliseconds - last > 250)
                    {
                        last = sw.ElapsedMilliseconds;
                        _rowFfmpeg.SetWork(L.T("check.ffmpegWorking") + $" {ModelStore.FormatBytes(got)}" + (total > 0 ? " / " + ModelStore.FormatBytes(total) : ""));
                    }
                }
            }
            Directory.CreateDirectory(binDir);
            using (var zip = ZipFile.OpenRead(tmpZip))
            {
                foreach (var e in zip.Entries)
                {
                    var full = e.FullName.Replace('\\', '/');
                    if (!full.Contains("/bin/") || !full.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                    var fileName = Path.GetFileName(full);
                    if (!(fileName.StartsWith("av", StringComparison.OrdinalIgnoreCase) || fileName.StartsWith("sw", StringComparison.OrdinalIgnoreCase))) continue;
                    e.ExtractToFile(Path.Combine(binDir, fileName), overwrite: true);
                }
            }
            try { File.Delete(tmpZip); } catch { }
            _rowFfmpeg.SetOk(L.T("check.ffmpegDone"));
        }
        catch (Exception ex)
        {
            _rowFfmpeg.SetProblem(L.T("setup.err", ex.Message));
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
