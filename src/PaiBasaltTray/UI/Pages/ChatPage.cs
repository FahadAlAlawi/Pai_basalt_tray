using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PaiBasaltTray.UI;

/// <summary>
/// Страница «Чат»: диалог с загруженной моделью через /v1/chat/completions (SSE-поток).
/// Показывает скорость и загрузку (чтение промпта / генерация / очередь), размышления модели,
/// прикрепление изображений (vision) и файлов (PDF, Office, текст), историю переживает перезапуск.
/// </summary>
public sealed class ChatPage : PageBase
{
    private sealed class Bubble
    {
        public ChatMessage Msg = null!;
        public Control Root = null!;
        public SelectableTextBlock? StreamText;
        public SelectableTextBlock? ReasoningText;
        public Button? ReasoningBtn;
        public TextBlock? Stats;
        public TextBlock? Live;
        public StackPanel? ContentHost;
        public bool ReasoningOpen;
        public bool UserToggled;
        public bool SummaryOpen;
    }

    // Автосжатие истории: при заполнении окна на 75% старая часть диалога заменяется сводкой модели,
    // последние сообщения (доля ~25% окна, минимум один обмен) остаются дословно.
    private const double CompactTriggerRatio = 0.75;
    private const double CompactKeepRatio = 0.25;
    private const int SummaryMaxTokens = 900;

    // ---------- макет ----------
    private readonly StackPanel _msgList = new() { Spacing = 12 };
    private readonly ScrollViewer _msgScroll;
    private readonly TextBlock _welcome;
    private readonly ComboBox _modelCombo = new() { Width = 190, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly List<string> _comboAliases = new();
    private string _comboSig = "";
    private bool _comboUpdating;
    private readonly TextBlock _ctxText;
    private readonly Button _clearBtn, _compactBtn, _sendBtn, _stopBtn, _btnImage, _btnFile, _btnDashLink;
    private readonly TextBox _input;
    private readonly WrapPanel _pendingPanel;
    private readonly TextBlock _hint, _live;

    // ---------- состояние ----------
    private readonly List<ChatMessage> _messages = new();
    private readonly List<ChatAttachment> _pending = new();
    private int _ctxUsed;

    private CancellationTokenSource? _cts;
    private bool _streaming;
    private bool _compacting;
    private readonly object _streamLock = new();
    private readonly StringBuilder _streamContent = new(), _streamReason = new();
    private volatile bool _streamDirty;
    private int _streamChunks;
    private Bubble? _streamBubble;
    private ChatMessage? _streamMsg;
    private readonly Stopwatch _streamWatch = new();
    private readonly DispatcherTimer _uiTimer;

    protected override string TitleText => L.T("nav.chat");
    protected override string SubtitleText => L.T("chat.sub");

    public ChatPage(TrayApp app) : base(app)
    {
        // ---------- шапка: заголовок + модель/контекст/очистка ----------
        _ctxText = Ui.Text("", size: 12, fg: UiTheme.Text3Brush);
        _modelCombo.SelectionChanged += (_, _) => { if (!_comboUpdating) UpdateView(); };
        _clearBtn = Ui.Btn(L.T("chat.clear"), "btn", async () => await ClearAsync());
        _compactBtn = Ui.Btn(L.T("chat.compact.btn"), "btn", () => _ = CompactAsync(false));
        ToolTip.SetTip(_compactBtn, L.T("chat.compact.tip"));

        var titles = new StackPanel { Spacing = 2 };
        titles.Children.Add(Ui.Title(TitleText));
        titles.Children.Add(Ui.Sub(SubtitleText));
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        tools.Children.Add(Ui.Small(L.T("chat.model")));
        tools.Children.Add(_modelCombo);
        tools.Children.Add(_ctxText);
        tools.Children.Add(_compactBtn);
        tools.Children.Add(_clearBtn);
        var head = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(titles);
        Grid.SetRow(tools, 1);
        head.Children.Add(tools);

        // ---------- лента сообщений ----------
        _msgList.Margin = new Thickness(0, 0, 0, 4);
        _welcome = Ui.Text(L.T("chat.welcome"), size: 13, fg: UiTheme.Text3Brush, wrap: true);
        _welcome.Margin = new Thickness(2, 6);
        _msgList.Children.Add(_welcome);
        _msgScroll = new ScrollViewer
        {
            Content = _msgList,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 8, 0),
            Margin = new Thickness(0, 0, 0, 10),
        };

        // ---------- поле ввода ----------
        _pendingPanel = new WrapPanel { IsVisible = false };
        _btnImage = Ui.Btn("🖼", "btn", () => _ = PickImagesAsync());
        _btnImage.Padding = new Thickness(10, 6);
        ToolTip.SetTip(_btnImage, L.T("chat.attach.image"));
        _btnFile = Ui.Btn("📎", "btn", () => _ = PickFilesAsync());
        _btnFile.Padding = new Thickness(10, 6);
        ToolTip.SetTip(_btnFile, L.T("chat.attach.file"));

        _input = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Watermark = L.T("chat.input.placeholder"),
            MinHeight = 40,
            MaxHeight = 150,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        // Туннельная фаза: TextBox с AcceptsReturn=true сам съедает Enter (вставляет перенос),
        // поэтому перехватываем клавишу до него.
        _input.AddHandler(InputElement.KeyDownEvent, OnInputKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _input.TextChanged += (_, _) => { if (!_streaming) UpdateView(); };


        _sendBtn = Ui.PrimaryBtn(L.T("chat.send"), () => _ = SendAsync());
        _stopBtn = Ui.Btn("■  " + L.T("chat.stop"), "danger", () => { try { _cts?.Cancel(); } catch { } });
        _stopBtn.IsVisible = false;

        var inputRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 8 };
        inputRow.Children.Add(_btnImage);
        Grid.SetColumn(_btnFile, 1);
        inputRow.Children.Add(_btnFile);
        Grid.SetColumn(_input, 2);
        inputRow.Children.Add(_input);
        Grid.SetColumn(_sendBtn, 3);
        inputRow.Children.Add(_sendBtn);
        Grid.SetColumn(_stopBtn, 3);
        inputRow.Children.Add(_stopBtn);

        _hint = Ui.Text("", size: 11.5, fg: UiTheme.Text3Brush, wrap: true);
        _btnDashLink = Ui.LinkBtn(L.T("chat.hint.openDash"), () => App.ShowMain(PageId.Dashboard));
        _btnDashLink.IsVisible = false;
        var hintRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        hintRow.Children.Add(_hint);
        hintRow.Children.Add(_btnDashLink);
        _live = Ui.Text("", size: 11.5, fg: UiTheme.EmberBrush, weight: FontWeight.SemiBold);

        var statusRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        statusRow.Children.Add(hintRow);
        Grid.SetColumn(_live, 1);
        statusRow.Children.Add(_live);

        var comp = new StackPanel { Spacing = 8 };
        comp.Children.Add(_pendingPanel);
        comp.Children.Add(inputRow);
        comp.Children.Add(statusRow);
        var composer = new Border { Classes = { "card" }, Padding = new Thickness(12), Child = comp };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetRow(head, 0);
        root.Children.Add(head);
        Grid.SetRow(_msgScroll, 1);
        root.Children.Add(_msgScroll);
        Grid.SetRow(composer, 2);
        root.Children.Add(composer);
        Content = root;

        // ---------- история ----------
        LoadHistory();

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _uiTimer.Tick += (_, _) => FlushStreamUi();

        App.Server.Changed += UpdateView;
        App.ConfigChanged += UpdateView;
        UpdateView();
        ScrollToEnd(force: true);
    }

