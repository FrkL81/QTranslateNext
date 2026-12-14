using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Coordina: idiomas → términos → prompt → caché → proveedor → almacenamiento.
/// </summary>
public interface ITranslationOrchestrator
{
    /// <summary>
    /// <paramref name="partial"/> recibe el texto acumulado; la UI agrupa las actualizaciones.
    /// </summary>
    Task<TranslationResult> TranslateAsync(
        TranslationRequest request,
        IProgress<string>? partial = null,
        CancellationToken cancellationToken = default);
}
