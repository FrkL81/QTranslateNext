using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Storage;

/// <summary>Lectura de profiles.json.</summary>
public sealed class JsonProfileRepository : IProfileRepository
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly UserDataPaths _paths;

    public JsonProfileRepository(UserDataPaths paths) => _paths = paths;

    public async Task<IReadOnlyList<TranslationProfile>> LoadAllAsync(
        CancellationToken cancellationToken = default)
    {
        var json = await File.ReadAllTextAsync(_paths.ProfilesPath, cancellationToken);
        var document = JsonSerializer.Deserialize<ProfilesDocument>(json, Options);
        return document?.Profiles is { Count: > 0 }
            ? document.Profiles
            : Defaults.CreateProfiles();
    }
}
