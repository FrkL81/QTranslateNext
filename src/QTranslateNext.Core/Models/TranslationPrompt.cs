namespace QTranslateNext.Core.Models;

/// <summary>
/// Prompt ya construido: instrucciones de sistema y texto del usuario.
/// </summary>
public record TranslationPrompt(string SystemPrompt, string UserText);
