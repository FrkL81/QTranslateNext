namespace QTranslateNext.Core.Models;

public enum ThemeMode { Dark, Light, System }

public enum WindowPlacement { NearCursor, LastPosition, Center }

/// <summary>
/// Configuración de idiomas principal y secundario. Available es opcional para que
/// los settings.json creados por versiones anteriores sigan deserializando sin fallos.
/// </summary>
public record LanguageSettings(
    string Primary,
    string Secondary,
    IReadOnlyList<string>? Available = null)
{
    /// <summary>Idiomas seleccionables, siempre con Primary y Secondary incluidos.</summary>
    public IReadOnlyList<string> GetAvailableLanguages()
        => Normalize(Available is null or { Count: 0 }
            ? [Primary, Secondary, .. Defaults.DefaultLanguages]
            : [.. Available, Primary, Secondary]);

    /// <summary>Normaliza códigos BCP 47 escritos por el usuario o persistidos.</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string?> codes)
    {
        var result = new List<string>();
        foreach (var code in codes)
        {
            var value = code?.Trim();
            if (string.IsNullOrWhiteSpace(value) ||
                string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!result.Any(existing => string.Equals(existing, value, StringComparison.OrdinalIgnoreCase)))
            {
                result.Add(value);
            }
        }

        return result.Count > 0 ? result : [.. Defaults.DefaultLanguages];
    }

    /// <summary>Interpreta una lista separada por comas, espacios o saltos de línea.</summary>
    public static IReadOnlyList<string> Parse(string? text)
    {
        var parsed = (text ?? string.Empty).Split(
            [',', ';', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return Normalize(parsed.Where(IsValidCode));
    }

    /// <summary>Validación BCP 47 básica: es-ES, pt-BR, zh-Hans, etc.</summary>
    public static bool IsValidCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var parts = code.Split('-');
        if (parts.Length == 0 || parts[0].Length is < 2 or > 3 ||
            !parts[0].All(char.IsLetter))
        {
            return false;
        }

        return parts.Skip(1).All(part =>
            part.Length is >= 1 and <= 8 && part.All(char.IsLetterOrDigit));
    }
}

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
