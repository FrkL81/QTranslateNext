namespace QTranslateNext.Infrastructure.Platform;

/// <summary>Modificadores que pueden retrasar la simulación de una copia.</summary>
public enum CaptureModifier
{
    Control,
    Alt,
    Shift,
    Win
}

/// <summary>Atajo simulado para copiar la selección.</summary>
public enum CopyShortcut
{
    CtrlC,
    CtrlInsert
}

/// <summary>
/// Abstracción mínima para consultar modificadores y simular teclas. Permite probar
/// la captura sin P/Invoke ni teclado real.
/// </summary>
public interface IKeyboardSimulator
{
    bool IsHeld(CaptureModifier modifier);

    void SendShortcut(CopyShortcut shortcut);

    /// <summary>Pega el portapapeles con Ctrl+V usando códigos de escaneo.</summary>
    void SendPaste();
}
