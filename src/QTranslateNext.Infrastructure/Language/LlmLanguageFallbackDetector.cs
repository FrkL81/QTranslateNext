using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Language;

/// <summary>
/// Fallback de detección con el modelo configurado, usado únicamente cuando
/// Lingua devuelve "unknown". Solicita un código BCP 47 y valida estrictamente
/// la respuesta para no propagar explicaciones ni texto del modelo.
/// </summary>
public sealed class LlmLanguageFallbackDetector : ILanguageFallbackDetector
{
    private const int SampleChars = 500;
    private const int MaxResponseChars = 160;

    private readonly IProviderRegistry _providers;
    private readonly ISettingsService _settings;
    private readonly IAppLogger _logger;

    public LlmLanguageFallbackDetector(
        IProviderRegistry providers,
        ISettingsService settings,
        IAppLogger? logger = null)
    {
        _providers = providers;
        _settings = settings;
        _logger = logger ?? AppLog.Current;
    }

    public async Task<string?> DetectLanguageCodeAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var settings = _settings.Current;
        if (string.IsNullOrWhiteSpace(settings.Provider.Model))
        {
            return null;
        }

        var sample = text.Trim();
        if (sample.Length > SampleChars)
        {
            sample = sample[..SampleChars];
        }

        var prompt = new TranslationPrompt(
            "You are a language identifier. Reply with ONLY the BCP 47 language code of the user's text " +
            "(for example es, en, fr, pt-BR, de, ja, zh-Hans). " +
            "If the language cannot be determined, reply with ONLY the word unknown. " +
            "No explanations, no punctuation, no quotes, no markdown.",
            sample);

        var provider = _providers.Get(settings.Provider.Name);
        var accumulated = new System.Text.StringBuilder();

        await foreach (var chunk in provider
            .StreamTranslationAsync(prompt, settings.Provider.Model, cancellationToken)
            .WithCancellation(cancellationToken))
        {
            if (accumulated.Length < MaxResponseChars)
            {
                accumulated.Append(chunk);
            }
        }

        var code = ParseCode(accumulated.ToString());
        _logger.Info(
            $"llm language fallback detected={(code ?? "none")} " +
            $"text={LogSanitizer.DescribeText(sample)}");
        return code;
    }

    /// <summary>Acepta solo un código BCP 47 limpio; rechaza explicaciones y "unknown".</summary>
    public static string? ParseCode(string? response)
    {
        var candidate = (response ?? string.Empty).Trim();
        if (candidate.StartsWith("```", StringComparison.Ordinal))
        {
            var firstBreak = candidate.IndexOf('\n');
            var lastBreak = candidate.LastIndexOf("```", StringComparison.Ordinal);
            if (firstBreak >= 0 && lastBreak > firstBreak)
            {
                candidate = candidate[(firstBreak + 1)..lastBreak].Trim();
            }
        }

        candidate = candidate.Trim('"', '\'', '`', ' ', '\t', '\r', '\n');
        if (candidate.Length == 0 || candidate.Length > 35 ||
            string.Equals(candidate, "unknown", StringComparison.OrdinalIgnoreCase) ||
            candidate.Any(char.IsWhiteSpace) ||
            !LanguageSettings.IsValidCode(candidate))
        {
            return null;
        }

        return candidate;
    }
}
