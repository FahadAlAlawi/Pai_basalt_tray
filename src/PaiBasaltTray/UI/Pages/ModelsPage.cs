using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PaiBasaltTray.UI;

/// <summary>Страница «Модели»: установленные модели (конфиг) и каталог для скачивания.</summary>
public sealed class ModelsPage : PageBase
{
    private sealed class InstalledRow
    {
        public ModelEntry? Entry;
        public string Path = "";
        public string Alias = "";
        public long Size;
        public bool FileExists;
        public Border? RowUi;
        public bool InConfig => Entry != null;
    }

    private sealed class CatalogRow
    {
        public PackFile Pack = null!;
        public CatalogModel Model = null!;
        public TextBlock StatusCell = null!;
        public Button ActionBtn = null!;
    }

    // установленные
    private readonly StackPanel _installedRows = new() { Spacing = 2 };
    private readonly TextBlock _lblInstalledInfo;
    private readonly Button _btnAddFile, _btnEdit, _btnAddToConfig, _btnRemoveConfig, _btnDeleteFile, _btnOpenDir;
    private List<InstalledRow> _installed = new();
    private int _selectedInstalled = -1;
    private string _installedSig = "";
    private string _installedStatusSig = "";

    // каталог
    private readonly StackPanel _catalogRows = new() { Spacing = 2 };
    private readonly TextBlock _lblCatalogStatus;
    private readonly Button _btnRefreshCatalog;
    private readonly List<CatalogRow> _catalogRowsUi = new();
    private List<CatalogModel> _catalog = new();
    private bool _catalogLoading, _catalogLoaded;
    private readonly HashSet<string> _handledDone = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _timer;
    private int _tick;

    protected override string TitleText => L.T("tray.models");
    protected override string SubtitleText => L.T("models.sub");

    public ModelsPage(TrayApp app) : base(app)
    {
        // ---------- установленные ----------
        _lblInstalledInfo = Ui.Text("", size: 11.5, fg: UiTheme.Text3Brush);
        _lblInstalledInfo.TextTrimming = TextTrimming.CharacterEllipsis;
        var instHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        instHeader.Children.Add(Ui.Caption(L.T("models.inst.caption")));
        _lblInstalledInfo.TextAlignment = TextAlignment.Right;
        _lblInstalledInfo.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_lblInstalledInfo, 1);
        instHeader.Children.Add(_lblInstalledInfo);