    public override void OnNavigatedTo()
    {
        UpdateView();
        if (_messages.Count > 0) ScrollToEnd(force: true);
    }

    // ================================================================== история

    private void LoadHistory()
    {
        var list = ChatHistoryStore.Load();
        // незавершённый вопрос без ответа (приложение закрыли во время ответа) в историю не берём
        while (list.Count > 0 && (list[^1].Role == "user" || list[^1].Cancelled))
            list.RemoveAt(list.Count - 1);
        foreach (var m in list)
        {
            if (m.Role != "user" && m.Role != "assistant" && m.Role != "summary") continue;
            if (m.Role == "assistant" && string.IsNullOrEmpty(m.Text) && string.IsNullOrEmpty(m.Reasoning)) continue;
            _messages.Add(m);
            AddBubble(m, streaming: false, quiet: true);
            if (m.Role == "assistant" && (m.PromptTokens > 0 || m.CompletionTokens > 0))
                _ctxUsed = m.PromptTokens + m.CompletionTokens;
        }
        UpdateWelcome();
    }

    private void SaveHistory()
    {
        var keep = _messages.Where(m => m.Role == "summary" || m.Role == "user" || (m.Error == null && (!string.IsNullOrEmpty(m.Text) || !string.IsNullOrEmpty(m.Reasoning)))).ToList();
        ChatHistoryStore.Save(keep);
    }

    private void UpdateWelcome() => _welcome.IsVisible = _messages.Count == 0;

    private async Task ClearAsync()
    {
        if (_streaming || _compacting) return;
        if (_messages.Count > 0)
        {
            if (!await App.ConfirmAsync(L.T("chat.clear.confirm.title"), L.T("chat.clear.confirm.text"))) return;
        }
        _messages.Clear();
        _msgList.Children.Clear();
        _msgList.Children.Add(_welcome);
        _ctxUsed = 0;
        _pending.Clear();
        RebuildPendingPanel();
        ChatHistoryStore.Clear();
        UpdateWelcome();
        UpdateView();
    }

