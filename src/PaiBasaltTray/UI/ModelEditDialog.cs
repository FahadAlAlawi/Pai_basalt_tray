using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaiBasaltTray.UI;

/// <summary>Диалог редактирования параметров записи модели в basalt_config.json.</summary>
public sealed class ModelEditDialog : Window
{
    private readonly ModelEntry _entry;
    private readonly TextBox _inAlias, _inPath, _inGpu, _inCtx, _inExpertCache, _inSpec;
    private readonly ComboBox _cmbKv, _cmbVision, _cmbEffort;

    // Свёрнутый блок «Расширенные»: сэмплинг и защита от зацикливания (пишется в запись модели,
    // потому что эти ключи в записи перебивают дефолты из файла модели, а engine — нет).
    private sealed class AdvField
    {
        public string Key = "";
        public string Warn = "";
        public Slider? Slider; // у seed слайдера нет — только ручной ввод
        public TextBox Box = null!;
        public double Default, Min, Max;
        public bool IsInt;
        public Func<double?> Get = null!;
        public Action<double?> Set = null!;
        public Func<double, bool> Valid = null!;
    }

    private readonly List<AdvField> _adv = new();
    private StackPanel _advBody = null!;
    private TextBlock _advChevron = null!, _advSummary = null!, _advHint = null!;
    private bool _advSync;

