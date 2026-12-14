using System.Security.Cryptography;
using System.Text;

namespace QTranslateNext.Core;

/// <summary>
/// Clave de caché = SHA-256 (hex minúsculas) de los campos de la solicitud exacta,
/// codificados en UTF-8 y separados por '\u001F' (contracts §2.5, ADR-005).
/// Solo el texto normaliza CRLF → LF; no se cambia a minúsculas ni se recorta.
/// </summary>
public static class CacheKeys
{
    private const char Separator = '\u001F';

    public static string Compute(
        string text,
        string sourceLang,
        string targetLang,
        string provider,
        string model,
        string finalSystemPrompt)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(sourceLang);
        ArgumentNullException.ThrowIfNull(targetLang);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(finalSystemPrompt);

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);

        var payload = string.Join(Separator,
            normalized, sourceLang, targetLang, provider, model, finalSystemPrompt);

        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }
}
