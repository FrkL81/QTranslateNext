namespace QTranslateNext.Core.Models;

/// <summary>
/// Consulta paginada al historial. La paginación es obligatoria (contracts §3.3).
/// </summary>
public record HistoryQuery(
    string? Text,
    string? Language,
    bool FavoritesOnly,
    int Skip,
    int Take);
