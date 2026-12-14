using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>Consulta y gestión del historial sobre la misma tabla Translations.</summary>
public interface IHistoryRepository
{
    Task<IReadOnlyList<TranslationResult>> QueryAsync(
        HistoryQuery query,
        CancellationToken cancellationToken = default);

    Task SetFavoriteAsync(string cacheKey, bool isFavorite, CancellationToken cancellationToken = default);

    Task DeleteAsync(string cacheKey, CancellationToken cancellationToken = default);

    Task ClearAsync(bool keepFavorites = true, CancellationToken cancellationToken = default);
}
