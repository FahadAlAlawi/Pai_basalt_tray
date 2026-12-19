using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace PaiBasaltTray.UI;

/// <summary>Диалог редактирования параметров записи модели в basalt_config.json.</summary>
public sealed class ModelEditDialog : Window
{
    private readonly ModelEntry _entry;
    private readonly TextBox _inAlias, _inPath, _inGpu, _inCtx;
    private readonly ComboBox _cmbKv, _cmbVision, _cmbEffort;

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

        _inAlias = Ui.Input(entry.Alias);
        _inPath = Ui.Input(entry.ModelPath);
        _inGpu = Ui.Input(entry.Gpu);
        _inCtx = Ui.Input(entry.MaxContext?.ToString() ?? "");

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
        form.Children.Add(Ui.Text(L.T("edit.title"), size: 18, weight: Avalonia.Media.FontWeight.Bold));
        form.Children.Add(Ui.Sub(L.T("edit.sub")));
        form.Children.Add(new Border { Height = 6 });
        form.Children.Add(Ui.FieldRow(L.T("edit.alias"), _inAlias));
        form.Children.Add(Ui.FieldRow(L.T("edit.path"), _inPath, browse));
        form.Children.Add(Ui.FieldRow(L.T("edit.gpu"), _inGpu));
        form.Children.Add(Ui.FieldRow(L.T("edit.ctx"), _inCtx));
        form.Children.Add(Ui.FieldRow(L.T("edit.kv"), _cmbKv));
        form.Children.Add(Ui.FieldRow(L.T("edit.vision"), _cmbVision));
        form.Children.Add(Ui.FieldRow(L.T("edit.effort"), _cmbEffort));
        form.Children.Add(new Border { Height = 8 });

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        btnRow.Children.Add(Ui.Btn(L.T("common.cancel"), "btn", () => Close(null), 110));
        btnRow.Children.Add(Ui.PrimaryBtn(L.T("common.save"), TryAccept, 120));
        form.Children.Add(btnRow);
        Content = form;

        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape) Close(null);
        };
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
        _entry.Alias = alias;
        _entry.ModelPath = path;
        _entry.Gpu = (_inGpu.Text ?? "").Trim();
        _entry.MaxContext = ctx;
        _entry.Kv = ComboValue(_cmbKv);
        _entry.Vision = ComboValue(_cmbVision);
        _entry.ReasoningEffort = ComboValue(_cmbEffort);
        Close(_entry);
    }
}
