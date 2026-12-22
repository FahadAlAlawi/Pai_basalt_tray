using System.Globalization;

namespace PaiBasaltTray;

/// <summary>Локализация интерфейса. Набор языков и поведение — как в веб-консоли Basalt:
/// выбор из списка (родные названия), «системный» по языку ОС, запоминание выбора, переключение без перезапуска.</summary>
public static class L
{
    public static readonly string[] Order = { "en", "ar", "es", "fr", "it", "ko", "ru", "tr", "zh" };

    private static readonly (string Code, string Native, string AutoName)[] _locales =
    {
        ("en", "English", "System"),
        ("ar", "العربية", "النظام"),
        ("es", "Español", "Sistema"),
        ("fr", "Français", "Système"),
        ("it", "Italiano", "Sistema"),
        ("ko", "한국어", "시스템"),
        ("ru", "Русский", "Системный"),
        ("tr", "Türkçe", "Sistem"),
        ("zh", "中文", "跟随系统"),
    };

    public static IReadOnlyList<(string Code, string Native, string AutoName)> Locales => _locales;

    private static readonly Dictionary<string, CultureInfo> _cultures = new()
    {
        ["en"] = CultureInfo.GetCultureInfo("en-US"),
        ["ar"] = CultureInfo.InvariantCulture, // латинские цифры, как в веб-консоли
        ["es"] = CultureInfo.GetCultureInfo("es-ES"),
        ["fr"] = CultureInfo.GetCultureInfo("fr-FR"),
        ["it"] = CultureInfo.GetCultureInfo("it-IT"),
        ["ko"] = CultureInfo.GetCultureInfo("ko-KR"),
        ["ru"] = CultureInfo.GetCultureInfo("ru-RU"),
        ["tr"] = CultureInfo.GetCultureInfo("tr-TR"),
        ["zh"] = CultureInfo.GetCultureInfo("zh-CN"),
    };

    private static readonly Dictionary<string, Dictionary<string, string>> _dicts = Build();

    public static string Code { get; private set; } = "en";
    public static CultureInfo Culture => _cultures.TryGetValue(Code, out var c) ? c : CultureInfo.InvariantCulture;
    public static bool IsRtl => Code == "ar";
    public static string AutoName => _locales.First(l => l.Code == Code).AutoName;
    public static string NativeName(string code) => _locales.FirstOrDefault(l => l.Code == code).Native ?? code;

    private static Dictionary<string, Dictionary<string, string>> Build()
    {
        var d = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var code in Order) d[code] = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var table in new[] { LocaleDataA.Strings, LocaleDataB.Strings, LocaleDataC.Strings, LocaleDataD.Strings })
        {
            foreach (var kv in table)
            {
                for (int i = 0; i < Order.Length && i < kv.Value.Length; i++)
                {
                    if (!string.IsNullOrEmpty(kv.Value[i]))
                        d[Order[i]][kv.Key] = kv.Value[i];
                }
            }
        }
        return d;
    }

    /// <summary>Код языка: сохранённый выбор → язык ОС, если поддерживается → English (как в веб-консоли).</summary>
    public static string Resolve(string? saved)
    {
        if (!string.IsNullOrEmpty(saved) && _dicts.ContainsKey(saved)) return saved;
        try
        {
            var ui = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            if (_dicts.ContainsKey(ui)) return ui;
        }
        catch { }
        return "en";
    }

    public static void Init(string? saved) => Code = Resolve(saved);

    public static void Set(string code)
    {
        if (_dicts.ContainsKey(code)) Code = code;
    }

    public static string T(string key, params object?[] args)
    {
        if (!_dicts.TryGetValue(Code, out var dict) || !dict.TryGetValue(key, out var fmt))
            fmt = _dicts["en"].TryGetValue(key, out var en) ? en : key;
        if (args.Length == 0) return fmt;
        try
        {
            return string.Format(Culture, fmt, args);
        }
        catch (FormatException)
        {
            try
            {
                var fallback = _dicts["en"].TryGetValue(key, out var en2) ? en2 : key;
                return string.Format(CultureInfo.InvariantCulture, fallback, args);
            }
            catch { return fmt; }
        }
    }
}
