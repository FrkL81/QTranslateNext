using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Comunica con un LLM y devuelve la traducción en streaming.
/// El proveedor no construye prompts, no hace caché y no reintenta por su cuenta.
/// </summary>
public interface ITranslationProvider
{
    string Name { get; }

    IAsyncEnumerable<string> StreamTranslationAsync(
        TranslationPrompt prompt,
        string model,
        CancellationToken cancellationToken = default);

    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default);
}
