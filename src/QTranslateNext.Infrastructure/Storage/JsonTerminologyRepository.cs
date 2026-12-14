using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Storage;

/// <summary>Lectura y escritura de terminology.json.</summary>
public sealed class JsonTerminologyRepository : ITerminologyRepository
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly UserDataPaths _paths;

    public JsonTerminologyRepository(UserDataPaths paths) => _paths = paths;

    public async Task<IReadOnlyList<TermEntry>> LoadAllAsync(
        CancellationToken cancellationToken = default)
    {
        var json = await File.ReadAllTextAsync(_paths.TerminologyPath, cancellationToken);
        var document = JsonSerializer.Deserialize<TerminologyDocument>(json, Options);
        return document?.Entries ?? [];
    }

    public async Task SaveAllAsync(
        IReadOnlyList<TermEntry> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var document = new TerminologyDocument
        {
            Entries = [.. entries],
            LastModified = DateTime.UtcNow
        };

        await File.WriteAllTextAsync(
            _paths.TerminologyPath,
            JsonSerializer.Serialize(document, Options),
            cancellationToken);
    }
}
