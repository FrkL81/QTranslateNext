namespace QTranslateNext.Core.Models;

/// <summary>
/// Resultado del detector local de idioma.
/// </summary>
public record LanguageDetection(string Language, double Confidence);
