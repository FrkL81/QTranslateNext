namespace QTranslateNext.Infrastructure.Storage;

/// <summary>
/// Ubicación de los datos de usuario: %AppData%\QTranslateNext\ (spec §11.1).
/// QTN_DATA_DIR permite redirigir la carpeta en pruebas y uso avanzado.
/// </summary>
public sealed class UserDataPaths
{
    public const string DataDirectoryName = "QTranslateNext";

    public UserDataPaths(string? root = null)
    {
        var environmentOverride = Environment.GetEnvironmentVariable("QTN_DATA_DIR");
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        Root = root ?? environmentOverride ??
            (string.IsNullOrWhiteSpace(appData) ? Path.Combine(Path.GetTempPath(), DataDirectoryName) : Path.Combine(appData, DataDirectoryName));
    }

    public string Root { get; }

    public string SettingsPath => Path.Combine(Root, "settings.json");

    public string ProfilesPath => Path.Combine(Root, "profiles.json");

    public string TerminologyPath => Path.Combine(Root, "terminology.json");

    public string PromptsDirectory => Path.Combine(Root, "prompts");

    public string LocalesDirectory => Path.Combine(Root, "locales");

    public string DatabasePath => Path.Combine(Root, "qtranslate.db");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(PromptsDirectory);
        Directory.CreateDirectory(LocalesDirectory);
    }
}