    public ModelEditDialog(ModelEntry entry, string serverDir)
    {
        _entry = entry;
        Title = L.T("edit.title");
        Width = 640;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.BgBrush;

        // в развёрнутом виде блок «Расширенные» выше экрана — ограничиваем окно рабочей областью
        Opened += (_, _) =>
        {
            try
            {
                var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
                if (screen != null) MaxHeight = Math.Max(400, screen.WorkingArea.Height / screen.Scaling * 0.92);
            }
            catch { }
        };

        _inAlias = Ui.Input(entry.Alias);
        _inPath = Ui.Input(entry.ModelPath);
        _inGpu = Ui.Input(entry.Gpu);
        _inCtx = Ui.Input(entry.MaxContext?.ToString() ?? "");
        _inExpertCache = Ui.Input(entry.ExpertCache, "auto");
        _inSpec = Ui.Input(entry.Spec?.ToString() ?? "", L.T("edit.default"));

        _cmbKv = MakeCombo(L.T("edit.default"), "fp16", "int8", "nvfp4", "q4_0", "k8v4", "k8v5", "fp8");
        SelectCombo(_cmbKv, entry.Kv);
        _cmbVision = MakeCombo(L.T("edit.unset"), "dynamic", "cpu", "0", "1");
        SelectCombo(_cmbVision, entry.Vision);
        _cmbEffort = MakeCombo(L.T("edit.default"), "none", "low", "medium", "high", "xhigh", "max");
        SelectCombo(_cmbEffort, entry.ReasoningEffort);

        var browse = Ui.Btn(L.T("common.browse"), "btn", async () =>
        {
            var storage = StorageProvider;
            IStorageFolder? start = null;
            try
            {
                var cur = (_inPath.Text ?? "").Trim();
                if (cur.Length > 0 && File.Exists(cur)) start = await storage.TryGetFolderFromPathAsync(Path.GetDirectoryName(cur) ?? "");
            }
            catch { }
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.T("edit.pickTitle"),
                AllowMultiple = false,
                SuggestedStartLocation = start,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Basalt") { Patterns = new[] { "*.basalt" } },
                    FilePickerFileTypes.All,
                },
            });
            var p = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (!string.IsNullOrEmpty(p)) _inPath.Text = p;
        });

        var form = new StackPanel { Spacing = 8, Margin = new Thickness(22, 18, 22, 18) };
        form.Children.Add(Ui.Text(L.T("edit.title"), size: 18, weight: FontWeight.Bold));
        form.Children.Add(Ui.Sub(L.T("edit.sub")));
        form.Children.Add(new Border { Height = 6 });
        form.Children.Add(Ui.FieldRow(L.T("edit.alias"), _inAlias));
        form.Children.Add(Ui.FieldRow(L.T("edit.path"), _inPath, browse));
        form.Children.Add(Ui.FieldRow(L.T("edit.gpu"), _inGpu));
        form.Children.Add(Ui.FieldRow(L.T("edit.ctx"), _inCtx));
        form.Children.Add(Ui.FieldRow(L.T("edit.kv"), _cmbKv));
        form.Children.Add(Ui.FieldRow(L.T("edit.vision"), _cmbVision));
        form.Children.Add(Ui.FieldRow(L.T("edit.effort"), _cmbEffort));
        form.Children.Add(Ui.FieldRow(L.T("edit.expertCache"), _inExpertCache));
        form.Children.Add(Hint(L.T("edit.expertCacheHint")));
        form.Children.Add(Ui.FieldRow(L.T("edit.spec"), _inSpec));
        form.Children.Add(Hint(L.T("edit.specHint")));
        form.Children.Add(BuildAdvanced());
        form.Children.Add(new Border { Height = 8 });

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        btnRow.Children.Add(Ui.Btn(L.T("common.cancel"), "btn", () => Close(null), 110));
        btnRow.Children.Add(Ui.PrimaryBtn(L.T("common.save"), TryAccept, 120));
        form.Children.Add(btnRow);
        Content = new ScrollViewer
        {
            Content = form,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape) Close(null);
        };
    }

    /// <summary>Подсказка под полем: мелким шрифтом, вровень с колонкой полей (180 px).</summary>
    private static TextBlock Hint(string text)
    {
        var t = Ui.Small(text, wrap: true);
        t.Margin = new Thickness(180, -4, 0, 2);
        t.VerticalAlignment = VerticalAlignment.Top;
        return t;
    }

    private static ComboBox MakeCombo(params string[] items) => Ui.Combo(items, 0);

    private static void SelectCombo(ComboBox c, string value)
    {
        if (string.IsNullOrEmpty(value)) { c.SelectedIndex = 0; return; }
        for (int i = 0; i < c.ItemCount; i++)
            if (string.Equals(c.Items[i]?.ToString(), value, StringComparison.OrdinalIgnoreCase)) { c.SelectedIndex = i; return; }
        c.SelectedIndex = 0;
    }

    private static string ComboValue(ComboBox c) => c.SelectedIndex <= 0 ? "" : c.Items[c.SelectedIndex]?.ToString() ?? "";

    // ------------------------------------------------------------------ расширенные настройки

    private Control BuildAdvanced()
    {
        _advChevron = Ui.Text("▸", size: 12, fg: UiTheme.Text3Brush);
        var caption = Ui.Text(L.T("edit.adv.caption"), size: 13, weight: FontWeight.SemiBold);
        _advSummary = Ui.Text("", size: 12, fg: UiTheme.Text3Brush);
        _advSummary.TextTrimming = TextTrimming.CharacterEllipsis;
        _advSummary.MaxWidth = 260;
        _advSummary.HorizontalAlignment = HorizontalAlignment.Right;
        _advSummary.VerticalAlignment = VerticalAlignment.Center;

        var hgrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        hgrid.Children.Add(_advChevron);
        Grid.SetColumn(caption, 1);
        hgrid.Children.Add(caption);
        Grid.SetColumn(_advSummary, 2);
        hgrid.Children.Add(_advSummary);

        var header = new Button
        {
            Classes = { "btn" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(12, 8),
            Content = hgrid,
        };
        header.Click += (_, _) => ToggleAdvanced();

        _advBody = new StackPanel { Spacing = 2, IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
        _advHint = Ui.Small("", wrap: true);
        _advHint.Margin = new Thickness(0, 0, 0, 4);
        _advBody.Children.Add(_advHint);

        AddAdv("temperature", L.T("edit.adv.h.temperature"), 1.0, 0, 2, 0.05, false, L.T("edit.warn.temperature"),
            () => _entry.Temperature, v => _entry.Temperature = v, v => v >= 0);
        AddAdv("top-p", L.T("edit.adv.h.topP"), 0.95, 0, 1, 0.01, false, L.T("edit.warn.topP"),
            () => _entry.TopP, v => _entry.TopP = v, v => v > 0 && v <= 1);
        AddAdv("top-k", L.T("edit.adv.h.topK"), 20, 0, 200, 1, true, L.T("edit.warn.topK"),
            () => _entry.TopK, v => _entry.TopK = v.HasValue ? (int)Math.Round(v.Value) : null,
            v => v >= -1 && v <= 1_000_000 && v == Math.Floor(v));
        AddAdv("min-p", L.T("edit.adv.h.minP"), 0, 0, 1, 0.01, false, L.T("edit.warn.minP"),
            () => _entry.MinP, v => _entry.MinP = v, v => v >= 0 && v <= 1);
        AddAdv("presence-penalty", L.T("edit.adv.h.presence"), 0, -2, 2, 0.05, false, L.T("edit.warn.presence"),
            () => _entry.PresencePenalty, v => _entry.PresencePenalty = v, v => v >= -2 && v <= 2);
        AddAdv("frequency-penalty", L.T("edit.adv.h.frequency"), 0, -2, 2, 0.05, false, L.T("edit.warn.frequency"),
            () => _entry.FrequencyPenalty, v => _entry.FrequencyPenalty = v, v => v >= -2 && v <= 2);
        AddAdv("repetition-penalty", L.T("edit.adv.h.repetition"), 1, 0, 2, 0.01, false, L.T("edit.warn.repetition"),
            () => _entry.RepetitionPenalty, v => _entry.RepetitionPenalty = v, v => v > 0);
        AddAdv("penalty-last-n", L.T("edit.adv.h.penaltyLastN"), 64, 0, 4096, 1, true, L.T("edit.warn.penaltyLastN"),
            () => _entry.PenaltyLastN, v => _entry.PenaltyLastN = v.HasValue ? (int)Math.Round(v.Value) : null,
            v => v >= 0 && v <= 4096 && v == Math.Floor(v));
        AddAdv("seed", L.T("edit.adv.h.seed"), 0, 0, 0, 1, true, L.T("edit.warn.seed"),
            () => _entry.Seed, v => _entry.Seed = v.HasValue ? (long)Math.Round(v.Value) : null,
            v => v >= 0 && v <= 4294967295d && v == Math.Floor(v), withSlider: false);
        AddAdv("thinking-loop-tokens", L.T("edit.adv.h.loopTokens"), 256, 0, 512, 1, true, L.T("edit.warn.loopTokens"),
            () => _entry.ThinkingLoopTokens, v => _entry.ThinkingLoopTokens = v.HasValue ? (int)Math.Round(v.Value) : null,
            v => v >= 0 && v <= 1_000_000 && v == Math.Floor(v));
        AddAdv("thinking-cycle-tokens", L.T("edit.adv.h.cycleTokens"), 0, 0, 512, 1, true, L.T("edit.warn.cycleTokens"),
            () => _entry.ThinkingCycleTokens, v => _entry.ThinkingCycleTokens = v.HasValue ? (int)Math.Round(v.Value) : null,
            v => v >= 0 && v <= 1_000_000 && v == Math.Floor(v));
        AddAdv("thinking-max-codeblocks", L.T("edit.adv.h.maxCodeblocks"), 0, 0, 32, 1, true, L.T("edit.warn.maxCodeblocks"),
            () => _entry.ThinkingMaxCodeblocks, v => _entry.ThinkingMaxCodeblocks = v.HasValue ? (int)Math.Round(v.Value) : null,
            v => v >= 0 && v <= 1_000_000 && v == Math.Floor(v));

        var reset = Ui.LinkBtn(L.T("edit.adv.reset"), ResetAdvanced);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 2, 0, 0);
        _advBody.Children.Add(reset);

        // дефолты берём из выбранного .basalt-пака (general.sampling.*), а не из зашитых чисел Qwen4
        RefreshModelDefaults();
        _inPath.TextChanged += (_, _) => RefreshModelDefaults();
        LoadAdvanced();

        var wrap = new StackPanel { Spacing = 0 };
        wrap.Children.Add(header);
        wrap.Children.Add(_advBody);
        return wrap;
    }

    /// <summary>Подтягивает дефолты сэмплинга из файла модели: подсказка, позиции слайдеров для пустых полей.</summary>
    private void RefreshModelDefaults()
    {
        var path = (_inPath.Text ?? "").Trim();
        var info = ModelMeta.TryRead(path);

        var defaults = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["temperature"] = info?.Temperature ?? 1.0,
            ["top-p"] = info?.TopP ?? 0.95,
            ["top-k"] = info?.TopK ?? 20,
            ["min-p"] = info?.MinP ?? 0,
            ["presence-penalty"] = 0,
            ["frequency-penalty"] = 0,
            ["repetition-penalty"] = info?.RepetitionPenalty ?? 1,
            ["penalty-last-n"] = info?.PenaltyLastN ?? 64,
            ["thinking-loop-tokens"] = 256,
            ["thinking-cycle-tokens"] = 0,
            ["thinking-max-codeblocks"] = 0,
        };
        _advSync = true;
        try
        {
            foreach (var f in _adv)
            {
                if (!defaults.TryGetValue(f.Key, out var d)) continue;
                f.Default = d;
                if (f.Slider != null && string.IsNullOrWhiteSpace(f.Box.Text))
                    f.Slider.Value = Math.Clamp(d, f.Min, f.Max);
            }
        }
        finally { _advSync = false; }

        var hint = L.T("edit.adv.hint");
        if (info != null && info.HasSampling)
        {
            var name = !string.IsNullOrWhiteSpace(info.DisplayName) ? info.DisplayName!
                     : (!string.IsNullOrWhiteSpace(_inAlias.Text) ? _inAlias.Text!.Trim() : Path.GetFileNameWithoutExtension(path));
            var parts = new List<string>();
            if (info.Temperature is double t) parts.Add("temperature " + FmtHintVal(t));
            if (info.TopP is double p) parts.Add("top-p " + FmtHintVal(p));
            if (info.TopK is int k) parts.Add("top-k " + k.ToString(CultureInfo.InvariantCulture));
            if (info.MinP is double mi) parts.Add("min-p " + FmtHintVal(mi));
            if (info.RepetitionPenalty is double rp) parts.Add("repetition-penalty " + FmtHintVal(rp));
            if (info.PenaltyLastN is int pn) parts.Add("penalty-last-n " + pn.ToString(CultureInfo.InvariantCulture));
            if (parts.Count > 0)
                hint = L.T("edit.adv.hintModel", name, string.Join(", ", parts)) + " " + hint;
        }
        Ui.SetText(_advHint, hint);
    }

    private void AddAdv(string key, string hint, double def, double min, double max, double step, bool isInt, string warn,
        Func<double?> get, Action<double?> set, Func<double, bool> valid, bool withSlider = true)
    {
        var f = new AdvField { Key = key, Default = def, Min = min, Max = max, IsInt = isInt, Warn = warn, Get = get, Set = set, Valid = valid };
        if (withSlider)
        {
            f.Slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = Math.Clamp(def, min, max),
                TickFrequency = step,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
        }
        f.Box = Ui.Input("", L.T("edit.adv.unset"));
        f.Box.Width = 96;
        f.Box.TextAlignment = TextAlignment.Right;
        f.Box.VerticalAlignment = VerticalAlignment.Center;

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        left.Children.Add(Ui.Text(key, size: 13, fg: UiTheme.Text2Brush));
        var hintTb = Ui.Text(hint, size: 11, fg: UiTheme.Text3Brush);
        hintTb.TextTrimming = TextTrimming.CharacterEllipsis;
        left.Children.Add(hintTb);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("176,*,96"), ColumnSpacing = 8, Margin = new Thickness(0, 1) };
        row.Children.Add(left);
        if (f.Slider != null)
        {
            Grid.SetColumn(f.Slider, 1);
            row.Children.Add(f.Slider);
        }
        Grid.SetColumn(f.Box, 2);
        row.Children.Add(f.Box);

        if (f.Slider is { } sl)
        {
            sl.PropertyChanged += (_, e) =>
            {
                if (_advSync || e.Property != Slider.ValueProperty) return;
                _advSync = true;
                try { f.Box.Text = FmtAdv(sl.Value, isInt); }
                finally { _advSync = false; }
                UpdateAdvSummary();
            };
        }
        f.Box.TextChanged += (_, _) =>
        {
            if (_advSync) return;
            _advSync = true;
            try
            {
                if (f.Slider != null)
                {
                    var t = NormalizeNum(f.Box.Text);
                    if (t.Length == 0) f.Slider.Value = Math.Clamp(f.Default, f.Min, f.Max);
                    else if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
                        f.Slider.Value = Math.Clamp(v, f.Min, f.Max);
                }
            }
            finally { _advSync = false; }
            UpdateAdvSummary();
        };

        _adv.Add(f);
        _advBody.Children.Add(row);
    }

    private void LoadAdvanced()
    {
        _advSync = true;
        try
        {
            foreach (var f in _adv)
            {
                var v = f.Get();
                if (v.HasValue)
                {
                    f.Box.Text = FmtAdv(v.Value, f.IsInt);
                    if (f.Slider != null) f.Slider.Value = Math.Clamp(v.Value, f.Min, f.Max);
                }
                else
                {
                    f.Box.Text = "";
                    if (f.Slider != null) f.Slider.Value = Math.Clamp(f.Default, f.Min, f.Max);
                }
            }
        }
        finally { _advSync = false; }
        UpdateAdvSummary();
        // если у модели уже что-то переопределено — показываем блок сразу развёрнутым
        if (_adv.Any(f => !string.IsNullOrWhiteSpace(f.Box.Text)))
        {
            _advBody.IsVisible = true;
            _advChevron.Text = "▾";
        }
    }

    private void ToggleAdvanced()
    {
        _advBody.IsVisible = !_advBody.IsVisible;
        _advChevron.Text = _advBody.IsVisible ? "▾" : "▸";
    }

    private void ResetAdvanced()
    {
        _advSync = true;
        try
        {
            foreach (var f in _adv)
            {
                f.Box.Text = "";
                if (f.Slider != null) f.Slider.Value = Math.Clamp(f.Default, f.Min, f.Max);
            }
        }
        finally { _advSync = false; }
        UpdateAdvSummary();
    }

    private void UpdateAdvSummary()
    {
        var set = _adv.Where(f => !string.IsNullOrWhiteSpace(f.Box.Text)).Select(f => f.Key).ToList();
        Ui.SetText(_advSummary, set.Count == 0 ? L.T("edit.adv.summaryDefault") : L.T("edit.adv.summarySet", string.Join(", ", set)));
    }

    private static string NormalizeNum(string? s) => (s ?? "").Trim().Replace(",", ".").Replace('\u00A0', ' ').Trim();

    private static string FmtAdv(double v, bool isInt) =>
        isInt ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
              : Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Число в подсказке о дефолтах: целое показываем с .0 (temperature 1.0), остальное до 4 знаков.</summary>
    private static string FmtHintVal(double v)
    {
        v = Math.Round(v, 4);
        return Math.Abs(v - Math.Truncate(v)) < 1e-9
            ? v.ToString("0.0", CultureInfo.InvariantCulture)
            : v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>Разбирает поля блока в клон записи; пустое поле удаляет ключ (значение из файла модели).</summary>
    private bool CollectAdvanced(out string? error)
    {
        error = null;
        foreach (var f in _adv)
        {
            var t = NormalizeNum(f.Box.Text);
            if (t.Length == 0) { f.Set(null); continue; }
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v) || !f.Valid(v))
            {
                error = f.Warn;
                return false;
            }
            f.Set(v);
        }
        return true;
    }

    private async void TryAccept()
    {
        var alias = (_inAlias.Text ?? "").Trim();
        var path = (_inPath.Text ?? "").Trim();
        if (alias.Length == 0) { await MsgBox.InfoAsync(this, L.T("edit.title"), L.T("edit.warn.alias")); return; }
        if (path.Length == 0) { await MsgBox.InfoAsync(this, L.T("edit.title"), L.T("edit.warn.path")); return; }
        int? ctx = null;
        var ctxText = (_inCtx.Text ?? "").Trim().Replace(" ", "").Replace(".", "").Replace(",", "");
        if (ctxText.Length > 0)
        {
            if (!int.TryParse(ctxText, out var c) || c <= 0) { await MsgBox.InfoAsync(this, L.T("edit.title"), L.T("edit.warn.ctx")); return; }
            ctx = c;
        }
        string expertCache = (_inExpertCache.Text ?? "").Trim();
        if (string.Equals(expertCache, "auto", StringComparison.OrdinalIgnoreCase)) expertCache = "auto";
        else if (expertCache.Length > 0)
        {
            var ecText = expertCache.Replace(" ", "");
            if (!int.TryParse(ecText, out var ec) || ec <= 0) { await MsgBox.InfoAsync(this, L.T("edit.title"), L.T("edit.warn.expertCache")); return; }
            expertCache = ec.ToString();
        }
        int? spec = null;
        var specText = (_inSpec.Text ?? "").Trim().Replace(" ", "");
        if (specText.Length > 0)
        {
            if (!int.TryParse(specText, out var sp) || sp < 0) { await MsgBox.InfoAsync(this, L.T("edit.title"), L.T("edit.warn.spec")); return; }
            spec = sp;
        }
        if (!CollectAdvanced(out var advErr)) { await MsgBox.InfoAsync(this, L.T("edit.title"), advErr!); return; }
        _entry.Alias = alias;
        _entry.ModelPath = path;
        _entry.Gpu = (_inGpu.Text ?? "").Trim();
        _entry.MaxContext = ctx;
        _entry.Kv = ComboValue(_cmbKv);
        _entry.Vision = ComboValue(_cmbVision);
        _entry.ReasoningEffort = ComboValue(_cmbEffort);
        _entry.ExpertCache = expertCache;
        _entry.Spec = spec;
        Close(_entry);
    }
}
