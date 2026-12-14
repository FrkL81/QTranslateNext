namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Obtiene el texto que el usuario quiere traducir según el disparador.
/// Devuelve null si no se capturó nada (la UI abre la ventana vacía).
/// </summary>
public interface ISelectionCaptureService
{
    Task<string?> CaptureAsync(TriggerKind kind, CancellationToken cancellationToken = default);
}
