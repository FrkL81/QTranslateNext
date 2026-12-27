using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Language;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.Infrastructure.Localization;

/// <summary>
/// Traduce el diccionario maestro en.json al idioma pedido por el usuario usando
/// el modelo configurado, en lotes pequeños y con validación estricta de claves
/// y marcadores antes de escribir %AppData%\QTranslateNext\locales\{code}.json.
/// </summary>
public sealed class LlmUiTranslationService : IUiTranslationService
{
    private const int BatchSize = 40;
    private const int MaxBatchResponseChars = 120_000;

    private static readonly Regex PlaceholderPattern = new(@"\{\d+\}", RegexOptions.Compiled);

    private readonly IProviderRegistry _providers;
    private readonly ISettingsService _settings;
    private readonly ILocalizationService _localization;
    private readonly UserDataPaths _paths;
    private readonly IAppLogger _logger;

    public LlmUiTranslationService(
        IProviderRegistry providers,
        ISettingsService settings,
        ILocalizationService localization,
        UserDataPaths paths,
        IAppLogger? logger = null)
    {
        _providers = providers;
        _settings = settings;
        _localization = localization;
        _paths = paths;
        _logger = logger ?? AppLog.Current;
    }

    public async Task<UiTranslationReport> GenerateTranslationAsync(
        string targetLanguageInput,
        CancellationToken cancellationToken = default,
        IProgress<string>? progress = null)
    {
        var input = (targetLanguageInput ?? string.Empty).Trim();
        if (input.Length == 0)
        {
            throw new ArgumentException("Indica el idioma destino.", nameof(targetLanguageInput));
        }

        var settings = _settings.Current;
        if (string.IsNullOrWhiteSpace(settings.Provider.Model))
        {
            throw new TranslationException(
                TranslationErrorKind.Unknown,
                "Configura un modelo en Conexión antes de traducir la interfaz.");
        }

        var provider = _providers.Get(settings.Provider.Name);
        var code = await ResolveLanguageCodeAsync(provider, input, settings.Provider.Model, cancellationToken);
        var safeName = EmbeddedLocaleCatalog.SafeFileName(code);
        var master = EmbeddedLocaleCatalog.Load(EmbeddedLocaleCatalog.English);
        var batches = master.Chunk(BatchSize).ToArray();

        progress?.Report(_localization.Get("Settings.TranslatingUiTo", safeName));
        var translated = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var index = 0; index < batches.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(
                _localization.Get("Settings.TranslatingUiBatch", index + 1, batches.Length, safeName));

            var batch = batches[index].ToDictionary(pair => pair.Key, pair => pair.Value);
            var prompt = BuildBatchPrompt(code, input, batch);
            var response = await ReadResponseAsync(provider, prompt, settings.Provider.Model, cancellationToken);
            var parsed = ExtractJsonObject(response);

            foreach (var (key, original) in batch)
            {
                if (parsed.TryGetValue(key, out var value) &&
                    PlaceholdersMatch(original, value))
                {
                    translated[key] = value;
                }
            }

            _logger.Info(
                $"ui translation batch language={safeName} batch={index + 1}/{batches.Length} " +
                $"keys={batch.Count} valid={translated.Count}");
        }

        Directory.CreateDirectory(_paths.LocalesDirectory);
        var filePath = Path.Combine(_paths.LocalesDirectory, safeName + ".json");
        var json = JsonSerializer.Serialize(translated, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(filePath, json + "\n", cancellationToken);

        await _localization.ReloadAsync(cancellationToken);
        _logger.Info(
            $"ui translation saved language={safeName} translated={translated.Count} total={master.Count}");

        return new UiTranslationReport(safeName, filePath, translated.Count, master.Count);
    }

    private static async Task<string> ResolveLanguageCodeAsync(
        ITranslationProvider provider,
        string input,
        string model,
        CancellationToken cancellationToken)
    {
        if (LanguageSettings.IsValidCode(input))
        {
            return input;
        }

        var prompt = new TranslationPrompt(
            "You are a language code resolver. Reply with ONLY the BCP 47 language code of the requested language " +
            "(for example fr, de, pt-BR, ja, zh-Hans). No explanations, no punctuation, no markdown.",
            input);

        var response = await ReadResponseAsync(provider, prompt, model, cancellationToken);
        var code = LlmLanguageFallbackDetector.ParseCode(response);
        if (code is null)
        {
            throw new TranslationException(
                TranslationErrorKind.InvalidResponse,
                $"No se pudo determinar un código BCP 47 para «{input}».");
        }

        return code;
    }

    private static TranslationPrompt BuildBatchPrompt(
        string code,
        string input,
        IReadOnlyDictionary<string, string> batch)
    {
        var system =
            $"You are a UI localizer. Translate ONLY the string values of the JSON object into {code} ({input}). " +
            "Keep EXACTLY the same JSON keys and return ONLY a valid JSON object, no markdown, no explanations. " +
            "Preserve placeholders like {0} and {1} verbatim. " +
            "Do NOT translate hotkey names (Ctrl+Alt+Q, Ctrl+C), technical terms DPAPI, BCP 47, " +
            "product name QTranslateNext, author handle FrkL81, URLs, file names or numbers.";

        return new TranslationPrompt(system, JsonSerializer.Serialize(batch));
    }

    private static async Task<string> ReadResponseAsync(
        ITranslationProvider provider,
        TranslationPrompt prompt,
        string model,
        CancellationToken cancellationToken)
    {
        var accumulated = new StringBuilder();
        await foreach (var chunk in provider
            .StreamTranslationAsync(prompt, model, cancellationToken)
            .WithCancellation(cancellationToken))
        {
            if (accumulated.Length < MaxBatchResponseChars)
            {
                accumulated.Append(chunk);
            }
        }

        return accumulated.ToString();
    }

    /// <summary>Extrae el objeto JSON aunque el modelo lo devuelva dentro de bloques Markdown.</summary>
    public static Dictionary<string, string> ExtractJsonObject(string response)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(response))
        {
            return result;
        }

        var text = response.Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstBreak = text.IndexOf('\n');
            var lastBreak = text.LastIndexOf("```", StringComparison.Ordinal);
            if (firstBreak >= 0 && lastBreak > firstBreak)
            {
                text = text[(firstBreak + 1)..lastBreak].Trim();
            }
        }

        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return result;
        }

        try
        {
            using var document = JsonDocument.Parse(text[start..(end + 1)]);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                // Claves inventadas se ignoran; solo valores string son válidos.
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    result[property.Name] = property.Value.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
            // Un lote corrupto se descarta para que sus claves caigan al fallback en/es.
        }

        return result;
    }

    public static bool PlaceholdersMatch(string original, string translated)
    {
        var expected = PlaceholderPattern.Matches(original)
            .Select(match => match.Value)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        var actual = PlaceholderPattern.Matches(translated)
            .Select(match => match.Value)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        return expected.SequenceEqual(actual, StringComparer.Ordinal);
    }
}
