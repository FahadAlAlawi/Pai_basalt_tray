using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PaiBasaltTray;

/// <summary>Безопасные геттеры/сеттеры для JsonNode.</summary>
public static class J
{
    public static string? S(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<string>(out var s)) return s;
        try { return v.ToString(); } catch { return null; }
    }

    public static int? I(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return (int)Math.Clamp(l, int.MinValue, int.MaxValue);
        if (v.TryGetValue<double>(out var d)) return (int)Math.Round(d);
        if (v.TryGetValue<string>(out var s) && int.TryParse(s, out var p)) return p;
        return null;
    }

    public static double? D(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<string>(out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }

    public static bool? B(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<bool>(out var b)) return b;
        return null;
    }

    public static long? L(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var d)) return (long)Math.Round(d);
        if (v.TryGetValue<string>(out var s) && long.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }
}

/// <summary>Одна запись модели в basalt_config.json (обёртка над узлом, сохраняет незнакомые ключи).</summary>
public sealed class ModelEntry
{
    public JsonObject Node { get; }
    internal ModelEntry(JsonObject node) => Node = node;

    public string ModelPath
    {
        get => J.S(Node["model"]) ?? "";
        set => Node["model"] = value;
    }

    public string Alias
    {
        get
        {
            var a = J.S(Node["alias"]);
            return string.IsNullOrWhiteSpace(a) ? Path.GetFileNameWithoutExtension(ModelPath) : a;
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value)) Node.Remove("alias");
            else Node["alias"] = value.Trim();
        }
    }

    public string Gpu { get => J.S(Node["gpu"]) ?? ""; set => SetOrRemove("gpu", value); }
    public string Kv { get => J.S(Node["kv"]) ?? ""; set => SetOrRemove("kv", value); }
    public string Vision { get => J.S(Node["vision"]) ?? ""; set => SetOrRemove("vision", value); }
    public string ReasoningEffort { get => J.S(Node["reasoning-effort"]) ?? ""; set => SetOrRemove("reasoning-effort", value); }

    // ---------- сэмплинг и защита от зацикливания (null — ключа нет, действует значение из файла модели) ----------
    public double? Temperature { get => J.D(Node["temperature"]); set => SetNum("temperature", value); }
    public double? TopP { get => J.D(Node["top-p"]); set => SetNum("top-p", value); }
    public int? TopK { get => J.I(Node["top-k"]); set => SetInt("top-k", value); }
    public double? MinP { get => J.D(Node["min-p"]); set => SetNum("min-p", value); }
    public double? PresencePenalty { get => J.D(Node["presence-penalty"]); set => SetNum("presence-penalty", value); }
    public double? FrequencyPenalty { get => J.D(Node["frequency-penalty"]); set => SetNum("frequency-penalty", value); }
    public double? RepetitionPenalty { get => J.D(Node["repetition-penalty"]); set => SetNum("repetition-penalty", value); }
    public int? PenaltyLastN { get => J.I(Node["penalty-last-n"]); set => SetInt("penalty-last-n", value); }
    public long? Seed { get => J.L(Node["seed"]); set => SetLong("seed", value); }
    public int? ThinkingLoopTokens { get => J.I(Node["thinking-loop-tokens"]); set => SetInt("thinking-loop-tokens", value); }
    public int? ThinkingCycleTokens { get => J.I(Node["thinking-cycle-tokens"]); set => SetInt("thinking-cycle-tokens", value); }
    public int? ThinkingMaxCodeblocks { get => J.I(Node["thinking-max-codeblocks"]); set => SetInt("thinking-max-codeblocks", value); }

    private void SetLong(string key, long? value)
    {
        if (value is long v) Node[key] = v;
        else Node.Remove(key);
    }

    private void SetNum(string key, double? value)
    {
        if (value is double v && double.IsFinite(v)) Node[key] = Math.Round(v, 6);
        else Node.Remove(key);
    }

    private void SetInt(string key, int? value)
    {
        if (value is int v) Node[key] = v;
        else Node.Remove(key);
    }

    public int? MaxContext
    {
        get => J.I(Node["max-context"]);
        set
        {
            if (value is > 0) Node["max-context"] = value.Value;
            else Node.Remove("max-context");
        }
    }

    /// <summary>expert-cache: "auto" или число экспертов, которые держатся в VRAM (только для MoE-моделей).
    /// Пустая строка — поле не задано (движок решает сам).</summary>
    public string ExpertCache
    {
        get => J.S(Node["expert-cache"]) ?? "";
        set
        {
            var v = (value ?? "").Trim();
            if (v.Length == 0) { Node.Remove("expert-cache"); return; }
            if (int.TryParse(v, out var n) && n > 0) Node["expert-cache"] = n;
            else Node["expert-cache"] = v;
        }
    }

    /// <summary>spec: окно верификации драфтера. null — по умолчанию модели, 0 — драфтер выключен.</summary>
    public int? Spec
    {
        get => J.I(Node["spec"]);
        set
        {
            if (value is int v) Node["spec"] = v;
            else Node.Remove("spec");
        }
    }

    private void SetOrRemove(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) Node.Remove(key);
        else Node[key] = value.Trim();
    }

    public ModelEntry Clone() => new((JsonObject)Node.DeepClone());
}

/// <summary>Чтение/правка basalt_config.json без потери незнакомых полей.</summary>
public sealed class BasaltConfig
{
    public string FilePath { get; private set; }
    public JsonObject Root { get; private set; }
    public string? LoadError { get; private set; }

