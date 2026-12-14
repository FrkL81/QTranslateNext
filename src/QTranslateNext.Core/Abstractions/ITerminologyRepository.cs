using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>Lectura y escritura de terminology.json.</summary>
public interface ITerminologyRepository
{
    Task<IReadOnlyList<TermEntry>> LoadAllAsync(CancellationToken cancellationToken = default);

    Task SaveAllAsync(IReadOnlyList<TermEntry> entries, CancellationToken cancellationToken = default);
}
