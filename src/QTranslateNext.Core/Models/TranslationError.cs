namespace QTranslateNext.Core.Models;

public enum TranslationErrorKind
{
    Network,
    Timeout,
    RateLimit,
    Auth,
    ContextLength,
    InvalidResponse,
    Cancelled,
    Unknown
}

/// <summary>
/// Error uniforme entre proveedores y orquestador (contracts §2.7).
/// Los proveedores traducen sus errores concretos a este tipo.
/// </summary>
public sealed class TranslationException : Exception
{
    public TranslationErrorKind Kind { get; }

    /// <summary>Retardo sugerido por el proveedor en errores 429 (tope ~5 s en la política).</summary>
    public TimeSpan? RetryAfter { get; }

    public TranslationException(
        TranslationErrorKind kind,
        string message,
        Exception? inner = null,
        TimeSpan? retryAfter = null)
        : base(message, inner)
    {
        Kind = kind;
        RetryAfter = retryAfter;
    }
}
