namespace QTranslateNext.Core.Models;

/// <summary>
/// Describe qué texto traducir. No valida idiomas y no impone longitud máxima (ADR-007).
/// </summary>
public record TranslationRequest(
    string Text,
    string SourceLanguage,
    string? TargetLanguage,
    string ProfileName);