    private static readonly JsonSerializerOptions OutOpt = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonDocumentOptions DocOpt = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private BasaltConfig(string path, JsonObject root) { FilePath = path; Root = root; }

    public static BasaltConfig CreateDefault(string path)
    {
        var root = new JsonObject
        {
            ["version"] = 2,
            ["models"] = new JsonArray(),
            ["engine"] = new JsonObject(),
            ["server"] = new JsonObject { ["host"] = "127.0.0.1", ["port"] = 8080 },
        };
        return new BasaltConfig(path, root);
    }

    public static BasaltConfig Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return CreateDefault(path);
        try
        {
            var text = File.ReadAllText(path);
            var node = JsonNode.Parse(text, nodeOptions: null, documentOptions: DocOpt);
            if (node is JsonObject obj) return new BasaltConfig(path, obj);
            var c = CreateDefault(path);
            c.LoadError = "Файл конфигурации не является JSON-объектом.";
            return c;
        }
        catch (Exception ex)
        {
            var c = CreateDefault(path);
            c.LoadError = "Не удалось прочитать конфигурацию: " + ex.Message;
            return c;
        }
    }

    // ---------- server ----------
    private JsonObject EnsureServer()
    {
        if (Root["server"] is not JsonObject s)
        {
            s = new JsonObject();
            Root["server"] = s;
        }
        return s;
    }

    public string Host
    {
        get => J.S(Root["server"]?["host"]) ?? "127.0.0.1";
        set => EnsureServer()["host"] = string.IsNullOrWhiteSpace(value) ? "127.0.0.1" : value.Trim();
    }

    public int Port
    {
        get => J.I(Root["server"]?["port"]) ?? 8080;
        set => EnsureServer()["port"] = Math.Clamp(value, 1, 65535);
    }

    /// <summary>Адрес для подключения трея (0.0.0.0 → 127.0.0.1).</summary>
    public string ConnectHost
    {
        get
        {
            var h = Host;
            return h is "0.0.0.0" or "::" or "[::]" or "*" or "" ? "127.0.0.1" : h;
        }
    }

    public string BaseUrl => $"http://{ConnectHost}:{Port}";

    // ---------- engine ----------
    private JsonObject EnsureEngine()
    {
        if (Root["engine"] is not JsonObject e)
        {
            e = new JsonObject();
            Root["engine"] = e;
        }
        return e;
    }

    public bool ResidentExperts
    {
        get => J.B(Root["engine"]?["resident-experts"]) ?? false;
        set => EnsureEngine()["resident-experts"] = value;
    }

    public int? VramReserveMib
    {
        get => J.I(Root["engine"]?["vram-reserve-mib"]);
        set
        {
            if (value is > 0) EnsureEngine()["vram-reserve-mib"] = value.Value;
            else (Root["engine"] as JsonObject)?.Remove("vram-reserve-mib");
        }
    }

    public int? IdleUnload
    {
        get => J.I(Root["engine"]?["idle-unload"]);
        set
        {
            if (value is > 0) EnsureEngine()["idle-unload"] = value.Value;
            else (Root["engine"] as JsonObject)?.Remove("idle-unload");
        }
    }

    // ---------- models ----------
    public List<ModelEntry> Models
    {
        get
        {
            var list = new List<ModelEntry>();
            if (Root["models"] is JsonArray arr)
                foreach (var n in arr)
                    if (n is JsonObject o) list.Add(new ModelEntry(o));
            return list;
        }
    }

    public ModelEntry AddModel(string modelPath, string? alias = null)
    {
        if (Root["models"] is not JsonArray arr)
        {
            arr = new JsonArray();
            Root["models"] = arr;
        }
        var node = new JsonObject { ["model"] = modelPath };
        if (!string.IsNullOrWhiteSpace(alias)) node["alias"] = alias.Trim();
        arr.Add(node);
        return new ModelEntry(node);
    }

    public void RemoveModel(ModelEntry entry)
    {
        if (Root["models"] is JsonArray arr)
        {
            for (int i = arr.Count - 1; i >= 0; i--)
                if (ReferenceEquals(arr[i], entry.Node)) arr.RemoveAt(i);
        }
    }

    public static string NormPath(string p)
    {
        try { return Path.GetFullPath(p.Replace('/', Path.DirectorySeparatorChar)).TrimEnd('\\', '/'); }
        catch { return p.Trim(); }
    }

    public bool HasModelPath(string modelPath)
    {
        var norm = NormPath(modelPath);
        return Models.Any(m => string.Equals(NormPath(m.ModelPath), norm, StringComparison.OrdinalIgnoreCase));
    }

    public ModelEntry? FindModel(string aliasOrPath)
    {
        return Models.FirstOrDefault(m =>
            string.Equals(m.Alias, aliasOrPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(NormPath(m.ModelPath), NormPath(aliasOrPath), StringComparison.OrdinalIgnoreCase));
    }

    // ---------- сериализация ----------
    public string ToJson() => Root.ToJsonString(OutOpt);

    public BasaltConfig Clone() => new(FilePath, (JsonObject)Root.DeepClone());

    /// <summary>Записать конфиг (с резервной копией .bak рядом).</summary>
    public void Save()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        try
        {
            if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".bak", overwrite: true);
            var tmp = FilePath + ".tray-tmp";
            File.WriteAllText(tmp, ToJson());
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            throw new IOException("Не удалось записать конфигурацию: " + ex.Message, ex);
        }
    }

    public void SaveTo(string path)
    {
        var tmp = path + ".tray-tmp";
        File.WriteAllText(tmp, ToJson());
        File.Move(tmp, path, overwrite: true);
    }
}
