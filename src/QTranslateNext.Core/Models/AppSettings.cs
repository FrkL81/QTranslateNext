namespace QTranslateNext.Core.Models;

public enum ThemeMode { Dark, Light, System }

public enum WindowPlacement { NearCursor, LastPosition, Center }

/// <summary>Configuración de idiomas principal y secundario.</summary>
public record LanguageSettings(string Primary, string Secondary);

/// <summary>Proveedor LLM configurado. Sin endpoint ni modelo por defecto (ADR-011).</summary>
public record ProviderSettings(string Name, string Model, string? Endpoint);

/// <summary>Atajos globales y comportamiento de la doble copia.</summary>
public record HotkeySettings(
    string TranslateSelection,
    string ToggleWindow,
    bool DoubleCopyEnabled,
    int DoubleCopyIntervalMs,
    bool RestoreClipboard,
    bool UseClipboardFallback);

/// <summary>Estado geométrico de la ventana.</summary>
public record WindowState(int Width, int Height, int? X, int? Y, bool Maximized);

/// <summary>Preferencias de interfaz y bandeja.</summary>
public record UiSettings(
    ThemeMode Theme,
    bool CloseToTray,
    bool MinimizeToTray,
    bool StartWithSystem,
    bool StartMinimized,
    bool AlwaysOnTop,
    WindowPlacement Placement,
    bool AutoCopyResult,
    WindowState Window);

/// <summary>Retención de historial y caché.</summary>
public record StorageSettings(bool SaveTranslations, int MaxEntries);

/// <summary>Política de errores (spec §15.2).</summary>
public record ErrorSettings(
    bool RetryOnce,
    int InactivityTimeoutSeconds,
    string? FallbackProvider,
    int ChunkFallbackChars);

/// <summary>Configuración completa persistida en settings.json.</summary>
public record AppSettings(
    LanguageSettings Languages,
    ProviderSettings Provider,
    HotkeySettings Hotkeys,
    UiSettings Ui,
    StorageSettings Storage,
    ErrorSettings Errors,
    string CurrentProfile);
