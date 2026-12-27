namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Diccionarios de interfaz embebidos (es/en) y sobrescrituras editables en
/// %AppData%\QTranslateNext\locales\. Dispara LanguageChanged para refresco en caliente.
/// </summary>
public interface ILocalizationService
{
    string CurrentLanguage { get; }

    /// <summary>es, en y cualquier otro *.json presente en la carpeta locales.</summary>
    IReadOnlyList<string> AvailableLanguages { get; }

    string LocalesDirectory { get; }

    /// <summary>Devuelve el texto de la clave; si falta, prueba en, luego es y al final la clave.</summary>
    string Get(string key, params object[] args);

    void SetLanguage(string languageCode);

    Task ReloadAsync(CancellationToken cancellationToken = default);

    /// <summary>Ruta editable del idioma; copia el recurso nativo si aún no existe.</summary>
    Task<string> EnsureEditableFileAsync(string languageCode, CancellationToken cancellationToken = default);

    bool HasCustomOverride(string languageCode);

    bool DeleteOverride(string languageCode);

    event EventHandler? LanguageChanged;
}
