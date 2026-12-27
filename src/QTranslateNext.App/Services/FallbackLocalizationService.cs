using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Localization;

namespace QTranslateNext.App.Services;

/// <summary>
/// Localización en memoria para construcciones de pruebas sin carpeta de usuario.
/// La aplicación real siempre inyecta JsonLocalizationService.
/// </summary>
internal sealed class FallbackLocalizationService : ILocalizationService
{
    public static readonly FallbackLocalizationService Instance = new();

    private readonly IReadOnlyDictionary<string, string> _strings = EmbeddedLocaleCatalog.Load("es");

    public string CurrentLanguage => "es";

    public IReadOnlyList<string> AvailableLanguages => ["es", "en"];

    public string LocalesDirectory => Path.Combine(Path.GetTempPath(), "QTranslateNext", "locales");

    public string Get(string key, params object[] args)
    {
        var value = _strings.TryGetValue(key, out var found) ? found : key;
        return args.Length == 0 ? value : string.Format(value, args);
    }

    public void SetLanguage(string languageCode) { }

    public Task ReloadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<string> EnsureEditableFileAsync(string languageCode, CancellationToken cancellationToken = default)
        => Task.FromResult(Path.Combine(LocalesDirectory, languageCode + ".json"));

    public bool HasCustomOverride(string languageCode) => false;

    public bool DeleteOverride(string languageCode) => false;

    public event EventHandler? LanguageChanged
    {
        add { }
        remove { }
    }
}
