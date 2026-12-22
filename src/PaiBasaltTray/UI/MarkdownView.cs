using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaiBasaltTray.UI;

/// <summary>
/// Минимальный рендер Markdown в контролы Avalonia (без внешних зависимостей):
/// блоки кода ```...```, заголовки #, списки, цитаты, таблицы (моноширинно), **жирный**, *курсив*, `код`, ссылки [текст](url).
/// </summary>
public static class MarkdownView
{
    private static readonly Regex NumberedRx = new(@"^(\d{1,3})[.)]\s+(.*)$", RegexOptions.Compiled);

    public static Control Render(string markdown)
    {
        var root = new StackPanel { Spacing = 6 };
        if (string.IsNullOrEmpty(markdown)) return root;

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var para = new List<string>();

        void FlushParagraph()
        {
            if (para.Count == 0) return;
            var tb = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13.5,
                Foreground = UiTheme.TextBrush,
                LineHeight = 20,
            };
            tb.Inlines = new InlineCollection();
            AddInline(tb, string.Join(" ", para));
            para.Clear();
            root.Children.Add(tb);
        }

        int i = 0;
        while (i < lines.Length)
        {
            var raw = lines[i];
            var trimmed = raw.Trim();

            // --- блок кода ---
            if (trimmed.StartsWith("```"))
            {
                FlushParagraph();
                var lang = trimmed.Length > 3 ? trimmed[3..].Trim() : "";
                var code = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```")) { code.Add(lines[i]); i++; }
                if (i < lines.Length) i++; // закрывающий забор
                root.Children.Add(CodeBlock(lang, string.Join("\n", code)));
                continue;
            }

            if (trimmed.Length == 0) { FlushParagraph(); i++; continue; }

            // --- горизонтальная линия ---
            if (trimmed is "---" or "***" or "___")
            {
                FlushParagraph();
                root.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(UiTheme.Line), Margin = new Thickness(0, 4) });
                i++;
                continue;
            }

            // --- заголовок ---
            if (trimmed.StartsWith('#'))
            {
                int lvl = 0;
                while (lvl < trimmed.Length && trimmed[lvl] == '#') lvl++;
                if (lvl <= 4 && lvl < trimmed.Length && trimmed[lvl] == ' ')
                {
                    FlushParagraph();
                    var h = new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        FontWeight = FontWeight.Bold,
                        FontSize = lvl <= 1 ? 17 : lvl == 2 ? 15.5 : 14.5,
                        Foreground = UiTheme.TextBrush,
                        Margin = new Thickness(0, 3, 0, 0),
                    };
                    h.Inlines = new InlineCollection();
                    AddInline(h, trimmed[(lvl + 1)..].Trim());
                    root.Children.Add(h);
                    i++;
                    continue;
                }
            }

            // --- таблица: строки |...| показываем моноширинным блоком ---
            if (trimmed.StartsWith('|') && trimmed.EndsWith('|') && trimmed.Length > 2)
            {
                FlushParagraph();
                var rows = new List<string>();
                while (i < lines.Length && lines[i].Trim().StartsWith('|')) { rows.Add(lines[i].Trim()); i++; }
                root.Children.Add(CodeBlock("", string.Join("\n", rows), muted: true));
                continue;
            }

            // --- списки ---
            var lead = raw.Length - raw.TrimStart().Length;
            var body = raw.TrimStart();
            string? prefix = null, rest = body;
            if (body.StartsWith("- ") || body.StartsWith("* ") || body.StartsWith("+ ") || body.StartsWith("• "))
            {
                prefix = "•";
                rest = body[2..];
            }
            else
            {
                var m = NumberedRx.Match(body);
                if (m.Success) { prefix = m.Groups[1].Value + "."; rest = m.Groups[2].Value; }
            }
            if (prefix != null)
            {
                FlushParagraph();
                var row = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13.5,
                    Foreground = UiTheme.TextBrush,
                    LineHeight = 20,
                    Margin = new Thickness(6 + (lead > 2 ? 14 : 0), 0, 0, 0),
                };
                row.Inlines = new InlineCollection();
                row.Inlines.Add(new Run(prefix + " ") { Foreground = UiTheme.Text3Brush });
                AddInline(row, rest);
                root.Children.Add(row);
                i++;
                continue;
            }

            // --- цитата ---
            if (body.StartsWith("> "))
            {
                FlushParagraph();
                var q = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                    FontStyle = FontStyle.Italic,
                    Foreground = UiTheme.Text2Brush,
                    LineHeight = 19,
                };
                q.Inlines = new InlineCollection();
                AddInline(q, body[2..]);
                root.Children.Add(new Border
                {
                    BorderBrush = new SolidColorBrush(UiTheme.Line),
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    Padding = new Thickness(8, 0, 0, 0),
                    Child = q,
                });
                i++;
                continue;
            }

            para.Add(trimmed);
            i++;
        }
        FlushParagraph();
        return root;
    }

    // ------------------------------------------------------------------ блок кода

    private static Control CodeBlock(string lang, string code, bool muted = false)
    {
        var text = new SelectableTextBlock
        {
            Text = code,
            FontFamily = UiTheme.MonoFont,
            FontSize = 12.5,
            Foreground = muted ? UiTheme.Text2Brush : UiTheme.TextBrush,
            TextWrapping = TextWrapping.Wrap,
        };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var lbl = new TextBlock
        {
            Text = string.IsNullOrEmpty(lang) ? "code" : lang,
            FontSize = 11,
            FontWeight = FontWeight.Bold,
            Foreground = UiTheme.Text3Brush,
            VerticalAlignment = VerticalAlignment.Center,
        };
        head.Children.Add(lbl);
        if (!muted)
        {
            var copy = Ui.LinkBtn(L.T("chat.copy"), () => { });
            copy.Padding = new Thickness(4, 0, 4, 2);
            copy.MinHeight = 20;
            copy.FontSize = 11.5;
            copy.Click += async (_, _) => await CopyAsync(copy, code);
            Grid.SetColumn(copy, 1);
            head.Children.Add(copy);
        }
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(head);
        stack.Children.Add(text);
        return new Border
        {
            Background = UiTheme.Surface2Brush,
            BorderBrush = new SolidColorBrush(UiTheme.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 8),
            Child = stack,
        };
    }

    public static async Task CopyAsync(Button btn, string text)
    {
        try
        {
            var top = TopLevel.GetTopLevel(btn);
            if (top?.Clipboard != null) await top.Clipboard.SetTextAsync(text);
            var old = btn.Content;
            btn.Content = L.T("chat.copied");
            await Task.Delay(1200);
            if (btn.Content as string == L.T("chat.copied")) btn.Content = old;
        }
        catch { /* буфер обмена недоступен */ }
    }

    // ------------------------------------------------------------------ инлайн-форматирование

    private static void AddInline(TextBlock tb, string text)
    {
        var inl = tb.Inlines ??= new InlineCollection();
        var sb = new StringBuilder();
        void Flush()
        {
            if (sb.Length == 0) return;
            inl.Add(new Run(sb.ToString()));
            sb.Clear();
        }

        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];

            // инлайн-код `...`
            if (c == '`')
            {
                int end = text.IndexOf('`', i + 1);
                if (end > i + 1)
                {
                    Flush();
                    inl.Add(new Run(text.Substring(i + 1, end - i - 1))
                    {
                        FontFamily = UiTheme.MonoFont,
                        Foreground = UiTheme.AccentBrush,
                    });
                    i = end + 1;
                    continue;
                }
            }

            // жирный **...**
            if (c == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i + 2)
                {
                    Flush();
                    inl.Add(new Run(text.Substring(i + 2, end - i - 2)) { FontWeight = FontWeight.Bold });
                    i = end + 2;
                    continue;
                }
            }

            // курсив *...*
            if (c == '*' && (i == 0 || text[i - 1] != '*') && i + 1 < text.Length && text[i + 1] != ' ' && text[i + 1] != '*')
            {
                int end = text.IndexOf('*', i + 1);
                if (end > i + 1 && (end + 1 >= text.Length || text[end + 1] != '*'))
                {
                    Flush();
                    inl.Add(new Run(text.Substring(i + 1, end - i - 1)) { FontStyle = FontStyle.Italic });
                    i = end + 1;
                    continue;
                }
            }

            // зачёркнутый ~~...~~
            if (c == '~' && i + 1 < text.Length && text[i + 1] == '~')
            {
                int end = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                if (end > i + 2)
                {
                    Flush();
                    inl.Add(new Run(text.Substring(i + 2, end - i - 2)) { TextDecorations = TextDecorations.Strikethrough, Foreground = UiTheme.Text2Brush });
                    i = end + 2;
                    continue;
                }
            }

            // ссылка [текст](url) → «текст (url)»
            if (c == '[')
            {
                int close = text.IndexOf(']', i + 1);
                if (close > i + 1 && close + 1 < text.Length && text[close + 1] == '(')
                {
                    int paren = text.IndexOf(')', close + 2);
                    if (paren > close + 2)
                    {
                        Flush();
                        var label = text.Substring(i + 1, close - i - 1);
                        var url = text.Substring(close + 2, paren - close - 2);
                        inl.Add(new Run(label) { Foreground = UiTheme.InfoBrush, TextDecorations = TextDecorations.Underline });
                        if (!string.Equals(label, url, StringComparison.Ordinal) && url.Length <= 120)
                            inl.Add(new Run($" ({url})") { Foreground = UiTheme.Text3Brush, FontSize = 12 });
                        i = paren + 1;
                        continue;
                    }
                }
            }

            sb.Append(c);
            i++;
        }
        Flush();
    }
}
