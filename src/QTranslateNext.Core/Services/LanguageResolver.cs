using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Services;

/// <summary>
/// Aplica la regla principal/secundario: con auto detecta localmente; si el idioma
/// detectado es el principal se traduce al secundario y en cualquier otro caso al principal.
/// </summary>
public sealed class LanguageResolver : ILanguageResolver
{
    private readonly ILanguageDetector _detector;
    private readonly ISettingsService _settings;

    public LanguageResolver(ILanguageDetector detector, ISettingsService settings)
    {
        _detector = detector;
        _settings = settings;
    }

    public LanguagePair Resolve(string text, string source, string? target)
    {
        double confidence = 1.0;

        // Un binding de ComboBox puede escribir null durante un refresco: se trata
        // como "auto" en lugar de propagar el valor al detector.
        var requestedSource = string.IsNullOrWhiteSpace(source) ? "auto" : source.Trim();
        var resolvedSource = requestedSource;

        if (IsAuto(requestedSource))
        {
            var detection = _detector.Detect(text);
            resolvedSource = detection.Language;
            confidence = detection.Confidence;
        }

        // contracts §7: el destino nunca puede ser "auto".
        if (string.IsNullOrWhiteSpace(target) || IsAuto(target))
        {
            target = null;
        }
        else
        {
            target = target.Trim();
        }

        var languages = _settings.Current.Languages;
        var resolvedTarget = target ??
            (IsLanguage(resolvedSource, languages.Primary) ? languages.Secondary : languages.Primary);

        return new LanguagePair(resolvedSource, resolvedTarget, confidence);
    }

    private static bool IsAuto(string? value)
        => string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Compara códigos BCP 47 por subtag principal (es-ES equivale a es).
    /// Nunca lanza si el binding dejó alguno de los dos valores a null.
    /// </summary>
    private static bool IsLanguage(string? detected, string? configured)
    {
        if (string.IsNullOrWhiteSpace(detected) || string.IsNullOrWhiteSpace(configured))
        {
            return false;
        }

        if (string.Equals(detected, configured, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var detectedPrimary = detected.Split('-')[0];
        var configuredPrimary = configured.Split('-')[0];
        return string.Equals(detectedPrimary, configuredPrimary, StringComparison.OrdinalIgnoreCase);
    }
}
