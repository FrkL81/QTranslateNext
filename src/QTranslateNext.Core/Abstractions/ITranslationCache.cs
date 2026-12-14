using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>Búsqueda y almacenamiento de resultados en la tabla única Translations.</summary>
public interface ITranslationCache
{
    /// <summary>Obtiene un resultado y actualiza LastUsedAt / UseCount.</summary>
    Task<TranslationResult?> TryGetAsync(string cacheKey, CancellationToken cancellationToken = default);

    Task StoreAsync(TranslationResult result, CancellationToken cancellationToken = default);

    /// <summary>Purga las entradas menos usadas recientemente; nunca toca favoritos.</summary>
    Task PurgeAsync(int maxEntries, CancellationToken cancellationToken = default);

    Task<int> GetCountAsync(CancellationToken cancellationToken = default);
}
