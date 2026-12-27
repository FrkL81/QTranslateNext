namespace QTranslateNext.Core.Models;

/// <summary>
/// Valores por defecto de la primera ejecución (spec §11.3).
/// No hay modelo ni endpoint por defecto: ADR-011 y regla 8 de la orden.
/// El endpoint de ejemplo de spec §11.3 ("http://localhost:PUERTO/v1") es un marcador de posición, no un valor real.
/// </summary>
public static class Defaults
{
    public const string ProviderName = "OpenAICompatible";
    public const string DefaultProfile = "Standard";
    public const int WindowWidth = 640;
    public const int WindowHeight = 360;

    public static readonly IReadOnlyList<string> DefaultLanguages =
        ["es", "en", "pt-BR", "fr", "de", "it", "zh-Hans"];

    public static AppSettings CreateAppSettings() => new(
        new LanguageSettings("es", "en", DefaultLanguages, UseLlmDetectionFallback: true),
        new ProviderSettings(ProviderName, string.Empty, null),
        new HotkeySettings("Ctrl+Alt+Q", "Ctrl+Alt+W", true, 500, true, false),
        new UiSettings(
            ThemeMode.Dark, true, true, false, false, false,
            WindowPlacement.NearCursor, false,
            new WindowState(WindowWidth, WindowHeight, null, null, false),
            RememberWindowSize: false),
        new StorageSettings(true, 10000),
        new ErrorSettings(true, 30, null, 8000),
        DefaultProfile,
        SchemaVersion: 3);

    public static IReadOnlyList<TranslationProfile> CreateProfiles() =>
    [
        new TranslationProfile("Standard", "Traducción general", "Standard.md", true),
        new TranslationProfile("Technical", "Documentación técnica", "Technical.md", true),
        new TranslationProfile("Programming", "Código y comentarios", "Programming.md", true),
        new TranslationProfile("Academic", "Textos académicos", "Academic.md", true),
        new TranslationProfile("Informal", "Conversación", "Informal.md", false)
    ];
}
