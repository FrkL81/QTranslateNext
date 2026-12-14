namespace QTranslateNext.Core.Models;

/// <summary>
/// Par origen/destino ya resuelto por el LanguageResolver.
/// </summary>
public record LanguagePair(string Source, string Target, double DetectionConfidence);
