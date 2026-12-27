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
        var migrated = settings;

        if (migrated.SchemaVersion < 2)
        {
            // Migración única v1 → v2: solo se toca el valor antiguo por defecto.
            // Cualquier otro atajo (incluso Ctrl+Alt+Space elegido a mano en v2) se respeta.
            var toggle = string.Equals(
                migrated.Hotkeys.ToggleWindow, "Ctrl+Alt+Space", StringComparison.OrdinalIgnoreCase)
                ? "Ctrl+Alt+W"
                : migrated.Hotkeys.ToggleWindow;
            migrated = migrated with
            {
                Hotkeys = migrated.Hotkeys with { ToggleWindow = toggle },
                SchemaVersion = 2
            };

            AppLog.Current.Info(
                $"settings migrated schema={settings.SchemaVersion}->2 toggle={toggle}");
        }

        if (migrated.SchemaVersion < 3)
        {
            // Migración v2 → v3: nuevos campos opcionales con valores por defecto
            // (UseLlmDetectionFallback=true, UiLanguage=null); no se tocan atajos ni idiomas.
            migrated = migrated with { SchemaVersion = 3 };
            AppLog.Current.Info($"settings migrated schema={settings.SchemaVersion}->3");
        }

        if (!ReferenceEquals(migrated, settings))
        {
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
