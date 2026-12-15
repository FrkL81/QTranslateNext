using Lingua;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Language;

/// <summary>
/// Detector local con Lingua (NuGet SearchPioneer.Lingua), modo de baja precisión,
/// idiomas restringidos a la lista configurada y muestra de 2000 caracteres.
/// Sin red y sin LLM.
/// </summary>
public sealed class LinguaLanguageDetector : ILanguageDetector, IDisposable
{
    private const int SampleCharacters = 2000;

    /// <summary>Códigos BCP 47 → miembros del enum de Lingua.</summary>
    private static readonly IReadOnlyDictionary<string, string> IsoToLinguaName =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["af"] = "Afrikaans", ["am"] = "Amharic", ["ar"] = "Arabic",
            ["az"] = "Azerbaijani", ["be"] = "Belarusian", ["bg"] = "Bulgarian",
            ["bn"] = "Bengali", ["bs"] = "Bosnian", ["ca"] = "Catalan",
            ["cs"] = "Czech", ["cy"] = "Welsh", ["da"] = "Danish",
            ["de"] = "German", ["el"] = "Greek", ["en"] = "English",
            ["eo"] = "Esperanto", ["es"] = "Spanish", ["et"] = "Estonian",
            ["eu"] = "Basque", ["fa"] = "Persian", ["fi"] = "Finnish",
            ["fr"] = "French", ["ga"] = "Irish", ["gu"] = "Gujarati",
            ["he"] = "Hebrew", ["hi"] = "Hindi", ["hr"] = "Croatian",
            ["hu"] = "Hungarian", ["hy"] = "Armenian", ["id"] = "Indonesian",
            ["is"] = "Icelandic", ["it"] = "Italian", ["ja"] = "Japanese",
            ["ka"] = "Georgian", ["kk"] = "Kazakh", ["ko"] = "Korean",
            ["la"] = "Latin", ["lg"] = "Ganda", ["lt"] = "Lithuanian",
            ["lv"] = "Latvian", ["mi"] = "Maori", ["mk"] = "Macedonian",
            ["mn"] = "Mongolian", ["mr"] = "Marathi", ["ms"] = "Malay",
            ["nb"] = "Bokmal", ["no"] = "Bokmal", ["nl"] = "Dutch",
            ["nn"] = "Nynorsk", ["om"] = "Oromo", ["pa"] = "Punjabi",
            ["pl"] = "Polish", ["pt"] = "Portuguese", ["ro"] = "Romanian",
            ["ru"] = "Russian", ["si"] = "Sinhala", ["sk"] = "Slovak",
            ["sl"] = "Slovene", ["sn"] = "Shona", ["so"] = "Somali",
            ["sq"] = "Albanian", ["sr"] = "Serbian", ["st"] = "Sotho",
            ["sv"] = "Swedish", ["sw"] = "Swahili", ["ta"] = "Tamil",
            ["te"] = "Telugu", ["th"] = "Thai", ["ti"] = "Tigrinya",
            ["tl"] = "Tagalog", ["tn"] = "Tswana", ["tr"] = "Turkish",
            ["ts"] = "Tsonga", ["uk"] = "Ukrainian", ["ur"] = "Urdu",
            ["vi"] = "Vietnamese", ["xh"] = "Xhosa", ["yo"] = "Yoruba",
            ["zh"] = "Chinese", ["zu"] = "Zulu"
        };

    private static readonly IReadOnlyDictionary<string, string> LinguaToIsoCode =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Chinese"] = "zh-Hans", ["Bokmal"] = "nb", ["Nynorsk"] = "nn",
            ["Sotho"] = "st"
        };

    private const string ResourcePrefix = "LinguaModels.";

    private static readonly Lazy<string> ModelsDirectory = new(
        ExtractModels,
        LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly object _sync = new();
    private readonly ISettingsService? _settings;
    private global::Lingua.LanguageDetector _detector;

    /// <summary>Constructor usado por DI: sigue la lista configurada en caliente.</summary>
    public LinguaLanguageDetector(ISettingsService settings)
        : this(settings.Current.Languages.GetAvailableLanguages())
    {
        _settings = settings;
        settings.Changed += OnSettingsChanged;
    }

    /// <summary>Constructor directo para pruebas y usos sin DI.</summary>
    public LinguaLanguageDetector(IEnumerable<string>? languageCodes = null)
    {
        _detector = BuildDetector(languageCodes);
    }

    public LanguageDetection Detect(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new LanguageDetection("unknown", 0.0);
        }

        var sample = text.Length <= SampleCharacters ? text : text[..SampleCharacters];
        global::Lingua.LanguageDetector detector;
        lock (_sync)
        {
            detector = _detector;
        }

        var detected = detector.DetectLanguageOf(sample);
        var code = ToCode(detected) ?? "unknown";

        double confidence = 0.0;
        if (detected != global::Lingua.Language.Unknown)
        {
            var confidences = detector.ComputeLanguageConfidenceValues(sample);
            if (confidences.TryGetValue(detected, out var value))
            {
                confidence = value;
            }
        }

        return new LanguageDetection(code, confidence);
    }

    public void Dispose()
    {
        if (_settings is not null)
        {
            _settings.Changed -= OnSettingsChanged;
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        var rebuilt = BuildDetector(settings.Languages.GetAvailableLanguages());
        lock (_sync)
        {
            _detector = rebuilt;
        }
    }

    private static global::Lingua.LanguageDetector BuildDetector(IEnumerable<string>? languageCodes)
    {
        var codes = (languageCodes ?? Defaults.DefaultLanguages)
            .Select(NormalizeCode)
            .Where(code => code is not null)
            .Select(code => code!.Value)
            .Distinct()
            .ToArray();

        if (codes.Length == 0)
        {
            codes = [global::Lingua.Language.Spanish, global::Lingua.Language.English];
        }

        var builder = global::Lingua.LanguageDetectorBuilder
            .FromLanguages(codes)
            .WithLowAccuracyMode();

        var directory = ModelsDirectory.Value;
        if (directory.Length > 0)
        {
            builder = builder.WithLanguageModelsDirectory(directory);
        }

        return builder.Build();
    }

    /// <summary>
    /// Lingua solo carga modelos desde disco. En la publicación de archivo único
    /// los modelos viajan como recursos incrustados y se extraen una sola vez.
    /// </summary>
    private static string ExtractModels()
    {
        var assembly = typeof(LinguaLanguageDetector).Assembly;
        var resources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .ToArray();
        if (resources.Length == 0)
        {
            return string.Empty;
        }

        var root = Path.Combine(Path.GetTempPath(), "QTranslateNext", "LinguaModels");
        Directory.CreateDirectory(root);

        foreach (var name in resources)
        {
            var relative = name[ResourcePrefix.Length..].Replace('\\', '/');
            var parts = relative.Split('/');
            if (parts.Length < 2)
            {
                continue;
            }

            var languageDirectory = Path.Combine(root, parts[^2]);
            var target = Path.Combine(languageDirectory, parts[^1]);
            if (File.Exists(target))
            {
                continue;
            }

            Directory.CreateDirectory(languageDirectory);
            using var source = assembly.GetManifestResourceStream(name);
            if (source is null)
            {
                continue;
            }

            var temporary = target + ".tmp";
            using (var output = File.Create(temporary))
            {
                source.CopyTo(output);
            }

            File.Move(temporary, target, overwrite: true);
        }

        return root;
    }

    private static global::Lingua.Language? NormalizeCode(string code)
    {
        var primary = code.Split('-')[0].ToLowerInvariant();
        if (!IsoToLinguaName.TryGetValue(primary, out var name))
        {
            return null;
        }

        return Enum.TryParse<global::Lingua.Language>(name, ignoreCase: false, out var language)
            ? language
            : null;
    }

    private static string? ToCode(global::Lingua.Language language)
    {
        if (language == global::Lingua.Language.Unknown)
        {
            return null;
        }

        var name = Enum.GetName(language);
        if (name is null)
        {
            return null;
        }

        if (LinguaToIsoCode.TryGetValue(name, out var code))
        {
            return code;
        }

        if (IsoToLinguaName.FirstOrDefault(pair =>
                string.Equals(pair.Value, name, StringComparison.Ordinal)).Key is { } iso)
        {
            return iso;
        }

        return null;
    }
}
