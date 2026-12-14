using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Storage;

/// <summary>Implementación de ISettingsService sobre settings.json.</summary>
public sealed class JsonSettingsService : ISettingsService
{
    private readonly UserDataPaths _paths;
    private readonly JsonSerializerOptions _options;

    private JsonSettingsService(UserDataPaths paths, AppSettings settings, JsonSerializerOptions options)
    {
        _paths = paths;
        _options = options;
        Current = settings;
    }

    public static async Task<JsonSettingsService> CreateAsync(
        UserDataPaths paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        var json = await File.ReadAllTextAsync(paths.SettingsPath, cancellationToken);
        var settings = JsonSerializer.Deserialize<AppSettings>(json, options)
            ?? Defaults.CreateAppSettings();

        return new JsonSettingsService(paths, settings, options);
    }

    public AppSettings Current { get; private set; }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await File.WriteAllTextAsync(
            _paths.SettingsPath,
            JsonSerializer.Serialize(settings, _options),
            cancellationToken);

        Current = settings;
        Changed?.Invoke(this, settings);
    }

    public event EventHandler<AppSettings>? Changed;
}
