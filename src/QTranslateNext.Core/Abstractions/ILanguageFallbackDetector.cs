namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Detecta el código BCP 47 mediante el modelo LLM cuando la detección local
/// devuelve "unknown". Devuelve null si no puede determinarse con seguridad.
/// </summary>
public interface ILanguageFallbackDetector
{
    Task<string?> DetectLanguageCodeAsync(
        string text,
        CancellationToken cancellationToken = default);
}
