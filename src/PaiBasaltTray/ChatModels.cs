using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaiBasaltTray;

/// <summary>Вложение сообщения чата: изображение или документ (PDF, Office, текст).</summary>
public sealed class ChatAttachment
{
    public string Kind { get; set; } = "image";   // image | file
    public string Name { get; set; } = "";
    public string Mime { get; set; } = "";
    public string? Path { get; set; }
    public long Size { get; set; }

    /// <summary>Содержимое в памяти. В историю не пишется: после перезапуска читается с диска по Path.</summary>
    [JsonIgnore] public byte[]? Data { get; set; }

    /// <summary>Байты вложения: из памяти или с диска (если история загружена без содержимого).</summary>
    public byte[]? ReadBytes()
    {
        if (Data != null) return Data;
        if (!string.IsNullOrEmpty(Path) && File.Exists(Path))
        {
            try { Data = File.ReadAllBytes(Path); return Data; } catch { return null; }
        }
        return null;
    }
}

/// <summary>Одно сообщение диалога с моделью.</summary>
public sealed class ChatMessage
{
    public string Role { get; set; } = "user"; // user | assistant
    public string Text { get; set; } = "";
    public string? Reasoning { get; set; }
    public List<ChatAttachment> Attachments { get; set; } = new();
    public DateTime At { get; set; } = DateTime.Now;

    // Статистика ответа (у ассистента) — из usage/timings сервера.
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int ReasoningTokens { get; set; }
    public double PromptPerSec { get; set; }
    public double PredictPerSec { get; set; }
    public int DraftN { get; set; }
    public int DraftAccepted { get; set; }
    public double ElapsedS { get; set; }
    public string? Error { get; set; }
    public bool Cancelled { get; set; }

    /// <summary>Роль «summary»: сводка старой части диалога. Сколькo сообщений в неё свёрнуто (для подписи).</summary>
    public int SummarizedCount { get; set; }
}

/// <summary>История чата в %ConfigDir%/chat_history.json (переживает перезапуск приложения).</summary>
public static class ChatHistoryStore
{
    private const int MaxMessages = 200;

    public static string FilePath => System.IO.Path.Combine(AppSettings.Dir, "chat_history.json");

    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static List<ChatMessage> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new List<ChatMessage>();
            var list = JsonSerializer.Deserialize<List<ChatMessage>>(File.ReadAllText(FilePath), Opt);
            return list ?? new List<ChatMessage>();
        }
        catch
        {
            return new List<ChatMessage>();
        }
    }

    public static void Save(List<ChatMessage> messages)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tail = messages.Count > MaxMessages
                ? messages.GetRange(messages.Count - MaxMessages, MaxMessages)
                : messages;
            File.WriteAllText(FilePath, JsonSerializer.Serialize(tail, Opt));
        }
        catch { /* история не критична */ }
    }

    public static void Clear()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
    }
}
