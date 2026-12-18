namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// HWND de la ventana externa capturada antes de mostrar QTranslateNext. Se comparte
/// de forma segura entre el hilo de atajos, la captura y el hilo de UI.
/// </summary>
public sealed class TargetWindowState
{
    private IntPtr _current;

    public IntPtr Current => Interlocked.Exchange(ref _current, _current);

    public void Set(IntPtr hwnd) => Interlocked.Exchange(ref _current, hwnd);

    public void Clear() => Set(IntPtr.Zero);
}