        _btnAddFile = Ui.Btn(L.T("models.btn.addFile"), "btn", AddFromFile);
        _btnEdit = Ui.Btn(L.T("models.btn.edit"), "btn", EditSelected);
        _btnAddToConfig = Ui.Btn(L.T("models.btn.toConfig"), "btn", AddSelectedToConfig);
        _btnRemoveConfig = Ui.Btn(L.T("models.btn.fromConfig"), "btn", RemoveSelectedFromConfig);
        _btnDeleteFile = Ui.DangerBtn(L.T("models.btn.delete"), DeleteSelectedFile);
        _btnOpenDir = Ui.Btn(L.T("models.btn.folder"), "btn", () => App.OpenFolder(CurrentModelsDir()));
        var instButtons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { _btnAddFile, _btnEdit, _btnAddToConfig, _btnRemoveConfig, _btnDeleteFile, _btnOpenDir })
        {
            b.Margin = new Thickness(0, 0, 6, 0);
            instButtons.Children.Add(b);
        }

        var instStack = new StackPanel { Spacing = 10 };
        instStack.Children.Add(instHeader);
        instStack.Children.Add(TableHeader(
            ("", new GridLength(24)), (L.T("col.model"), new GridLength(150)), (L.T("col.file"), new GridLength(1, GridUnitType.Star)),
            (L.T("col.size"), new GridLength(86)), (L.T("col.serverStatus"), new GridLength(140)), ("GPU", new GridLength(40)),
            (L.T("col.ctx"), new GridLength(72)), ("KV", new GridLength(46))));
        var instScroll = new ScrollViewer { Height = 150, Content = _installedRows, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        instStack.Children.Add(instScroll);
        instStack.Children.Add(instButtons);
        Stack.Children.Add(Ui.CardRaw(instStack));

        // ---------- каталог ----------
        _lblCatalogStatus = Ui.Text("", size: 11.5, fg: UiTheme.Text3Brush);
        _lblCatalogStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        _lblCatalogStatus.TextAlignment = TextAlignment.Right;
        _btnRefreshCatalog = Ui.Btn(L.T("models.cat.refresh"), "btn", async () => await LoadCatalogAsync(true));
        _btnRefreshCatalog.FontSize = 12;
        _btnRefreshCatalog.Padding = new Thickness(10, 4);
        _btnRefreshCatalog.MinHeight = 28;
        var catHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
        catHeader.Children.Add(Ui.Caption(L.T("models.cat.caption")));
        Grid.SetColumn(_lblCatalogStatus, 1);
        catHeader.Children.Add(_lblCatalogStatus);
        Grid.SetColumn(_btnRefreshCatalog, 2);
        catHeader.Children.Add(_btnRefreshCatalog);

        var catStack = new StackPanel { Spacing = 10 };
        catStack.Children.Add(catHeader);
        catStack.Children.Add(TableHeader(
            (L.T("col.model"), new GridLength(1.15, GridUnitType.Star)), (L.T("col.pack"), new GridLength(1.7, GridUnitType.Star)),
            (L.T("col.size"), new GridLength(84)), (L.T("col.status"), new GridLength(150)), (L.T("col.action"), new GridLength(86))));
        var catScroll = new ScrollViewer { Height = 330, Content = _catalogRows, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        catStack.Children.Add(catScroll);
        Stack.Children.Add(Ui.CardRaw(catStack));

        App.ConfigChanged += () => { RefreshInstalled(); RebuildCatalogRows(); };
        App.Server.Changed += OnServerChanged;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Tick();
    }

    public override void OnNavigatedTo()
    {
        RefreshInstalled();
        if (!_catalogLoaded && !_catalogLoading) _ = LoadCatalogAsync(false);
        _timer.Start();
        Tick();
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_catalogLoaded) _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    // ------------------------------------------------------------------ установленные

    private string CurrentModelsDir()
    {
        var dir = App.Settings.ModelsDir;
        if (!string.IsNullOrWhiteSpace(dir)) return dir;
        var row = SelectedInstalled();
        if (row != null)
        {
            var d = Path.GetDirectoryName(row.Path);
            if (!string.IsNullOrEmpty(d)) return d;
        }
        return App.Settings.ServerDir;
    }

    private InstalledRow? SelectedInstalled() =>
        _selectedInstalled >= 0 && _selectedInstalled < _installed.Count ? _installed[_selectedInstalled] : null;

    private string ResolveModelPath(string p)
    {
        if (string.IsNullOrWhiteSpace(p)) return p;
        if (Path.IsPathRooted(p)) return p;
        var cfgDir = Path.GetDirectoryName(App.Settings.ConfigFile) ?? App.Settings.ServerDir;
        try { return Path.GetFullPath(Path.Combine(cfgDir, p)); } catch { return p; }
    }

    private void RefreshInstalled()
    {
        var cfg = App.Config;
        var rows = new List<InstalledRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in cfg.Models)
        {
            var full = ResolveModelPath(m.ModelPath);
            bool exists = false;
            long size = 0;
            try { var fi = new FileInfo(full); exists = fi.Exists; if (exists) size = fi.Length; } catch { }
            rows.Add(new InstalledRow { Entry = m, Path = full, Alias = m.Alias, Size = size, FileExists = exists });
            seen.Add(BasaltConfig.NormPath(full));
        }
        var modelsDir = App.Settings.ModelsDir;
        if (!string.IsNullOrEmpty(modelsDir) && Directory.Exists(modelsDir))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(modelsDir, "*.basalt").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (!seen.Add(BasaltConfig.NormPath(f))) continue;
                    long size = 0;
                    try { size = new FileInfo(f).Length; } catch { }
                    rows.Add(new InstalledRow { Entry = null, Path = f, Alias = Path.GetFileNameWithoutExtension(f), Size = size, FileExists = true });
                }
            }
            catch { }
        }

        var sig = string.Join("|", rows.Select(r => $"{r.InConfig}:{r.Alias}:{r.Path}:{r.Size}:{r.FileExists}"));
        if (sig == _installedSig && _installedRows.Children.Count == rows.Count)
        {
            _installed = rows;
            UpdateInstalledStatuses();
            return;
        }
        var prevSel = SelectedInstalled()?.Path;
        _installed = rows;
        _installedSig = sig;
        _selectedInstalled = -1;
        _installedRows.Children.Clear();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            int idx = i;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("24,150,*,86,140,40,72,46"), Margin = new Thickness(6, 5) };
            void Add(Control c, int col) { Grid.SetColumn(c, col); g.Children.Add(c); }
            Add(Ui.Text(r.InConfig ? "✓" : "—", size: 13, fg: r.InConfig ? UiTheme.OkBrush : UiTheme.Text3Brush), 0);
            var alias = Ui.Text(r.Alias, size: 13);
            alias.TextTrimming = TextTrimming.CharacterEllipsis;
            alias.Margin = new Thickness(8, 0, 0, 0);
            Add(alias, 1);
            var file = Cell(r.Path, secondary: true);
            file.Foreground = r.FileExists ? UiTheme.Text2Brush : UiTheme.ErrBrush;
            ToolTip.SetTip(file, r.Path);
            Add(file, 2);
            Add(Cell(r.FileExists ? ModelStore.FormatBytes(r.Size) : "—", secondary: true), 3);
            var status = Cell("");
            Add(status, 4);
            Add(Cell(r.Entry != null && r.Entry.Gpu.Length > 0 ? r.Entry.Gpu : "", secondary: true), 5);
            Add(Cell(r.Entry?.MaxContext is int mc && mc > 0 ? $"{mc:N0}" : "", secondary: true), 6);
            Add(Cell(r.Entry != null && r.Entry.Kv.Length > 0 ? r.Entry.Kv : "", secondary: true), 7);
            var border = new Border
            {
                Child = g,
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Tag = status,
            };
            border.PointerPressed += (_, _) => SelectInstalled(idx);
            r.RowUi = border;
            _installedRows.Children.Add(border);
        }
        if (prevSel != null)
        {
            int idx = _installed.FindIndex(r => string.Equals(r.Path, prevSel, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) SelectInstalled(idx);
        }
        _installedStatusSig = "";
        UpdateInstalledStatuses();
        UpdateInstalledButtons();
    }

    private void SelectInstalled(int idx)
    {
        _selectedInstalled = idx;
        for (int i = 0; i < _installedRows.Children.Count && i < _installed.Count; i++)
        {
            if (_installedRows.Children[i] is Border b)
                b.Background = i == idx ? UiTheme.RaisedBrush : Brushes.Transparent;
        }
        UpdateInstalledButtons();
        UpdateInstalledInfo();
    }

    private void UpdateInstalledStatuses()
    {
        var s = App.Server.Snapshot;
        var sig = string.Join("|", _installed.Select(r =>
        {
            var i = r.InConfig ? s.FindModel(r.Alias) : null;
            return $"{r.Alias}:{(s.HttpUp ? i?.Status : "-")}:{i?.Asleep}";
        }));
        if (sig == _installedStatusSig && _installedRows.Children.Count == _installed.Count) return;
        _installedStatusSig = sig;
        for (int i = 0; i < _installed.Count && i < _installedRows.Children.Count; i++)
        {
            var r = _installed[i];
            string status;
            IBrush color;
            if (!r.InConfig) { status = L.T("models.st.notInConfig"); color = UiTheme.Text3Brush; }
            else if (!s.HttpUp) { status = L.T("models.st.serverOff"); color = UiTheme.Text2Brush; }
            else
            {
                var mi = s.FindModel(r.Alias);
                if (mi == null) { status = L.T("models.st.notInServer"); color = UiTheme.Text2Brush; }
                else switch (mi.Status)
                {
                    case "loaded": status = mi.Asleep ? L.T("st.asleep") : L.T("st.loaded"); color = UiTheme.OkBrush; break;
                    case "loading": status = L.T("st.loading"); color = UiTheme.WarnBrush; break;
                    case "failed": status = L.T("st.failed"); color = UiTheme.ErrBrush; break;
                    default: status = L.T("st.unloaded"); color = UiTheme.Text2Brush; break;
                }
            }
            if (_installedRows.Children[i] is Border b && b.Tag is TextBlock tb)
            {
                Ui.SetText(tb, status);
                tb.Foreground = color;
            }
        }
    }

    private void UpdateInstalledButtons()
    {
        var row = SelectedInstalled();
        _btnEdit.IsEnabled = row?.Entry != null;
        _btnAddToConfig.IsEnabled = row != null && row.Entry == null && row.FileExists;
        _btnRemoveConfig.IsEnabled = row?.Entry != null;
        _btnDeleteFile.IsEnabled = row != null && row.FileExists;
    }

    private void UpdateInstalledInfo()
    {
        var row = SelectedInstalled();
        if (row == null)
        {
            var dir = App.Settings.ModelsDir;
            Ui.SetText(_lblInstalledInfo, string.IsNullOrEmpty(dir) ? L.T("models.inst.noDir") : L.T("models.inst.modelsDir", dir));
            _lblInstalledInfo.Foreground = UiTheme.Text3Brush;
            return;
        }
        Ui.SetText(_lblInstalledInfo, row.Entry != null
            ? L.T("models.info.model", row.Alias, row.Path)
            : L.T("models.info.foundNotAdded", row.Path));
        _lblInstalledInfo.Foreground = row.Entry == null ? UiTheme.WarnBrush : UiTheme.Text3Brush;
    }

    private void SetInstalledInfo(string text)
    {
        _lblInstalledInfo.Foreground = UiTheme.Text2Brush;
        Ui.SetText(_lblInstalledInfo, text);
    }

    private Task Info(string text) => MsgBox.InfoAsync(App.ActiveOwner, "Pai Basalt Tray", text);

    private async void AddFromFile()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage == null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L.T("models.dlg.pickTitle"),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Basalt") { Patterns = new[] { "*.basalt" } },
                FilePickerFileTypes.All,
            },
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrEmpty(path)) return;
        if (App.Config.HasModelPath(path))
        {
            await Info(L.T("models.msg.alreadyInConfig"));
            return;
        }
        var alias = MakeUniqueAlias(Path.GetFileNameWithoutExtension(path));
        try
        {
            App.RefreshConfigIfChanged();
            var entry = App.Config.AddModel(path, alias);
            ApplyCatalogRecommendation(entry, path);
            App.Config.Save();
            App.ReloadConfig();
            RefreshInstalled();
            SetInstalledInfo(L.T("models.info.added", alias));
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("models.err.add"), ex.Message);
        }
    }

    /// <summary>Подставляет в новую запись рекомендованные kv/max-context из каталога (поле "recommend" в models.json).</summary>
    private void ApplyCatalogRecommendation(ModelEntry entry, string modelPath)
    {
        var rec = ModelStore.FindRecommendation(App.Settings.ServerDir, modelPath);
        if (rec is not { } r) return;
        if (string.IsNullOrEmpty(entry.Kv) && !string.IsNullOrWhiteSpace(r.kv)) entry.Kv = r.kv!;
        if (entry.MaxContext is null or <= 0 && r.context is int ctx && ctx > 0) entry.MaxContext = ctx;
    }

    private string MakeUniqueAlias(string alias)
    {
        var existing = new HashSet<string>(App.Config.Models.Select(m => m.Alias), StringComparer.OrdinalIgnoreCase);
        if (!existing.Contains(alias)) return alias;
        for (int i = 2; i < 100; i++)
        {
            var cand = $"{alias} ({i})";
            if (!existing.Contains(cand)) return cand;
        }
        return alias + " " + DateTime.Now.Ticks;
    }

    private async void EditSelected()
    {
        var row = SelectedInstalled();
        if (row?.Entry == null) return;
        // пока открыт диалог, конфиг могли изменить на диске — после закрытия берём свежую копию и ищем запись заново
        var origPath = row.Entry.ModelPath;
        var origAlias = row.Entry.Alias;
        var dlg = new ModelEditDialog(row.Entry.Clone(), App.Settings.ServerDir);
        var result = await dlg.ShowDialog<ModelEntry?>(TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException());
        if (result == null) return;
        App.RefreshConfigIfChanged();
        var entry = App.Config.FindModel(origPath) ?? App.Config.FindModel(origAlias) ?? row.Entry;
        entry.ModelPath = result.ModelPath;
        entry.Alias = result.Alias;
        entry.Gpu = result.Gpu;
        entry.MaxContext = result.MaxContext;
        entry.Kv = result.Kv;
        entry.Vision = result.Vision;
        entry.ReasoningEffort = result.ReasoningEffort;
        entry.ExpertCache = result.ExpertCache;
        entry.Spec = result.Spec;
        entry.Temperature = result.Temperature;
        entry.TopP = result.TopP;
        entry.TopK = result.TopK;
        entry.MinP = result.MinP;
        entry.PresencePenalty = result.PresencePenalty;
        entry.FrequencyPenalty = result.FrequencyPenalty;
        entry.RepetitionPenalty = result.RepetitionPenalty;
        entry.PenaltyLastN = result.PenaltyLastN;
        entry.Seed = result.Seed;
        entry.ThinkingLoopTokens = result.ThinkingLoopTokens;
        entry.ThinkingCycleTokens = result.ThinkingCycleTokens;
        entry.ThinkingMaxCodeblocks = result.ThinkingMaxCodeblocks;
        try
        {
            App.Config.Save();
            App.ReloadConfig();
            RefreshInstalled();
            SetInstalledInfo(L.T("models.info.saved"));
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("models.err.save"), ex.Message);
        }
    }

    private void AddSelectedToConfig()
    {
        var row = SelectedInstalled();
        if (row == null || row.Entry != null) return;
        try
        {
            App.RefreshConfigIfChanged();
            var alias = MakeUniqueAlias(row.Alias);
            var entry = App.Config.AddModel(row.Path, alias);
            ApplyCatalogRecommendation(entry, row.Path);
            App.Config.Save();
            App.ReloadConfig();
            RefreshInstalled();
            SetInstalledInfo(L.T("models.info.added", alias));
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("models.err.saveConfig"), ex.Message);
        }
    }

    private async void RemoveSelectedFromConfig()
    {
        var row = SelectedInstalled();
        if (row?.Entry == null) return;
        if (!await App.ConfirmAsync("Pai Basalt Tray", L.T("models.confirm.remove", row.Alias))) return;
        try
        {
            App.Config.RemoveModel(row.Entry);
            App.Config.Save();
            App.ReloadConfig();
            RefreshInstalled();
            SetInstalledInfo(L.T("models.info.removed", row.Alias));
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("models.err.saveConfig"), ex.Message);
        }
    }

    private async void DeleteSelectedFile()
    {
        var row = SelectedInstalled();
        if (row == null || !row.FileExists) return;
        var text = L.T("models.confirm.delFile", row.Path, ModelStore.FormatBytes(row.Size));
        if (row.Entry != null) text += L.T("models.confirm.delFileCfg");
        text += L.T("models.confirm.delFileHint");
        if (!await MsgBox.ConfirmAsync(App.ActiveOwner, L.T("models.confirm.delTitle"), text)) return;
        try
        {
            if (File.Exists(row.Path)) File.Delete(row.Path);
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("models.err.delFile"), ex.Message + L.T("models.err.delFileBusy"));
            return;
        }
        try
        {
            if (row.Entry != null)
            {
                App.Config.RemoveModel(row.Entry);
                App.Config.Save();
                App.ReloadConfig();
            }
            RefreshInstalled();
            SetInstalledInfo(L.T("models.info.fileDeleted", row.Path));
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("models.err.delCfg"), ex.Message);
        }
    }

    private void OnServerChanged() => UpdateInstalledStatuses();

    // ------------------------------------------------------------------ каталог

    private async Task LoadCatalogAsync(bool refresh)
    {
        if (_catalogLoading) return;
        _catalogLoading = true;
        _btnRefreshCatalog.IsEnabled = false;
        if (!_catalogLoaded)
        {
            _lblCatalogStatus.Foreground = UiTheme.Text3Brush;
            Ui.SetText(_lblCatalogStatus, L.T("models.cat.loading"));
        }
        try
        {
            var (models, err) = await App.Store.LoadCatalogAsync(App.Settings.ServerDir, refresh);
            _catalog = models;
            _catalogLoaded = true;
            _lblCatalogStatus.Foreground = err == null ? UiTheme.Text3Brush : UiTheme.WarnBrush;
            Ui.SetText(_lblCatalogStatus, err ?? L.T("models.cat.loaded", models.Count, models.Sum(m => m.Packs.Count), DateTime.Now.ToString("HH:mm", L.Culture)));
        }
        catch (Exception ex)
        {
            _lblCatalogStatus.Foreground = UiTheme.WarnBrush;
            Ui.SetText(_lblCatalogStatus, L.T("models.cat.error", ex.Message));
        }
        finally
        {
            _catalogLoading = false;
            _btnRefreshCatalog.IsEnabled = true;
        }
        RebuildCatalogRows();
    }

    private void RebuildCatalogRows()
    {
        _catalogRowsUi.Clear();
        _catalogRows.Children.Clear();
        if (_catalog.Count == 0) return;
        foreach (var m in _catalog)
        {
            if (m.Packs.Count == 0)
            {
                var note = m.Error != null ? L.T("models.cat.noHf") : L.T("models.cat.noPack");
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("1.15*,1.7*,84,150,86"), Margin = new Thickness(6, 5) };
                var name = Cell(m.Name, secondary: true);
                g.Children.Add(name);
                var n = Cell(m.Error ?? note, secondary: true);
                Grid.SetColumn(n, 1);
                g.Children.Add(n);
                _catalogRows.Children.Add(new Border { Child = g });
                continue;
            }
            foreach (var p in m.PacksForDisplay)
            {
                var row = new CatalogRow { Pack = p, Model = m };
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("1.15*,1.7*,84,150,86"), Margin = new Thickness(6, 5) };
                g.Children.Add(Cell(m.Name));
                var pack = Cell(p.FileName, secondary: true);
                ToolTip.SetTip(pack, p.Url);
                Grid.SetColumn(pack, 1);
                g.Children.Add(pack);
                var size = Cell(ModelStore.FormatBytes(p.Size), secondary: true);
                Grid.SetColumn(size, 2);
                g.Children.Add(size);
                var status = Cell("", secondary: true);
                Grid.SetColumn(status, 3);
                g.Children.Add(status);
                row.StatusCell = status;
                var action = Ui.LinkBtn("", () => CatalogAction(row));
                action.Padding = new Thickness(6, 2);
                action.MinHeight = 22;
                action.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(action, 4);
                g.Children.Add(action);
                row.ActionBtn = action;
                _catalogRows.Children.Add(new Border { Child = g });
                _catalogRowsUi.Add(row);
            }
        }
        UpdateCatalogRows();
    }

    private static string TargetPathOf(PackFile pack, string modelsDir) =>
        string.IsNullOrWhiteSpace(modelsDir) ? "" : Path.Combine(modelsDir, pack.FileName);

    private (string status, string action, bool clickable, IBrush color) DescribeCatalogRow(CatalogRow row)
    {
        var pack = row.Pack;
        var modelsDir = App.Settings.ModelsDir;
        var target = TargetPathOf(pack, modelsDir);
        if (string.IsNullOrWhiteSpace(modelsDir))
            return (L.T("models.cat.needDir"), L.T("models.cat.download"), true, UiTheme.WarnBrush);

        if (File.Exists(target) && !IsActiveDownload(target))
        {
            var inCfg = App.Config.HasModelPath(target);
            return inCfg
                ? (L.T("models.cat.installed"), "", false, UiTheme.OkBrush)
                : (L.T("models.cat.onDisk"), "", false, UiTheme.OkBrush);
        }

        DownloadState? d;
        lock (App.Store.Downloads) App.Store.Downloads.TryGetValue(target, out d);
        if (d != null)
        {
            switch (d.Phase)
            {
                case "downloading":
                    return (L.T("models.cat.downloading", d.Percent, ModelStore.FormatBytes(d.Speed)), L.T("models.cat.cancel"), true, UiTheme.WarnBrush);
                case "verifying":
                    return (L.T("models.cat.verifying", d.Percent), L.T("models.cat.cancel"), true, UiTheme.WarnBrush);
                case "error":
                    return (L.T("models.cat.err", d.Error ?? ""), L.T("models.cat.retry"), true, UiTheme.ErrBrush);
                case "cancelled":
                    return (L.T("models.cat.cancelled"), L.T("models.cat.download"), true, UiTheme.Text3Brush);
                case "done":
                    return (L.T("models.cat.installed"), "", false, UiTheme.OkBrush);
            }
        }
        return ("", L.T("models.cat.download"), true, UiTheme.Text2Brush);
    }

    private bool IsActiveDownload(string target)
    {
        lock (App.Store.Downloads)
            return App.Store.Downloads.TryGetValue(target, out var d) && d.Active;
    }

    private void UpdateCatalogRows()
    {
        foreach (var row in _catalogRowsUi)
        {
            var (status, action, clickable, color) = DescribeCatalogRow(row);
            Ui.SetText(row.StatusCell, status);
            row.StatusCell.Foreground = color;
            if ((row.ActionBtn.Content as string) != action) row.ActionBtn.Content = action;
            row.ActionBtn.IsVisible = action.Length > 0;
            row.ActionBtn.IsEnabled = clickable;
        }
    }

    private async void CatalogAction(CatalogRow row)
    {
        var pack = row.Pack;
        var modelsDir = App.Settings.ModelsDir;
        if (string.IsNullOrWhiteSpace(modelsDir))
        {
            await Info(L.T("models.msg.needDir"));
            return;
        }
        var target = TargetPathOf(pack, modelsDir);
        if (IsActiveDownload(target))
        {
            App.Store.CancelDownload(target);
            return;
        }
        if (File.Exists(target))
        {
            if (!App.Config.HasModelPath(target))
            {
                if (await App.ConfirmAsync("Pai Basalt Tray", L.T("models.msg.addDownloaded", target)))
                    AddDownloadedToConfig(target);
            }
            else await Info(L.T("models.msg.alreadyDownloaded"));
            return;
        }
        try
        {
            Directory.CreateDirectory(modelsDir);
            App.Store.StartDownload(pack, modelsDir);
            _handledDone.Remove(target);
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("models.err.startDownload"), ex.Message);
        }
        UpdateCatalogRows();
    }

    private void Tick()
    {
        var finished = new List<DownloadState>();
        lock (App.Store.Downloads)
        {
            foreach (var d in App.Store.Downloads.Values)
                if (d.Phase == "done" && !_handledDone.Contains(d.TargetPath))
                    finished.Add(d);
        }
        UpdateCatalogRows();
        foreach (var d in finished)
        {
            _handledDone.Add(d.TargetPath);
            AddDownloadedToConfig(d.TargetPath);
        }
        if (++_tick % 3 == 0) RefreshInstalled();
        else UpdateInstalledStatuses();
    }

    private void AddDownloadedToConfig(string targetPath)
    {
        try
        {
            App.RefreshConfigIfChanged();
            if (App.Config.HasModelPath(targetPath))
            {
                RefreshInstalled();
                return;
            }
            var alias = MakeUniqueAlias(Path.GetFileNameWithoutExtension(targetPath));
            var entry = App.Config.AddModel(targetPath, alias);
            ApplyCatalogRecommendation(entry, targetPath);
            App.Config.Save();
            App.ReloadConfig();
            RefreshInstalled();
            SetInstalledInfo(L.T("models.info.downloaded", alias));
            App.ShowBalloon(L.T("tray.modelInstalled"), L.T("tray.modelInstalledText", alias));
        }
        catch (Exception ex)
        {
            App.ShowError(L.T("models.err.addDownloaded"), ex.Message);
        }
    }
}
