namespace QTranslateNext.Core.Models;

/// <summary>
/// Perfil de traducción: nombre de un archivo de prompt y opciones asociadas (ADR-010).
/// </summary>
public record TranslationProfile(
    string Name,
    string Description,
    string PromptFile,
    bool PreserveFormatting);
