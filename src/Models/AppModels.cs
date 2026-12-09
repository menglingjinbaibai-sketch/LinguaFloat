using System.Drawing;
using System.Text.Json.Serialization;
using MediaColor = System.Windows.Media.Color;

namespace LinguaFloat.Models;

public enum ScanScopeMode
{
    PrimaryScreen = 0,
    ActiveWindow = 1
}

/// <summary>
/// Legacy v1.0 language pair enum retained for seamless settings.json migration.
/// </summary>
public enum LanguagePairMode
{
    EnToZh = 0,
    JaToZh = 1,
    JaToEn = 2
}

public enum ScriptFamily
{
    Latin = 0,
    Chinese = 1,
    Japanese = 2,
    Korean = 3,
    Cyrillic = 4,
    Arabic = 5
}

public sealed record LanguageOption(
    string Code,
    string DisplayName,
    string ShortName,
    string HeadlineName,
    string DeepLSourceCode,
    string DeepLTargetCode,
    ScriptFamily Script,
    string[] WinRtOcrTags,
    string SampleText);

public static class LanguageCatalog
{
    public static IReadOnlyList<LanguageOption> All { get; } =
    [
        new("zh-CN", "汉语", "中", "中文", "ZH", "ZH-HANS", ScriptFamily.Chinese,
            ["zh-Hans-CN", "zh-CN", "zh-Hans", "zh-SG"],
            "全局权限与实时翻译设置"),
        new("zh-TW", "繁体中文", "繁", "繁体中文", "ZH", "ZH-HANT", ScriptFamily.Chinese,
            ["zh-Hant-TW", "zh-TW", "zh-Hant-HK", "zh-HK", "zh-Hant", "zh-Hans-CN"],
            "全域權限與即時翻譯設定"),
        new("en", "英语", "英", "英文", "EN", "EN-US", ScriptFamily.Latin,
            ["en-US", "en-GB", "en"],
            "Global Permissions and Settings"),
        new("ja", "日语", "日", "日文", "JA", "JA", ScriptFamily.Japanese,
            ["ja", "ja-JP"],
            "画面の文字を自動認識して翻訳します"),
        new("ko", "韩语", "韩", "韩文", "KO", "KO", ScriptFamily.Korean,
            ["ko", "ko-KR"],
            "화면의 텍스트를 자동으로 인식하여 번역합니다"),
        new("es", "西班牙语", "西", "西班牙文", "ES", "ES", ScriptFamily.Latin,
            ["es-ES", "es-MX", "es"],
            "Permisos globales y configuración de traducción"),
        new("fr", "法语", "法", "法文", "FR", "FR", ScriptFamily.Latin,
            ["fr-FR", "fr-CA", "fr"],
            "Autorisations globales et paramètres de traduction"),
        new("de", "德语", "德", "德文", "DE", "DE", ScriptFamily.Latin,
            ["de-DE", "de"],
            "Globale Berechtigungen und Übersetzungseinstellungen"),
        new("ru", "俄语", "俄", "俄文", "RU", "RU", ScriptFamily.Cyrillic,
            ["ru-RU", "ru"],
            "Глобальные разрешения и настройки перевода"),
        new("pt", "葡萄牙语", "葡", "葡萄牙文", "PT", "PT-BR", ScriptFamily.Latin,
            ["pt-BR", "pt-PT", "pt"],
            "Permissões globais e configurações de tradução"),
        new("it", "意大利语", "意", "意大利文", "IT", "IT", ScriptFamily.Latin,
            ["it-IT", "it"],
            "Autorizzazioni globali e impostazioni di traduzione"),
        new("ar", "阿拉伯语", "阿", "阿拉伯文", "AR", "AR", ScriptFamily.Arabic,
            ["ar-SA", "ar"],
            "الأذونات العامة وإعدادات الترجمة")
    ];

    public static IReadOnlyList<(string SourceCode, string TargetCode)> QuickPairs { get; } =
    [
        ("en", "zh-CN"),
        ("zh-CN", "en"),
        ("ja", "zh-CN"),
        ("zh-CN", "ja"),
        ("es", "zh-CN"),
        ("fr", "zh-CN"),
        ("de", "zh-CN"),
        ("ko", "zh-CN"),
        ("ru", "zh-CN")
    ];

    public static LanguageOption Get(string? code)
    {
        if (!string.IsNullOrWhiteSpace(code))
        {
            string trimmed = code.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item.Code, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            if (trimmed.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))
            {
                return All[1];
            }

            if (trimmed.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                return All[0];

            string prefix = trimmed.Split('-')[0];
            foreach (var item in All)
            {
                if (string.Equals(item.Code, prefix, StringComparison.OrdinalIgnoreCase))
                    return item;
            }
        }

        return All[2]; // Default: en
    }

