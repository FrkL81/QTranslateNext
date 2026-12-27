using System.Globalization;
using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.Infrastructure.Localization;

/// <summary>
/// Diccionarios nativos embebidos (es/en) más sobrescrituras editables en
/// %AppData%\QTranslateNext\locales\. Cambia de idioma en caliente sin reiniciar.
/// </summary>
public sealed class JsonLocalizationService : ILocalizationService
{
    private readonly UserDataPaths _paths;
    private readonly IAppLogger _logger;
    private readonly object _sync = new();
    private readonly Dictionary<string, Dictionary<string, string>> _dictionaries = new(StringComparer.OrdinalIgnoreCase);

    private string _currentLanguage = EmbeddedLocaleCatalog.Spanish;

    public JsonLocalizationService(
        UserDataPaths paths,
        ISettingsService? settings = null,
        IAppLogger? logger = null)
    {
        _paths = paths;
        _logger = logger ?? AppLog.Current;

        foreach (var native in EmbeddedLocaleCatalog.NativeLanguages)
        {
            _dictionaries[native] = new Dictionary<string, string>(
                EmbeddedLocaleCatalog.Load(native), StringComparer.Ordinal);
        }

        Reload();

        var configured = settings?.Current.Ui.UiLanguage;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            _currentLanguage = FindAvailable(configured) ?? _currentLanguage;
        }
        else
        {
            _currentLanguage = string.Equals(
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
                EmbeddedLocaleCatalog.Spanish,
                StringComparison.OrdinalIgnoreCase)
                ? EmbeddedLocaleCatalog.Spanish
                : EmbeddedLocaleCatalog.English;
        }

        _logger.Info($"localization language={_currentLanguage} initial=true");
    }

    public string CurrentLanguage
    {
        get
        {
            lock (_sync)
            {
                return _currentLanguage;
            }
        }
    }

    public IReadOnlyList<string> AvailableLanguages
    {
        get
        {
            lock (_sync)
            {
                return _dictionaries.Keys
                    .OrderBy(key => key == EmbeddedLocaleCatalog.Spanish ? 0 : key == EmbeddedLocaleCatalog.English ? 1 : 2)
                    .ThenBy(key => key, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }
    }

    public string LocalesDirectory => _paths.LocalesDirectory;

    public string Get(string key, params object[] args)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        string? value;
        lock (_sync)
        {
            if (!_dictionaries.TryGetValue(_currentLanguage, out var current) ||
                !current.TryGetValue(key, out value))
            {
                _dictionaries.TryGetValue(EmbeddedLocaleCatalog.English, out var english);
                value = english is not null && english.TryGetValue(key, out var englishValue)
                    ? englishValue
                    : null;
            }

            if (value is null &&
                _dictionaries.TryGetValue(EmbeddedLocaleCatalog.Spanish, out var spanish) &&
                spanish.TryGetValue(key, out var spanishValue))
            {
                value = spanishValue;
            }
        }

        value ??= key;
        return args.Length == 0 ? value : string.Format(CultureInfo.CurrentCulture, value, args);
    }

    public void SetLanguage(string languageCode)
    {
        lock (_sync)
        {
            var matched = FindAvailable(languageCode);
            if (matched is null || string.Equals(matched, _currentLanguage, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _currentLanguage = matched;
        }

        _logger.Info($"localization language={languageCode}");
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Reload();
        LanguageChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task<string> EnsureEditableFileAsync(
        string languageCode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = OverridePath(languageCode);
        if (File.Exists(file))
        {
            return Task.FromResult(file);
        }

        var name = EmbeddedLocaleCatalog.SafeFileName(languageCode);
        if (!_dictionaries.ContainsKey(name))
        {
            throw new FileNotFoundException($"No existe un diccionario para el idioma {name}.", file);
        }

        Directory.CreateDirectory(_paths.LocalesDirectory);
        var content = JsonSerializer.Serialize(_dictionaries[name], new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(file, content + "\n");
        _logger.Info($"localization editable file created language={name}");
        Reload();
        return Task.FromResult(file);
    }

    public bool HasCustomOverride(string languageCode)
        => File.Exists(OverridePath(languageCode));

    public bool DeleteOverride(string languageCode)
    {
        var file = OverridePath(languageCode);
        if (!File.Exists(file))
        {
            return false;
        }

        File.Delete(file);
        Reload();
        lock (_sync)
        {
            if (string.Equals(_currentLanguage, EmbeddedLocaleCatalog.SafeFileName(languageCode), StringComparison.OrdinalIgnoreCase) &&
                !_dictionaries.ContainsKey(_currentLanguage))
            {
                _currentLanguage = EmbeddedLocaleCatalog.Spanish;
            }
        }

        _logger.Info($"localization override deleted language={languageCode}");
        LanguageChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public event EventHandler? LanguageChanged;

    private string OverridePath(string languageCode)
        => Path.Combine(_paths.LocalesDirectory, EmbeddedLocaleCatalog.SafeFileName(languageCode) + ".json");

    private string? FindAvailable(string languageCode)
    {
        var safe = EmbeddedLocaleCatalog.SafeFileName(languageCode);
        return _dictionaries.Keys.FirstOrDefault(key =>
            string.Equals(key, safe, StringComparison.OrdinalIgnoreCase));
    }

    private void Reload()
    {
        var overrides = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(_paths.LocalesDirectory);
        foreach (var file in Directory.EnumerateFiles(_paths.LocalesDirectory, "*.json"))
        {
            var code = Path.GetFileNameWithoutExtension(file);
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String)
                    {
                        dictionary[property.Name] = property.Value.GetString()!;
                    }
                }

                overrides[code] = dictionary;
            }
            catch (JsonException ex)
            {
                _logger.Warn($"localization invalid override file={Path.GetFileName(file)}: {ex.Message}");
            }
        }

        lock (_sync)
        {
            foreach (var native in EmbeddedLocaleCatalog.NativeLanguages)
            {
                var merged = new Dictionary<string, string>(
                    EmbeddedLocaleCatalog.Load(native), StringComparer.Ordinal);
                if (overrides.TryGetValue(native, out var custom))
                {
                    foreach (var pair in custom)
                    {
                        merged[pair.Key] = pair.Value;
                    }
                }

                _dictionaries[native] = merged;
            }

            foreach (var pair in overrides)
            {
                if (!EmbeddedLocaleCatalog.NativeLanguages.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
                {
                    _dictionaries[pair.Key] = pair.Value;
                }
            }

            if (!_dictionaries.ContainsKey(_currentLanguage))
            {
                _currentLanguage = EmbeddedLocaleCatalog.Spanish;
            }
        }
    }
}
