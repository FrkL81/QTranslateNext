using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;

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

        var service = new JsonSettingsService(paths, settings, options);
        if (settings.SchemaVersion < 2)
        {
            // Migración única v1 → v2: solo se toca el valor antiguo por defecto.
            // Cualquier otro atajo (incluso Ctrl+Alt+Space elegido a mano en v2) se respeta.
            var toggle = string.Equals(
                settings.Hotkeys.ToggleWindow, "Ctrl+Alt+Space", StringComparison.OrdinalIgnoreCase)
                ? "Ctrl+Alt+W"
                : settings.Hotkeys.ToggleWindow;
            var migrated = settings with
            {
                Hotkeys = settings.Hotkeys with { ToggleWindow = toggle },
                SchemaVersion = 2
            };

            AppLog.Current.Info(
                $"settings migrated schema={settings.SchemaVersion}->2 toggle={toggle}");
            await service.SaveAsync(migrated, cancellationToken);
        }

        return service;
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
