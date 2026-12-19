using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PaiBasaltTray;

/// <summary>Настройки самого трей-приложения (settings.json в папке настроек приложения).</summary>
public sealed class AppSettings
{
    public string ServerDir { get; set; } = "";
    public string ConfigPath { get; set; } = "";
    public string KeyPath { get; set; } = "";
    public string PythonPath { get; set; } = "";
    public string ModelsDir { get; set; } = "";
    public string LogPath { get; set; } = "";

    public bool AutoStartWithWindows { get; set; }
    public bool StartServerOnLaunch { get; set; }
    public bool StopServerOnExit { get; set; } = true;
    public bool AutoRestartOnCrash { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool CheckUpdatesOnLaunch { get; set; } = true;
    public bool Notifications { get; set; } = true;

    /// <summary>Код языка интерфейса (en, ar, es, fr, it, ko, ru, tr, zh); пусто — системный.</summary>
    public string Language { get; set; } = "";

    /// <summary>Мастер первого запуска пройден.</summary>
    public bool FirstRunDone { get; set; }

    [JsonIgnore] public static string Dir => Platform.ConfigDir;
    [JsonIgnore] public static string FilePath => Path.Combine(Dir, "settings.json");

    [JsonIgnore] public string ConfigFile => string.IsNullOrWhiteSpace(ConfigPath) ? Path.Combine(ServerDir, "basalt_config.json") : ConfigPath;
    [JsonIgnore] public string KeyFile => string.IsNullOrWhiteSpace(KeyPath) ? Path.Combine(ServerDir, "basalt-key.txt") : KeyPath;
    [JsonIgnore]
    public string LogFile
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(LogPath)) return LogPath;
            var trimmed = ServerDir.TrimEnd('\\', '/');
            var parent = Path.GetDirectoryName(trimmed);
            return Path.Combine(string.IsNullOrEmpty(parent) ? trimmed : parent, "basalt-rtx40-server.log");
        }
    }
    [JsonIgnore] public string ExePath => Platform.BasaltExePath(ServerDir);
    [JsonIgnore] public string Version => DetectVersion(ServerDir);

    private static readonly JsonSerializerOptions JsonOpt = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOpt) ?? new AppSettings();
            // миграция со старой папки настроек (BasaltTray) на Windows
            if (Platform.IsWindows)
            {
                var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BasaltTray", "settings.json");
                if (File.Exists(legacy))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(legacy), JsonOpt) ?? new AppSettings();
            }
        }
        catch { /* повреждённый файл — начинаем с чистых настроек */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOpt));
        }
        catch { /* не критично */ }
    }

    /// <summary>Автопоиск папки сервера, Python и папки моделей (заполняет только пустые поля, если overwrite = false).</summary>
    public void AutoDetect(bool overwrite)
    {
        if (overwrite || string.IsNullOrWhiteSpace(ServerDir) || !Directory.Exists(ServerDir))
            ServerDir = Platform.FindServerDir() ?? ServerDir;

        if (overwrite || string.IsNullOrWhiteSpace(PythonPath) || !Platform.PythonExists(PythonPath))
            PythonPath = Platform.DetectPythonDir() ?? "";

        // несуществующую папку моделей не подменяем: путь задаёт пользователь, мастер/настройки предложат её создать
        if (overwrite || string.IsNullOrWhiteSpace(ModelsDir))
            ModelsDir = Platform.DefaultModelsDir();
    }

    public static string? FindServerDir() => Platform.FindServerDir();

    private static readonly Regex VersionRx = new(@"v?(\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);

    public static string DetectVersion(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return "";
        var m = VersionRx.Match(Path.GetFileName(dir.TrimEnd('\\', '/')));
        return m.Success ? m.Groups[1].Value : "";
    }

    public static Version? ParseVersion(string text)
    {
        var m = VersionRx.Match(text ?? "");
        if (!m.Success) return null;
        var parts = m.Groups[1].Value.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        return parts.Length switch
        {
            2 => new Version(parts[0], parts[1]),
            >= 3 => new Version(parts[0], parts[1], parts[2]),
            _ => null,
        };
    }

    public static bool PythonExists(string path) => Platform.PythonExists(path);

    /// <summary>Папка с python: из настроек, либо автопоиск типовых мест установки.</summary>
    public string EffectivePythonDir()
    {
        if (Platform.PythonExists(PythonPath))
        {
            try
            {
                if (File.Exists(PythonPath)) return Path.GetDirectoryName(PythonPath) ?? "";
                return PythonPath;
            }
            catch { }
        }
        return Platform.DetectPythonDir() ?? "";
    }

    public static string? DetectPythonDir() => Platform.DetectPythonDir();

    public void ApplyAutoStart() => Platform.ApplyAutoStart(AutoStartWithWindows);
}
