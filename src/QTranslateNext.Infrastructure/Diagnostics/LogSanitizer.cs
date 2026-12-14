using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace QTranslateNext.Infrastructure.Diagnostics;

/// <summary>
/// Convierte datos sensibles en metadatos seguros para el log: longitudes y hashes,
/// nunca el texto traducido ni las claves (spec §4.6).
/// </summary>
public static class LogSanitizer
{
    /// <summary>Devuelve <c>len=N sha256=...</c> (hash truncado) para un fragmento de texto.</summary>
    public static string DescribeText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "len=0 sha256=empty";
        }

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        var shortHash = hash.Length > 16 ? hash[..16] : hash;

        return string.Create(CultureInfo.InvariantCulture,
            $"len={text.Length} sha256={shortHash.ToLowerInvariant()}");
    }

    /// <summary>Quita consulta y fragmento para no registrar claves pasadas por URL.</summary>
    public static string SafeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        var query = url.IndexOfAny(['?', '#']);
        return query >= 0 ? url[..query] : url;
    }

    /// <summary>Evita que un mensaje de several líneas rompa el formato de una línea de log.</summary>
    public static string SingleLine(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        return message
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace('\t', ' ');
    }
}
