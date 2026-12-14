namespace QTranslateNext.Core.Models;

/// <summary>
/// Resultado de una traducción. Sirve tanto para caché como para historial (tabla única).
/// </summary>
public record TranslationResult(
    string TranslatedText,
    string OriginalText,
    string SourceLanguage,
    string TargetLanguage,
    string ProfileName,
    string Provider,
    string Model,
    string CacheKey,
    DateTime Timestamp,
    bool FromCache);