    public static int IndexOf(string? code)
    {
        var resolved = Get(code);
        for (int i = 0; i < All.Count; i++)
        {
            if (string.Equals(All[i].Code, resolved.Code, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return 2;
    }

    public static (LanguageOption Source, LanguageOption Target, string ShortLabel, string FullLabel, string DetailedLabel)
        GetPairMeta(string? sourceCode, string? targetCode)
    {
        var src = Get(sourceCode);
        var dst = Get(targetCode);
        if (string.Equals(src.Code, dst.Code, StringComparison.OrdinalIgnoreCase))
        {
            dst = string.Equals(src.Code, "zh-CN", StringComparison.OrdinalIgnoreCase)
                ? Get("en")
                : Get("zh-CN");
        }

        return (
            src,
            dst,
            $"{src.ShortName}→{dst.ShortName}",
            $"{src.ShortName} → {dst.ShortName}",
            $"{src.DisplayName} → {dst.DisplayName}"
        );
    }
}

public enum TranslationProviderType
{
    GoogleOnline = 0,
    MyMemoryOnline = 1,
    OpenAiCompatible = 2,
    DeepLOnline = 3,
    OllamaLocal = 4
}

public enum EngineRunState
{
    Ready = 0,
    Scanning = 1,
    Translating = 2,
    Paused = 3,
    NetworkError = 4
}

public sealed class OverlayTextBlock
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string OriginalText { get; init; } = string.Empty;
    public string TranslatedText { get; set; } = string.Empty;
    public RectangleF PhysicalBounds { get; init; }
    public MediaColor BackgroundColor { get; init; }
    public MediaColor ForegroundColor { get; init; }
}

public sealed class TranslationHistoryEntry
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string OriginalText { get; init; } = string.Empty;
    public string TranslatedText { get; init; } = string.Empty;
    public string LanguagePairLabel { get; init; } = "英→中";
    public string ProviderName { get; init; } = string.Empty;
}

public sealed class AppSettings
{
    // 默认采用「当前窗口模式」，可随时切换为「全局模式」
    public ScanScopeMode ScanScope { get; set; } = ScanScopeMode.ActiveWindow;

    // 自由组合源语言与目标语言（默认：英语 → 汉语）
    public string SourceLanguage { get; set; } = "en";
    public string TargetLanguage { get; set; } = "zh-CN";

    // 兼容旧版配置文件字段
    public LanguagePairMode? LanguagePair { get; set; }

    public TranslationProviderType Provider { get; set; } = TranslationProviderType.GoogleOnline;
    public int StabilityDelayMs { get; set; } = 250;
    public double CoverOpacity { get; set; } = 0.97;

    // OpenAI-compatible custom online provider (DeepSeek, OpenAI, SiliconFlow, etc.)
    public string OpenAiBaseUrl { get; set; } = "https://api.deepseek.com/v1";
    public string OpenAiModel { get; set; } = "deepseek-chat";

    // DeepL API endpoint
    public string DeepLBaseUrl { get; set; } = "https://api-free.deepl.com/v2/translate";

    // Local Ollama configuration (defaults to fast local qwen3.5:4b)
    public string OllamaBaseUrl { get; set; } = "http://127.0.0.1:11434";
    public string OllamaModel { get; set; } = "qwen3.5:4b";

    // Encrypted secrets (Base64 DPAPI ProtectedData, never plain text!)
    public string EncryptedOpenAiKey { get; set; } = string.Empty;
    public string EncryptedDeepLKey { get; set; } = string.Empty;

    [JsonIgnore]
    public string OpenAiApiKey { get; set; } = string.Empty;

    [JsonIgnore]
    public string DeepLApiKey { get; set; } = string.Empty;

    public void EnsureValidLanguages()
    {
        var src = LanguageCatalog.Get(SourceLanguage);
        var dst = LanguageCatalog.Get(TargetLanguage);
        if (string.Equals(src.Code, dst.Code, StringComparison.OrdinalIgnoreCase))
        {
            dst = string.Equals(src.Code, "zh-CN", StringComparison.OrdinalIgnoreCase)
                ? LanguageCatalog.Get("en")
                : LanguageCatalog.Get("zh-CN");
        }
        SourceLanguage = src.Code;
        TargetLanguage = dst.Code;
    }

    public void SetLanguages(string sourceCode, string targetCode)
    {
        string prevSrc = LanguageCatalog.Get(SourceLanguage).Code;
        string prevDst = LanguageCatalog.Get(TargetLanguage).Code;

        string nextSrc = LanguageCatalog.Get(sourceCode).Code;
        string nextDst = LanguageCatalog.Get(targetCode).Code;

        if (string.Equals(nextSrc, nextDst, StringComparison.OrdinalIgnoreCase))
        {
            // Auto-swap opposite side when user picks the same language on one side
            if (!string.Equals(nextSrc, prevSrc, StringComparison.OrdinalIgnoreCase))
                nextDst = prevSrc;
            else if (!string.Equals(nextDst, prevDst, StringComparison.OrdinalIgnoreCase))
                nextSrc = prevDst;
        }

        SourceLanguage = nextSrc;
        TargetLanguage = nextDst;
        EnsureValidLanguages();
    }

    public void SwapLanguages()
    {
        (SourceLanguage, TargetLanguage) = (TargetLanguage, SourceLanguage);
        EnsureValidLanguages();
    }

    public (LanguageOption Source, LanguageOption Target, string ShortLabel, string FullLabel, string DetailedLabel)
        GetActivePairMeta()
    {
        EnsureValidLanguages();
        return LanguageCatalog.GetPairMeta(SourceLanguage, TargetLanguage);
    }
}

public sealed class RuntimeStatusEventArgs(EngineRunState state, string message, long latencyMs = 0) : EventArgs
{
    public EngineRunState State { get; } = state;
    public string Message { get; } = message;
    public long LatencyMs { get; } = latencyMs;
}
