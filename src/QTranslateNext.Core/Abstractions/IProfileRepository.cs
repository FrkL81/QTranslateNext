using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>Lectura de profiles.json.</summary>
public interface IProfileRepository
{
    Task<IReadOnlyList<TranslationProfile>> LoadAllAsync(CancellationToken cancellationToken = default);
}
