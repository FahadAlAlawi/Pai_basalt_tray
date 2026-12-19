using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaiBasaltTray.UI;

/// <summary>Страница «Состояние»: сервер, активная модель, метрики, журнал.</summary>
public sealed class DashboardPage : PageBase
{
    private readonly TextBlock _modelName;
    private readonly TextBlock _stateLine;
    private readonly TextBlock _detailLine;
    private readonly ProgressBar _progress;
    private readonly Button _btnStart, _btnStop, _btnRestart, _btnConsole;

    private readonly ComboBox _combo;
    private readonly Button _btnSwitch, _btnUnload, _btnSleep, _btnPause;
    private readonly TextBlock _modelHint;
    private readonly List<string> _comboAliases = new();
    private string _comboSig = "";
    private bool _comboUpdating;

    private readonly TextBlock _tGpuVal, _tGpuSub, _tVramVal, _tVramSub, _tRamVal, _tRamSub;
    private readonly ProgressBar _tVramBar, _tRamBar;
    private readonly TextBlock _tSpeedVal, _tSpeedSub, _tReqVal, _tReqSub, _tServerVal, _tServerSub;

    private readonly SelectableTextBlock _logText;
    private readonly ScrollViewer _logScroll;
    private string _logCache = "";
    private int _tick;
    private bool _actionBusy;

    protected override string TitleText => L.T("nav.dashboard");
    protected override string SubtitleText => L.T("dash.sub");

    public DashboardPage(TrayApp app) : base(app)
    {
        // ---------- hero ----------
        _modelName = Ui.Text("—", "big");
        _stateLine = Ui.Text("", "state", fg: UiTheme.Text3Brush);
        _detailLine = Ui.Text("", size: 12.5, fg: UiTheme.Text2Brush, wrap: true);
        _progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8, IsVisible = false };
        _btnStart = Ui.PrimaryBtn("▶  " + L.T("dash.btn.start"), async () => await RunActionAsync(async () =>
        {
            var r = await App.Server.StartAsync();
            return r.ok ? Ok() : ApiResult.Fail(r.error ?? L.T("common.unknownError"));
        }));
        _btnStop = Ui.Btn("■  " + L.T("dash.btn.stop"), "btn", async () => await RunActionAsync(async () => { await App.Server.StopAsync(); return Ok(); }));
        _btnRestart = Ui.Btn("⟳  " + L.T("dash.btn.restart"), "btn", async () => await RunActionAsync(async () => { await App.Server.RestartAsync(); return Ok(); }));
        _btnConsole = Ui.Btn(L.T("tray.console") + " ↗", "btn", () => App.OpenUrl(App.Config.BaseUrl));
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        btnRow.Children.Add(_btnStart);
        btnRow.Children.Add(_btnStop);
        btnRow.Children.Add(_btnRestart);
        btnRow.Children.Add(_btnConsole);
        var heroStack = new StackPanel { Spacing = 4 };
        heroStack.Children.Add(_modelName);
        heroStack.Children.Add(_stateLine);
        heroStack.Children.Add(_detailLine);
        heroStack.Children.Add(_progress);
        heroStack.Children.Add(new Border { Height = 10 });
        heroStack.Children.Add(btnRow);
        Stack.Children.Add(Ui.CardRaw(heroStack));

        // ---------- модель ----------
        _combo = new ComboBox { Width = 330, HorizontalAlignment = HorizontalAlignment.Left };
        _combo.SelectionChanged += (_, _) => { if (!_comboUpdating) UpdateModelButtons(); };
        _btnSwitch = Ui.PrimaryBtn(L.T("dash.model.switch"), async () => await SwitchToSelectedAsync(), 120);
        _btnUnload = Ui.Btn(L.T("dash.model.unload"), "btn", async () => await UnloadAsync(), 110);
        _btnSleep = Ui.Btn(L.T("tray.sleep"), "btn", async () => await SleepWakeAsync(), 110);
        _btnPause = Ui.Btn(L.T("dash.model.pause"), "btn", async () => await PauseResumeAsync(), 110);
        _modelHint = Ui.Text("", size: 11.5, fg: UiTheme.Text3Brush, wrap: true);