    // ================================================================== ввод

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            if (!_streaming && !_compacting) _ = SendAsync();
        }
    }

    private string? SelectedAlias()
    {
        int i = _modelCombo.SelectedIndex;
        return i >= 0 && i < _comboAliases.Count ? _comboAliases[i] : null;
    }

    private bool VisionEnabled(string? alias)
    {
        if (string.IsNullOrEmpty(alias)) return false;
        var v = App.Config.FindModel(alias)?.Vision ?? "";
        if (string.IsNullOrWhiteSpace(v)) v = J.S(App.Config.Root["engine"]?["vision"]) ?? "";
        v = v.Trim().ToLowerInvariant();
        return v.Length > 0 && v != "off";
    }

    // ================================================================== отправка

    private async Task SendAsync()
    {
        if (_streaming || _compacting) return;
        var s = App.Server.Snapshot;
        var alias = SelectedAlias();
        var info = alias != null ? s.FindModel(alias) : null;
        if (!s.HttpUp || alias == null || info?.IsLoaded != true) { UpdateView(); return; }
        var text = (_input.Text ?? "").Trim();
        if (text.Length == 0 && _pending.Count == 0) return;
        if (_pending.Any(a => a.Kind == "image") && !VisionEnabled(alias)) { UpdateView(); return; }

        var user = new ChatMessage { Role = "user", Text = text, Attachments = _pending.ToList() };
        _pending.Clear();
        _input.Text = "";
        RebuildPendingPanel();
        _messages.Add(user);
        AddBubble(user, streaming: false);
        UpdateWelcome();

        var asst = new ChatMessage { Role = "assistant" };
        _messages.Add(asst);

        var body = new JsonObject
        {
            ["model"] = alias,
            ["messages"] = BuildApiMessages(asst),
            ["stream"] = true,
        };

        var bubble = AddBubble(asst, streaming: true);
        _streamBubble = bubble;
        _streamMsg = asst;
        lock (_streamLock) { _streamContent.Clear(); _streamReason.Clear(); }
        _streamChunks = 0;
        _streamDirty = false;
        _cts = new CancellationTokenSource();
        _streamWatch.Restart();
        _streaming = true;
        _uiTimer.Start();
        UpdateView();
        ScrollToEnd(force: true);

        StreamOutcome outcome;
        try
        {
            outcome = await App.Server.Api.ChatStreamAsync(App.Server.Target(), body, OnChunk, _cts.Token);
        }
        catch (Exception ex)
        {
            outcome = new StreamOutcome { Ok = false, Error = ex.Message };
        }
        _streamWatch.Stop();
        FinishStream(asst, bubble, outcome);
    }

    /// <summary>Вызывается с фонового потока для каждого SSE-чанка.</summary>
    private void OnChunk(JsonNode chunk)
    {
        var delta = chunk["choices"] is JsonArray ch && ch.Count > 0 ? ch[0]?["delta"] as JsonObject : null;
        if (delta == null) return;
        bool got = false;
        var rc = J.S(delta["reasoning_content"]);
        if (!string.IsNullOrEmpty(rc)) { lock (_streamLock) _streamReason.Append(rc); got = true; }
        var c = J.S(delta["content"]);
        if (!string.IsNullOrEmpty(c)) { lock (_streamLock) _streamContent.Append(c); got = true; }
        if (got)
        {
            Interlocked.Increment(ref _streamChunks);
            _streamDirty = true;
        }
    }

    private void FinishStream(ChatMessage m, Bubble b, StreamOutcome outcome)
    {
        _uiTimer.Stop();
        _streaming = false;
        _streamDirty = false;
        if (_cts != null) { try { _cts.Dispose(); } catch { } _cts = null; }
        string content, reason;
        lock (_streamLock) { content = _streamContent.ToString(); reason = _streamReason.ToString(); }
        m.Text = content;
        m.Reasoning = reason.Length > 0 ? reason : null;
        m.ElapsedS = Math.Round(_streamWatch.Elapsed.TotalSeconds, 2);

        if (outcome.Cancelled)
        {
            m.Cancelled = true;
            if (content.Length == 0) m.Error = L.T("chat.cancelled");
        }
        else if (!outcome.Ok)
        {
            m.Error = outcome.Error ?? L.T("common.unknownError");
        }
        else
        {
            var fin = outcome.Final;
            var usage = fin?["usage"];
            var tim = fin?["timings"];
            m.PromptTokens = J.I(usage?["prompt_tokens"]) ?? 0;
            m.CompletionTokens = J.I(usage?["completion_tokens"]) ?? 0;
            m.ReasoningTokens = J.I(usage?["completion_tokens_details"]?["reasoning_tokens"]) ?? 0;
            m.PromptPerSec = J.D(tim?["prompt_per_second"]) ?? 0;
            m.PredictPerSec = J.D(tim?["predicted_per_second"]) ?? 0;
            m.DraftN = J.I(tim?["draft_n"]) ?? 0;
            m.DraftAccepted = J.I(tim?["draft_n_accepted"]) ?? 0;
            if (m.PromptTokens > 0 || m.CompletionTokens > 0) _ctxUsed = m.PromptTokens + m.CompletionTokens;
        }

        _streamBubble = null;
        _streamMsg = null;
        // после ответа размышления по умолчанию свёрнуты (если пользователь не раскрыл их сам во время потока)
        if (!b.UserToggled) b.ReasoningOpen = false;
        b.UserToggled = false;
        RenderAssistantFinal(b, m);
        SaveHistory();
        UpdateView();
        ScrollToEnd(force: true);

        // Контекст подходит к пределу — автоматически сжимаем старую часть истории в сводку.
        if (outcome.Ok && !outcome.Cancelled && m.Error == null)
        {
            int maxCtx = MaxContextFor(SelectedAlias());
            if (maxCtx > 0 && _ctxUsed >= (long)(maxCtx * CompactTriggerRatio)) _ = CompactAsync(true);
        }
    }

    private JsonArray BuildApiMessages(ChatMessage skip)
    {
        var arr = new JsonArray();
        foreach (var m in _messages)
        {
            if (ReferenceEquals(m, skip)) continue;
            if (m.Role == "summary")
            {
                // Сводка всегда первая в истории → уходит как system-сообщение (на Qwen4 system после первого стал бы user).
                if (!string.IsNullOrEmpty(m.Text))
                    arr.Add(new JsonObject { ["role"] = "system", ["content"] = L.T("chat.compact.prefix") + "\n" + m.Text });
                continue;
            }
            if (m.Role == "assistant")
            {
                if (string.IsNullOrEmpty(m.Text) || m.Error != null) continue;
                arr.Add(new JsonObject { ["role"] = "assistant", ["content"] = m.Text });
                continue;
            }
            if (m.Role != "user") continue;

            var parts = new JsonArray();
            var notes = new List<string>();
            foreach (var a in m.Attachments)
            {
                var bytes = a.ReadBytes();
                if (bytes == null) { notes.Add(L.T("chat.att.missing", a.Name)); continue; }
                var url = $"data:{a.Mime};base64,{Convert.ToBase64String(bytes)}";
                if (a.Kind == "image")
                    parts.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = url } });
                else
                    parts.Add(new JsonObject { ["type"] = "file", ["file"] = new JsonObject { ["filename"] = a.Name, ["file_data"] = url } });
            }
            var text = m.Text;
            if (notes.Count > 0) text = (text.Length > 0 ? text + "\n" : "") + string.Join("\n", notes);
            if (parts.Count == 0)
            {
                arr.Add(new JsonObject { ["role"] = "user", ["content"] = text });
            }
            else
            {
                if (text.Length > 0) parts.Insert(0, new JsonObject { ["type"] = "text", ["text"] = text });
                arr.Add(new JsonObject { ["role"] = "user", ["content"] = parts });
            }
        }
        return arr;
    }

    // ================================================================== потоковый UI

    private void FlushStreamUi()
    {
        if (!_streaming || _streamBubble == null) return;
        var b = _streamBubble;
        if (_streamDirty)
        {
            _streamDirty = false;
            string content, reason;
            lock (_streamLock) { content = _streamContent.ToString(); reason = _streamReason.ToString(); }
            var hasReason = reason.Length > 0;
            if (b.ReasoningBtn != null)
            {
                b.ReasoningBtn.IsVisible = hasReason;
                if (hasReason && !b.UserToggled)
                {
                    // пока идут размышления — раскрыты; пошёл ответ — сворачиваем
                    b.ReasoningOpen = content.Length == 0;
                    if (b.ReasoningText != null) b.ReasoningText.IsVisible = b.ReasoningOpen;
                }
                UpdateReasoningLabel(b);
            }
            if (b.ReasoningText != null && b.ReasoningText.Text != reason) b.ReasoningText.Text = reason;
            if (b.StreamText != null)
            {
                var shown = content;
                if (b.StreamText.Text != shown) b.StreamText.Text = shown;
            }
            ScrollToEnd();
        }
        double secs = _streamWatch.Elapsed.TotalSeconds;
        int chunks = Volatile.Read(ref _streamChunks);
        string live = chunks > 0
            ? L.T("chat.live.tokens", chunks, secs > 0.2 ? chunks / secs : 0)
            : L.T("chat.waiting", secs);
        if (b.Live != null)
        {
            b.Live.IsVisible = true;
            Ui.SetText(b.Live, live);
        }
        Ui.SetText(_live, live);
    }

    private static void UpdateReasoningLabel(Bubble b)
    {
        if (b.ReasoningBtn == null) return;
        var label = b.Msg.ReasoningTokens > 0 ? L.T("chat.reasoning.tokens", b.Msg.ReasoningTokens) : L.T("chat.reasoning");
        b.ReasoningBtn.Content = (b.ReasoningOpen ? "▾ " : "▸ ") + label;
    }

    // ================================================================== пузыри сообщений

    private static void UpdateSummaryLabel(Bubble b)
    {
        if (b.ReasoningBtn == null) return;
        var m = b.Msg;
        var tok = m.CompletionTokens > 0 ? m.CompletionTokens : EstimateTokens(m);
        b.ReasoningBtn.Content = (b.SummaryOpen ? "▾ " : "▸ ") + L.T("chat.compact.card", m.SummarizedCount, tok);
    }

    private Bubble AddBubble(ChatMessage m, bool streaming, bool quiet = false)
    {
        var b = new Bubble { Msg = m };
        if (m.Role == "summary")
        {
            // Карточка сводки старой части диалога (свёрнута, раскрывается кликом).
            b.ContentHost = new StackPanel { IsVisible = false };
            b.ContentHost.Children.Add(MarkdownView.Render(m.Text));
            b.ReasoningBtn = Ui.LinkBtn("", () =>
            {
                b.SummaryOpen = !b.SummaryOpen;
                if (b.ContentHost != null) b.ContentHost.IsVisible = b.SummaryOpen;
                UpdateSummaryLabel(b);
            });
            b.ReasoningBtn.HorizontalAlignment = HorizontalAlignment.Left;
            UpdateSummaryLabel(b);
            var sstack = new StackPanel { Spacing = 6 };
            sstack.Children.Add(b.ReasoningBtn);
            sstack.Children.Add(b.ContentHost);
            b.Root = new Border
            {
                Background = UiTheme.SurfaceBrush,
                BorderBrush = new SolidColorBrush(Color.Parse("#3D2718")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 8, 12, 10),
                MaxWidth = 720,
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = sstack,
            };
            _msgList.Children.Add(b.Root);
            if (!quiet) ScrollToEnd(force: false);
            return b;
        }
        if (m.Role == "user")
        {
            var stack = new StackPanel { Spacing = 6 };
            if (m.Attachments.Count > 0) stack.Children.Add(BuildMessageAttachments(m.Attachments));
            if (!string.IsNullOrEmpty(m.Text))
            {
                stack.Children.Add(new SelectableTextBlock
                {
                    Text = m.Text,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13.5,
                    Foreground = UiTheme.TextBrush,
                });
            }
            var border = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#2A1B12")),
                BorderBrush = new SolidColorBrush(Color.Parse("#3D2718")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 9, 12, 10),
                MaxWidth = 640,
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = stack,
            };
            b.Root = border;
        }
        else
        {
            b.ReasoningBtn = Ui.LinkBtn(L.T("chat.reasoning"), () =>
            {
                b.UserToggled = true;
                b.ReasoningOpen = !b.ReasoningOpen;
                if (b.ReasoningText != null) b.ReasoningText.IsVisible = b.ReasoningOpen;
                UpdateReasoningLabel(b);
            });
            b.ReasoningBtn.HorizontalAlignment = HorizontalAlignment.Left;
            b.ReasoningBtn.IsVisible = false;
            b.ReasoningText = new SelectableTextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12.5,
                FontStyle = FontStyle.Italic,
                Foreground = UiTheme.Text2Brush,
                IsVisible = false,
            };
            b.ContentHost = new StackPanel();
            if (streaming)
            {
                b.StreamText = new SelectableTextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13.5,
                    Foreground = UiTheme.TextBrush,
                };
                b.ContentHost.Children.Add(b.StreamText);
            }
            b.Live = Ui.Text("", size: 11.5, fg: UiTheme.EmberBrush, weight: FontWeight.SemiBold, wrap: true);
            b.Live.IsVisible = streaming;
            b.Stats = Ui.Text("", size: 11.5, fg: UiTheme.Text3Brush, wrap: true);

            var stack = new StackPanel { Spacing = 6 };
            stack.Children.Add(b.ReasoningBtn);
            stack.Children.Add(b.ReasoningText);
            stack.Children.Add(b.ContentHost);
            stack.Children.Add(b.Live);
            stack.Children.Add(b.Stats);
            b.Root = new Border
            {
                Background = UiTheme.Surface2Brush,
                BorderBrush = new SolidColorBrush(UiTheme.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 9, 12, 10),
                MaxWidth = 720,
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = stack,
            };
            if (!streaming) RenderAssistantFinal(b, m);
        }
        _msgList.Children.Add(b.Root);
        if (!quiet) ScrollToEnd(force: m.Role == "user" || streaming);
        return b;
    }

    private void RenderAssistantFinal(Bubble b, ChatMessage m)
    {
        var hasReason = !string.IsNullOrEmpty(m.Reasoning);
        if (b.ReasoningBtn != null)
        {
            b.ReasoningBtn.IsVisible = hasReason;
            UpdateReasoningLabel(b);
        }
        if (b.ReasoningText != null)
        {
            if (b.ReasoningText.Text != (m.Reasoning ?? "")) b.ReasoningText.Text = m.Reasoning ?? "";
            b.ReasoningText.IsVisible = hasReason && b.ReasoningOpen;
        }
        if (b.ContentHost != null)
        {
            if (b.StreamText != null)
            {
                // после потока заменяем простой текст отрендеренным Markdown
                b.ContentHost.Children.Remove(b.StreamText);
                b.StreamText = null;
            }
            if (!string.IsNullOrEmpty(m.Text))
                b.ContentHost.Children.Add(MarkdownView.Render(m.Text));
            if (!string.IsNullOrEmpty(m.Error))
            {
                var err = Ui.Text(m.Error, size: 12.5, fg: m.Cancelled ? UiTheme.Text3Brush : UiTheme.ErrBrush, wrap: true);
                b.ContentHost.Children.Add(err);
            }
            else if (string.IsNullOrEmpty(m.Text))
            {
                b.ContentHost.Children.Add(Ui.Text(L.T("chat.emptyAnswer"), size: 12.5, fg: UiTheme.Text3Brush, wrap: true));
            }
        }
        if (b.Live != null)
        {
            b.Live.Text = "";
            b.Live.IsVisible = false;
        }
        if (b.Stats != null)
        {
            var st = StatsText(m);
            b.Stats.Text = st;
            b.Stats.IsVisible = st.Length > 0;
        }
    }

    private static string StatsText(ChatMessage m)
    {
        var parts = new List<string>();
        if (m.PromptPerSec > 0) parts.Add(L.T("chat.stats.prefill", m.PromptPerSec));
        if (m.PredictPerSec > 0) parts.Add(L.T("chat.stats.speed", m.PredictPerSec));
        if (m.PromptTokens > 0 || m.CompletionTokens > 0) parts.Add(L.T("chat.stats.tokens", m.PromptTokens, m.CompletionTokens));
        if (m.DraftN > 0) parts.Add(L.T("chat.stats.draft", m.DraftAccepted, m.DraftN));
        if (parts.Count == 0 && m.ElapsedS > 0 && (m.Error != null || m.Cancelled))
            parts.Add(L.T("chat.stats.elapsed", m.ElapsedS));
        return string.Join(" · ", parts);
    }

    // ================================================================== вложения

    private async Task PickImagesAsync()
    {
        if (_streaming) return;
        var top = TopLevel.GetTopLevel(this);
        if (top == null) return;
        IReadOnlyList<IStorageFile> files;
        try
        {
            files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.T("chat.attach.image"),
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Images") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif" } },
                    new FilePickerFileType("All") { Patterns = new[] { "*" } },
                },
            });
        }
        catch { return; }
        foreach (var f in files)
        {
            var bytes = await ReadStorageFileAsync(f);
            if (bytes == null) continue;
            var name = f.Name;
            if (bytes.Length > 32 * 1024 * 1024)
            {
                App.ShowBalloon(L.T("chat.attach.image"), L.T("chat.err.imageTooBig", name), error: true);
                continue;
            }
            _pending.Add(new ChatAttachment
            {
                Kind = "image",
                Name = name,
                Mime = MimeOf(name),
                Path = TryLocalPath(f),
                Size = bytes.Length,
                Data = bytes,
            });
        }
        RebuildPendingPanel();
        UpdateView();
    }

    private async Task PickFilesAsync()
    {
        if (_streaming) return;
        var top = TopLevel.GetTopLevel(this);
        if (top == null) return;
        IReadOnlyList<IStorageFile> files;
        try
        {
            files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.T("chat.attach.file"),
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Documents") { Patterns = new[] { "*.pdf", "*.docx", "*.xlsx", "*.pptx", "*.txt", "*.md", "*.json", "*.xml", "*.yaml", "*.yml", "*.csv" } },
                    new FilePickerFileType("All") { Patterns = new[] { "*" } },
                },
            });
        }
        catch { return; }
        foreach (var f in files)
        {
            var bytes = await ReadStorageFileAsync(f);
            if (bytes == null) continue;
            var name = f.Name;
            if (bytes.Length > 64 * 1024 * 1024)
            {
                App.ShowBalloon(L.T("chat.attach.file"), L.T("chat.err.fileTooBig", name), error: true);
                continue;
            }
            var mime = MimeOf(name);
            if (mime.StartsWith("text/", StringComparison.Ordinal) || mime is "application/json" or "application/xml")
            {
                try { _ = new UTF8Encoding(false, true).GetString(bytes); }
                catch
                {
                    App.ShowBalloon(L.T("chat.attach.file"), L.T("chat.err.notUtf8", name), error: true);
                    continue;
                }
            }
            _pending.Add(new ChatAttachment
            {
                Kind = "file",
                Name = name,
                Mime = mime,
                Path = TryLocalPath(f),
                Size = bytes.Length,
                Data = bytes,
            });
        }
        RebuildPendingPanel();
        UpdateView();
    }

    private static async Task<byte[]?> ReadStorageFileAsync(IStorageFile f)
    {
        try
        {
            await using var st = await f.OpenReadAsync();
            using var ms = new MemoryStream();
            await st.CopyToAsync(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static string? TryLocalPath(IStorageFile f)
    {
        try { return f.TryGetLocalPath(); } catch { return null; }
    }

    private static string MimeOf(string name)
    {
        var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".pdf" => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            ".json" => "application/json",
            ".xml" => "application/xml",
            _ => "text/plain",
        };
    }

    private void RebuildPendingPanel()
    {
        _pendingPanel.Children.Clear();
        foreach (var a in _pending)
        {
            var att = a;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (att.Kind == "image")
            {
                var bytes = att.ReadBytes();
                if (bytes != null)
                {
                    try
                    {
                        using var ms = new MemoryStream(bytes);
                        row.Children.Add(new Image { Source = new Bitmap(ms), Height = 46, Stretch = Stretch.Uniform });
                    }
                    catch { /* не картинка — покажем только имя */ }
                }
            }
            else
            {
                row.Children.Add(Ui.Text("📄", size: 14));
            }
            var name = att.Name.Length > 26 ? att.Name[..23] + "…" : att.Name;
            row.Children.Add(Ui.Small(att.Kind == "file" ? $"{name} · {FormatSize(att.Size)}" : name));
            var rm = Ui.Btn("✕", "btn", () => { _pending.Remove(att); RebuildPendingPanel(); UpdateView(); });
            rm.Padding = new Thickness(6, 0, 6, 2);
            rm.MinHeight = 22;
            rm.FontSize = 11;
            ToolTip.SetTip(rm, L.T("chat.attach.remove"));
            row.Children.Add(rm);
            _pendingPanel.Children.Add(new Border
            {
                Background = UiTheme.Surface2Brush,
                BorderBrush = new SolidColorBrush(UiTheme.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 4, 4, 4),
                Margin = new Thickness(0, 0, 8, 6),
                Child = row,
            });
        }
        _pendingPanel.IsVisible = _pending.Count > 0;
    }

    private Control BuildMessageAttachments(IEnumerable<ChatAttachment> atts)
    {
        var panel = new WrapPanel();
        foreach (var a in atts)
        {
            if (a.Kind == "image")
            {
                Control? thumb = null;
                var bytes = a.ReadBytes();
                if (bytes != null)
                {
                    try
                    {
                        using var ms = new MemoryStream(bytes);
                        var img = new Image { Source = new Bitmap(ms), Height = 140, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 8, 4) };
                        ToolTip.SetTip(img, a.Name);
                        thumb = img;
                    }
                    catch { /* повреждённое изображение */ }
                }
                if (thumb != null) panel.Children.Add(thumb);
                else panel.Children.Add(Chip($"[{L.T("chat.att.imageMissing")}: {a.Name}]"));
            }
            else
            {
                panel.Children.Add(Chip($"📄 {a.Name} · {FormatSize(a.Size)}"));
            }
        }
        return panel;
    }

    private static Control Chip(string text) => new Border
    {
        Background = UiTheme.Surface2Brush,
        BorderBrush = new SolidColorBrush(UiTheme.Line),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(8, 4),
        Margin = new Thickness(0, 0, 8, 4),
        Child = Ui.Small(text),
    };

    // ================================================================== сжатие истории

    /// <summary>Грубая оценка токенов сообщения (по символам; картинка/файл — фиксированно). Для порогов и дележа истории.</summary>
    private static int EstimateTokens(ChatMessage m)
    {
        int t = (m.Text?.Length ?? 0) / 3 + 8;
        foreach (var a in m.Attachments) t += a.Kind == "image" ? 1500 : 400;
        return t;
    }

    private int MaxContextFor(string? alias)
    {
        if (alias == null) return 0;
        var s = App.Server.Snapshot;
        return s.FindModel(alias)?.ContextLength ?? App.Config.FindModel(alias)?.MaxContext ?? 0;
    }

    private void RebuildMessageList()
    {
        _msgList.Children.Clear();
        _msgList.Children.Add(_welcome);
        foreach (var m in _messages) AddBubble(m, streaming: false, quiet: true);
        UpdateWelcome();
    }

    /// <summary>
    /// Сжатие истории: старая часть диалога (всё, кроме последних сообщений) пересказывается моделью в сводку,
    /// старая сводка (если была) сворачивается в новую. auto = сработало по порогу заполнения контекста.
    /// </summary>
    private async Task CompactAsync(bool auto)
    {
        if (_streaming || _compacting) return;
        var s = App.Server.Snapshot;
        var alias = SelectedAlias();
        var info = alias != null ? s.FindModel(alias) : null;
        if (!s.HttpUp || alias == null || info?.IsLoaded != true || info.Asleep) return;
        int maxCtx = MaxContextFor(alias);

        int start = _messages.Count > 0 && _messages[0].Role == "summary" ? 1 : 0;
        int keepTarget = auto && maxCtx > 0 ? (int)(maxCtx * CompactKeepRatio) : 0;

        // Хвост, который остаётся дословно: минимум последний обмен (2 сообщения);
        // в авто-режиме — пока не наберём ~25% окна.
        int split = _messages.Count;
        int acc = 0;
        while (split > start)
        {
            var m = _messages[split - 1];
            if (m.Role == "summary") break;
            int kept = _messages.Count - split;
            if (kept >= 2 && acc >= keepTarget) break;
            acc += EstimateTokens(m);
            split--;
        }
        if (split <= start)
        {
            if (!auto) App.ShowBalloon(L.T("chat.compact.title"), L.T("chat.compact.tooShort"));
            return;
        }

        // Текст для модели: стенограмма сжимаемой части (включая прежнюю сводку, если она есть).
        var sb = new StringBuilder();
        for (int i = 0; i < split; i++)
        {
            var m = _messages[i];
            if (m.Role == "summary")
            {
                sb.Append(L.T("chat.compact.title")).Append(": ").AppendLine(m.Text).AppendLine();
                continue;
            }
            if (m.Role == "assistant" && (m.Error != null || string.IsNullOrEmpty(m.Text))) continue;
            if (!string.IsNullOrEmpty(m.Text))
                sb.Append(m.Role == "user" ? L.T("chat.compact.roleUser") : L.T("chat.compact.roleAssistant")).Append(": ").AppendLine(m.Text);
            foreach (var a in m.Attachments)
                sb.AppendLine(a.Kind == "image" ? L.T("chat.compact.attImage", a.Name) : L.T("chat.compact.attFile", a.Name));
            sb.AppendLine();
        }
        var transcript = sb.ToString().Trim();
        if (transcript.Length == 0) return;

        _compacting = true;
        UpdateView();

        ApiResult r;
        try
        {
            var body = new JsonObject
            {
                ["model"] = alias,
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = L.T("chat.compact.sys", SummaryMaxTokens) },
                    new JsonObject { ["role"] = "user", ["content"] = transcript }),
                ["max_tokens"] = SummaryMaxTokens,
                ["reasoning_effort"] = "none",
                ["stream"] = false,
            };
            r = await App.Server.Api.PostAsync(App.Server.Target(), "/v1/chat/completions", body, 600_000);
        }
        catch (Exception ex)
        {
            r = ApiResult.Fail(ex.Message);
        }
        _compacting = false;

        if (!r.Ok)
        {
            App.ShowBalloon(L.T("chat.compact.title"), L.T("chat.compact.fail", r.Error ?? L.T("common.unknownError")), error: true);
            UpdateView();
            return;
        }
        var message = r.Json?["choices"]?[0]?["message"];
        var summary = (J.S(message?["content"]) ?? "").Trim();
        if (summary.Length == 0)
        {
            App.ShowBalloon(L.T("chat.compact.title"), L.T("chat.compact.fail", L.T("chat.emptyAnswer")), error: true);
            UpdateView();
            return;
        }

        int oldCount = start > 0 ? _messages[0].SummarizedCount : 0;
        int newCount = 0;
        for (int i = start; i < split; i++)
            if (_messages[i].Role is "user" or "assistant") newCount++;

        var summaryMsg = new ChatMessage
        {
            Role = "summary",
            Text = summary,
            SummarizedCount = oldCount + newCount,
            PromptTokens = J.I(r.Json?["usage"]?["prompt_tokens"]) ?? 0,
            CompletionTokens = J.I(r.Json?["usage"]?["completion_tokens"]) ?? 0,
        };
        var tail = _messages.GetRange(split, _messages.Count - split);
        _messages.Clear();
        _messages.Add(summaryMsg);
        _messages.AddRange(tail);
        _ctxUsed = EstimateTokens(summaryMsg) + tail.Sum(EstimateTokens);

        RebuildMessageList();
        SaveHistory();
        UpdateView();
        ScrollToEnd(force: true);
    }

    // ================================================================== обновление вида

    private void UpdateView()
    {
        var s = App.Server.Snapshot;
        var cfg = App.Config;

        // --- загруженные модели в выпадающем списке ---
        var loaded = cfg.Models.Where(m => s.FindModel(m.Alias)?.IsLoaded == true).Select(m => m.Alias).ToList();
        var sig = string.Join("|", loaded) + "#" + (s.Model ?? "");
        if (sig != _comboSig)
        {
            _comboSig = sig;
            var prev = SelectedAlias();
            _comboUpdating = true;
            try
            {
                _modelCombo.Items.Clear();
                _comboAliases.Clear();
                foreach (var a in loaded) { _modelCombo.Items.Add(a); _comboAliases.Add(a); }
                int sel = prev != null ? _comboAliases.FindIndex(x => string.Equals(x, prev, StringComparison.OrdinalIgnoreCase)) : -1;
                if (sel < 0 && s.Model != null) sel = _comboAliases.FindIndex(x => string.Equals(x, s.Model, StringComparison.OrdinalIgnoreCase));
                if (sel < 0 && _comboAliases.Count > 0) sel = 0;
                _modelCombo.SelectedIndex = sel;
            }
            finally { _comboUpdating = false; }
        }
        _modelCombo.IsEnabled = _comboAliases.Count > 1 && !_streaming && !_compacting;

        // --- контекст ---
        var alias = SelectedAlias();
        var entry = alias != null ? cfg.FindModel(alias) : null;
        var info = alias != null ? s.FindModel(alias) : null;
        int maxCtx = info?.ContextLength ?? entry?.MaxContext ?? 0;
        var ctxText = maxCtx > 0 && _ctxUsed > 0 ? L.T("chat.ctx", FormatTokens(_ctxUsed), FormatTokens(maxCtx)) : "";
        Ui.SetText(_ctxText, ctxText);

        // --- подсказка и доступность ---
        string hint;
        bool ready = false;
        bool needDash = false;
        if (!s.HttpUp) { hint = L.T("chat.hint.serverOff"); needDash = true; }
        else if (alias == null || info?.IsLoaded != true) { hint = L.T("chat.hint.noModel"); needDash = true; }
        else if (info.Asleep) { hint = L.T("chat.hint.asleep"); needDash = true; }
        else if (_compacting) hint = L.T("chat.compact.busy");
        else if (s.Busy && !_streaming) hint = L.T("chat.hint.otherBusy");
        else if (_pending.Any(a => a.Kind == "image") && !VisionEnabled(alias)) hint = L.T("chat.hint.visionOff");
        else { hint = ""; ready = true; }

        Ui.SetText(_hint, hint);
        Ui.SetFg(_hint, hint.Length == 0 ? UiTheme.Text3Brush : (_compacting ? UiTheme.InfoBrush : UiTheme.WarnBrush));
        _btnDashLink.IsVisible = needDash;

        bool hasInput = (_input.Text ?? "").Trim().Length > 0 || _pending.Count > 0;
        _sendBtn.IsVisible = !_streaming;
        _stopBtn.IsVisible = _streaming;
        _sendBtn.IsEnabled = ready && !_streaming && hasInput;
        _btnImage.IsEnabled = !_streaming && !_compacting;
        _btnFile.IsEnabled = !_streaming && !_compacting;
        _input.IsEnabled = !_streaming && !_compacting;
        _compactBtn.IsEnabled = !_streaming && !_compacting && _messages.Count(m => m.Role is "user" or "assistant") > 2;
        _clearBtn.IsEnabled = !_streaming && !_compacting && _messages.Count > 0;
        if (!_streaming) Ui.SetText(_live, _compacting ? L.T("chat.compact.busy") : "");
    }

    // ================================================================== прокрутка и мелочи

    private void ScrollToEnd(bool force = false)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (!force)
                {
                    if (_msgScroll.Extent.Height - _msgScroll.Viewport.Height - _msgScroll.Offset.Y > 80) return;
                }
                _msgScroll.ScrollToEnd();
            }
            catch { }
        }, DispatcherPriority.Background);
    }

    private static string FormatTokens(long n)
    {
        if (n >= 1_000_000) return (n / 1_000_000.0).ToString("0.##", L.Culture) + "M";
        if (n >= 1000) return (n / 1000.0).ToString("0.#", L.Culture) + "K";
        return n.ToString(L.Culture);
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024 * 1024) return (bytes / (1024.0 * 1024.0)).ToString("0.#", L.Culture) + " MB";
        if (bytes >= 1024) return (bytes / 1024.0).ToString("0.#", L.Culture) + " KB";
        return bytes + " B";
    }
}
