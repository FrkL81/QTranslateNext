namespace QTranslateNext.Core.Abstractions;

/// <summary>Lectura y escritura de texto en el portapapeles y contador de cambios.</summary>
public interface IClipboardService
{
    Task<string?> ReadTextAsync(CancellationToken cancellationToken = default);

    Task<bool> WriteTextAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>GetClipboardSequenceNumber en Windows; usado para detectar una copia completada.</summary>
    long GetChangeCounter();
}