        var modelRow1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        modelRow1.Children.Add(_combo);
        modelRow1.Children.Add(_btnSwitch);
        var modelRow2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        modelRow2.Children.Add(_btnUnload);
        modelRow2.Children.Add(_btnSleep);
        modelRow2.Children.Add(_btnPause);
        var modelStack = new StackPanel { Spacing = 10 };
        modelStack.Children.Add(modelRow1);
        modelStack.Children.Add(modelRow2);
        modelStack.Children.Add(_modelHint);
        Stack.Children.Add(Ui.Card(modelStack, L.T("dash.model.caption")));

        // ---------- метрики ----------
        var tiles = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 12,
            RowSpacing = 12,
        };
        var tGpu = Ui.Tile("GPU", out _tGpuVal, out _tGpuSub, out _);
        var tVram = Ui.Tile(L.T("dash.tile.vram"), out _tVramVal, out _tVramSub, out _tVramBar);
        var tRam = Ui.Tile(L.T("dash.tile.ram"), out _tRamVal, out _tRamSub, out _tRamBar);
        var tSpeed = Ui.Tile(L.T("dash.tile.speed"), out _tSpeedVal, out _tSpeedSub, out _);
        var tReq = Ui.Tile(L.T("dash.tile.request"), out _tReqVal, out _tReqSub, out _);
        var tServer = Ui.Tile(L.T("dash.tile.server"), out _tServerVal, out _tServerSub, out _);
        var tileList = new[] { tGpu, tVram, tRam, tSpeed, tReq, tServer };
        for (int i = 0; i < tileList.Length; i++)
        {
            Grid.SetRow(tileList[i], i / 3);
            Grid.SetColumn(tileList[i], i % 3);
            tiles.Children.Add(tileList[i]);
        }
        Stack.Children.Add(tiles);

        // ---------- журнал ----------
        _logText = new SelectableTextBlock
        {
            FontFamily = UiTheme.MonoFont,
            FontSize = 12,
            Foreground = UiTheme.Text2Brush,
            TextWrapping = TextWrapping.NoWrap,
        };
        _logScroll = new ScrollViewer
        {
            Height = 110,
            Content = _logText,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var logHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        logHeader.Children.Add(Ui.Caption(L.T("dash.log.caption")));
        var openLink = Ui.LinkBtn(L.T("dash.log.open"), () => App.ShowMain(PageId.Log));
        Grid.SetColumn(openLink, 1);
        logHeader.Children.Add(openLink);
        var logStack = new StackPanel { Spacing = 8 };
        logStack.Children.Add(logHeader);
        logStack.Children.Add(_logScroll);
        Stack.Children.Add(Ui.CardRaw(logStack));

        App.Server.Changed += UpdateView;
        App.Monitor.Changed += UpdateView;
        App.ConfigChanged += UpdateView;
    }

    private static ApiResult Ok() => new() { Ok = true, Status = 200 };

    public override void OnNavigatedTo() => UpdateView();

    // ------------------------------------------------------------------ действия

    private async Task RunActionAsync(Func<Task<ApiResult>> action)
    {
        if (_actionBusy) return;
        _actionBusy = true;
        UpdateView();
        try
        {
            var r = await action();
            if (r is { Ok: false, Error: not null })
                App.ShowError(L.T("dash.err.action"), r.Error);
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("common.error"), ex.Message);
        }
        finally
        {
            _actionBusy = false;
            await App.Server.PollAsync();
        }
    }

    private async Task SwitchToSelectedAsync()
    {
        int idx = _combo.SelectedIndex;
        if (idx < 0 || idx >= _comboAliases.Count) return;
        var alias = _comboAliases[idx];
        await RunActionAsync(() => App.Server.LoadModelAsync(alias));
    }

    private async Task UnloadAsync()
    {
        var s = App.Server.Snapshot;
        if (s.Model == null) return;
        await RunActionAsync(() => App.Server.UnloadModelAsync(s.Model));
    }

    private async Task SleepWakeAsync()
    {
        var s = App.Server.Snapshot;
        if (s.Model == null) return;
        bool asleep = s.Asleep;
        await RunActionAsync(async () =>
        {
            var r = asleep ? await App.Server.WakeModelAsync(s.Model) : await App.Server.SleepModelAsync(s.Model);
            if (!r.Ok && r.Status == 501)
                return ApiResult.Fail(L.T("dash.err.sleepUnsupported"));
            return r;
        });
    }

    private async Task PauseResumeAsync()
    {
        var s = App.Server.Snapshot;
        await RunActionAsync(() => s.Paused ? App.Server.ResumeAsync() : App.Server.PauseAsync());
    }

    private static string StatusRu(string? status, bool asleep) => status switch
    {
        "loaded" => asleep ? L.T("st.asleep") : L.T("st.loaded"),
        "loading" => L.T("st.loading"),
        "failed" => L.T("st.failed"),
        _ => L.T("st.unloaded"),
    };

    private static string StatusMark(string? status, bool asleep) => status switch
    {
        "loaded" => asleep ? "☾" : "●",
        "loading" => "◌",
        "failed" => "✕",
        _ => "○",
    };

    // ------------------------------------------------------------------ обновление вида

    private void UpdateView()
    {
        var s = App.Server.Snapshot;
        var cfg = App.Config;

        string modelShown = s.HttpUp && s.Model != null ? (s.Loading && s.SwapTo != null ? s.SwapTo : s.Model) : (cfg.Models.FirstOrDefault()?.Alias ?? "—");
        Ui.SetText(_modelName, modelShown);

        IBrush stColor;
        string stText, detail;
        double? progress = null;
        bool progressVisible = false, indeterminate = false;

        switch (s.Phase)
        {
            case ServerPhase.Stopped:
                stColor = UiTheme.Text3Brush; stText = L.T("dash.st.stopped");
                detail = cfg.Models.Count == 0
                    ? L.T("dash.st.noModels")
                    : L.T("dash.st.stoppedHint", cfg.BaseUrl);
                break;
            case ServerPhase.Starting:
                stColor = UiTheme.WarnBrush; stText = L.T("dash.st.starting");
                detail = L.T("dash.st.startingHint");
                break;
            case ServerPhase.Stopping:
                stColor = UiTheme.WarnBrush; stText = L.T("dash.st.stopping");
                detail = L.T("dash.st.stoppingHint");
                break;
            case ServerPhase.Error:
                stColor = UiTheme.ErrBrush; stText = L.T("dash.st.error", s.Error ?? L.T("dash.st.notWorking"));
                detail = s.ExitCode != null ? L.T("dash.st.errorExit", s.ExitCode.Value) : L.T("dash.st.seeLog");
                break;
            default: // Running
                if (s.Loading)
                {
                    progress = s.LoadPercent ?? 0;
                    progressVisible = true;
                    indeterminate = s.LoadPercent == null;
                    double pct = s.LoadPercent ?? 0;
                    stColor = UiTheme.WarnBrush;
                    stText = L.T("dash.st.loading", pct);
                    detail = s.SwapFrom != null
                        ? L.T("dash.st.swap", s.SwapFrom, s.SwapTo ?? "", s.SwapPhase ?? "", s.SwapElapsed)
                        : L.T("dash.st.loadingModel", s.Model ?? "");
                }
                else if (s.Paused)
                {
                    stColor = UiTheme.InfoBrush; stText = L.T("dash.st.paused");
                    detail = L.T("dash.st.pausedHint");
                }
                else if (s.Asleep)
                {
                    stColor = UiTheme.InfoBrush; stText = L.T("dash.st.asleep");
                    detail = L.T("dash.st.asleepHint");
                }
                else if (s.Busy)
                {
                    stColor = UiTheme.EmberBrush;
                    if (s.ActivityPhase == "reading")
                    {
                        stText = L.T("dash.st.reading");
                        detail = L.T("dash.st.readingHint", s.PromptTokens, s.ElapsedS);
                    }
                    else
                    {
                        stText = L.T("dash.st.generating", s.TokPerSec ?? 0);
                        detail = L.T("dash.st.generatingHint", s.Generated, s.ElapsedS, s.PromptTokens);
                    }
                }
                else
                {
                    stColor = UiTheme.OkBrush; stText = L.T("dash.st.ready");
                    var ctx = s.CurrentModelInfo?.ContextLength;
                    detail = cfg.BaseUrl + (ctx is > 0 ? L.T("dash.st.ctxSuffix", ctx.Value) : "");
                }
                break;
        }

        Ui.SetText(_stateLine, stText);
        Ui.SetFg(_stateLine, stColor);
        Ui.SetText(_detailLine, detail);
        _progress.IsVisible = progressVisible;
        _progress.IsIndeterminate = indeterminate;
        if (progress is double pv) _progress.Value = pv;

        _btnStart.IsEnabled = !_actionBusy && s.Phase is ServerPhase.Stopped or ServerPhase.Error;
        _btnStop.IsEnabled = !_actionBusy && (s.HttpUp || s.Phase == ServerPhase.Starting);
        _btnRestart.IsEnabled = !_actionBusy && s.Phase != ServerPhase.Stopping;
        _btnConsole.IsEnabled = s.HttpUp;

        // --- карточка модели ---
        var sig = string.Join("|", cfg.Models.Select(m =>
        {
            var i = s.FindModel(m.Alias);
            return $"{m.Alias}:{i?.Status}:{i?.Asleep}:{i?.ContextLength}";
        }));
        if (sig != _comboSig)
        {
            _comboSig = sig;
            int prevIdx = _combo.SelectedIndex;
            var prevAlias = prevIdx >= 0 && prevIdx < _comboAliases.Count ? _comboAliases[prevIdx] : null;
            _comboUpdating = true;
            try
            {
                _combo.Items.Clear();
                _comboAliases.Clear();
                int sel = -1, currentIdx = -1;
                foreach (var m in cfg.Models)
                {
                    var i = s.FindModel(m.Alias);
                    _combo.Items.Add($"{StatusMark(i?.Status, i?.Asleep ?? false)}  {m.Alias} — {StatusRu(i?.Status, i?.Asleep ?? false)}");
                    int myIdx = _comboAliases.Count;
                    _comboAliases.Add(m.Alias);
                    if (prevAlias != null && string.Equals(prevAlias, m.Alias, StringComparison.OrdinalIgnoreCase)) sel = myIdx;
                    if (string.Equals(s.Model, m.Alias, StringComparison.OrdinalIgnoreCase) || string.Equals(s.SwapTo, m.Alias, StringComparison.OrdinalIgnoreCase)) currentIdx = myIdx;
                }
                if (sel < 0) sel = currentIdx >= 0 ? currentIdx : (_combo.ItemCount > 0 ? 0 : -1);
                _combo.SelectedIndex = sel;
            }
            finally { _comboUpdating = false; }
        }
        UpdateModelButtons();

        // --- метрики ---
        var m2 = App.Monitor.Latest;
        var g = m2.Gpu;
        if (g != null)
        {
            Ui.SetText(_tGpuVal, $"{g.UtilPct}%");
            Ui.SetFg(_tGpuVal, g.UtilPct > 0 ? UiTheme.EmberBrush : UiTheme.TextBrush);
            Ui.SetText(_tGpuSub, L.T("dash.tile.gpuSub", g.TempC, g.PowerW, g.PowerLimitW));
            Ui.SetText(_tVramVal, L.T("dash.tile.gibValue", g.MemUsedMiB / 1024.0));
            Ui.SetText(_tVramSub, L.T("dash.tile.ofTotal", g.MemTotalMiB / 1024.0));
            _tVramBar.IsVisible = true;
            double vramRatio = g.MemTotalMiB > 0 ? (double)g.MemUsedMiB / g.MemTotalMiB : 0;
            _tVramBar.Value = Math.Clamp(vramRatio, 0, 1);
            _tVramBar.Foreground = vramRatio > 0.9 ? UiTheme.WarnBrush : UiTheme.EmberBrush;
        }
        else
        {
            Ui.SetText(_tGpuVal, "—");
            Ui.SetText(_tGpuSub, App.Monitor.HasNvidiaSmi ? L.T("dash.tile.waiting") : L.T("dash.tile.noSmi"));
            Ui.SetText(_tVramVal, "—");
            Ui.SetText(_tVramSub, L.T("dash.tile.noData"));
            _tVramBar.IsVisible = false;
        }
        if (m2.HasRam)
        {
            Ui.SetText(_tRamVal, L.T("dash.tile.gibValue", m2.RamUsedGiB));
            Ui.SetText(_tRamSub, L.T("dash.tile.ofTotal", m2.RamTotalGiB));
            _tRamBar.IsVisible = true;
            _tRamBar.Value = m2.RamTotalGiB > 0 ? Math.Clamp(m2.RamUsedGiB / m2.RamTotalGiB, 0, 1) : 0;
            _tRamBar.Foreground = UiTheme.InfoBrush;
        }
        else
        {
            Ui.SetText(_tRamVal, "—");
            Ui.SetText(_tRamSub, L.T("dash.tile.noData"));
            _tRamBar.IsVisible = false;
        }

        if (s.Busy)
        {
            Ui.SetText(_tSpeedVal, L.T("dash.tile.tokS", s.TokPerSec ?? 0));
            Ui.SetFg(_tSpeedVal, UiTheme.EmberBrush);
            Ui.SetText(_tSpeedSub, s.ActivityPhase == "reading" ? L.T("dash.tile.readingPrompt") : L.T("dash.tile.generating"));
            Ui.SetText(_tReqVal, s.ActivityPhase == "reading" ? L.T("dash.tile.reading") : L.T("dash.tile.tokens", s.Generated));
            Ui.SetText(_tReqSub, L.T("dash.tile.reqSub", s.ElapsedS, s.PromptTokens));
        }
        else
        {
            Ui.SetText(_tSpeedVal, s.HttpUp ? L.T("dash.tile.tokS", 0) : "—");
            Ui.SetFg(_tSpeedVal, UiTheme.TextBrush);
            Ui.SetText(_tSpeedSub, s.HttpUp ? L.T("dash.tile.idle") : L.T("tray.serverDown"));
            Ui.SetText(_tReqVal, "—");
            Ui.SetText(_tReqSub, s.HttpUp ? L.T("dash.tile.noRequests") : "—");
        }

        if (s.HttpUp)
        {
            Ui.SetText(_tServerVal, L.T("dash.tile.online"));
            Ui.SetFg(_tServerVal, UiTheme.OkBrush);
            var up = s.StartedAt is DateTime st0 ? FormatUptime(DateTime.Now - st0) : null;
            Ui.SetText(_tServerSub, $"{cfg.ConnectHost}:{cfg.Port}" + (s.Pid is int pid ? $" · PID {pid}" : "") + (up != null ? $" · {up}" : ""));
        }
        else if (s.Phase == ServerPhase.Starting)
        {
            Ui.SetText(_tServerVal, L.T("dash.tile.starting"));
            Ui.SetFg(_tServerVal, UiTheme.WarnBrush);
            Ui.SetText(_tServerSub, L.T("dash.tile.procStarted"));
        }
        else
        {
            Ui.SetText(_tServerVal, L.T("dash.tile.offline"));
            Ui.SetFg(_tServerVal, UiTheme.Text3Brush);
            Ui.SetText(_tServerSub, L.T("tray.serverDown"));
        }

        // --- журнал ---
        if (++_tick % 2 == 0)
        {
            var tail = App.LogTail(5);
            if (tail != _logCache)
            {
                _logCache = tail;
                _logText.Text = tail;
                _logScroll.ScrollToEnd();
            }
        }
    }

    private void UpdateModelButtons()
    {
        var s = App.Server.Snapshot;
        var cfg = App.Config;
        bool running = s.HttpUp;
        bool loading = s.Loading || s.AnyLoading;
        string? selAlias = _combo.SelectedIndex >= 0 && _combo.SelectedIndex < _comboAliases.Count ? _comboAliases[_combo.SelectedIndex] : null;
        var curInfo = s.Model != null ? s.FindModel(s.Model) : null;

        _btnSwitch.IsEnabled = !_actionBusy && running && !loading && selAlias != null
            && !string.Equals(selAlias, s.Model, StringComparison.OrdinalIgnoreCase);
        _btnUnload.IsEnabled = !_actionBusy && running && !loading && curInfo?.IsLoaded == true && !s.Busy;
        bool asleep = s.Asleep;
        _btnSleep.Content = asleep ? L.T("tray.wake") : L.T("tray.sleep");
        _btnSleep.IsEnabled = !_actionBusy && running && !loading && curInfo?.IsLoaded == true && (asleep || !s.Busy);
        _btnPause.Content = s.Paused ? L.T("dash.model.resume") : L.T("dash.model.pause");
        _btnPause.IsEnabled = !_actionBusy && running && (s.Paused || !s.Busy);
        _combo.IsEnabled = running && cfg.Models.Count > 0;

        var hintParts = cfg.Models.Select(m =>
        {
            var i = s.FindModel(m.Alias);
            return $"{m.Alias} — {(s.HttpUp ? StatusRu(i?.Status, i?.Asleep ?? false) : "—")}";
        });
        string hint = string.Join("  ·  ", hintParts);
        if (cfg.Models.Count > 0) hint += "   ·   " + L.T("dash.model.restartNote");
        Ui.SetText(_modelHint, hint);
    }

    private static string FormatUptime(TimeSpan t)
    {
        if (t.TotalHours >= 1) return L.T("dash.up.hm", (int)t.TotalHours, t.Minutes);
        if (t.TotalMinutes >= 1) return L.T("dash.up.ms", t.Minutes, t.Seconds);
        return L.T("dash.up.s", Math.Max(0, t.Seconds));
    }
}
