using System.Text.Json;

namespace QTranslateNext.Infrastructure.Localization;

/// <summary>Acceso a los diccionarios nativos incrustados y normalización de nombres de archivo.</summary>
public static class EmbeddedLocaleCatalog
{
    public const string Spanish = "es";
    public const string English = "en";
    public static readonly IReadOnlyList<string> NativeLanguages = [Spanish, English];

    public static IReadOnlyDictionary<string, string> Load(string languageCode)
    {
        var name = SafeFileName(languageCode.ToLowerInvariant());
        var resource = $"Locales.{name}.json";
        using var stream = typeof(EmbeddedLocaleCatalog).Assembly.GetManifestResourceStream(resource)
            ?? throw new FileNotFoundException($"No existe el recurso embebido {resource}.");
        using var document = JsonDocument.Parse(stream);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                result[property.Name] = property.Value.GetString()!;
            }
        }

        return result;
    }

    public static string SafeFileName(string languageCode)
    {
        var trimmed = (languageCode ?? string.Empty).Trim();
        var sanitized = new string(trimmed
            .Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_')
            .ToArray());
        if (sanitized.Length == 0)
        {
            throw new ArgumentException("El código de idioma no puede estar vacío.", nameof(languageCode));
        }

        return sanitized.Length > 40 ? sanitized[..40] : sanitized;
    }
}
