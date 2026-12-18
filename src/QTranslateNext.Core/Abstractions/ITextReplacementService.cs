namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Reemplaza la selección de la aplicación de origen por un texto ya traducido.
/// La implementación vive en Infrastructure; Core solo conoce el contrato.
/// </summary>
public interface ITextReplacementService
{
    /// <summary>Hay una ventana externa válida capturada como destino.</summary>
    bool CanReplace { get; }

    /// <summary>Olvida la ventana de origen capturada.</summary>
    void ClearTarget();

    /// <summary>
    /// Pega <paramref name="text"/> en la ventana de origen. Devuelve <c>true</c>
    /// solo si se envió el pegado tras recuperar el foco de forma verificada.
    /// </summary>
    Task<bool> ReplaceAsync(
        string text,
        Action? hideTranslatorWindow = null,
        CancellationToken cancellationToken = default);
}
