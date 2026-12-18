namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Consultas y cambio de foco de ventanas Win32. Se abstrae para probar el
/// reemplazo sin P/Invoke ni ventanas reales.
/// </summary>
public interface IForegroundWindowService
{
    IntPtr GetForegroundWindow();

    bool IsWindowValid(IntPtr hwnd);

    bool SetForegroundWindow(IntPtr hwnd);

    uint GetWindowProcessId(IntPtr hwnd);

    uint CurrentProcessId { get; }
}

/// <summary>Implementación inerte para coordinadores que no capturan destino.</summary>
internal sealed class NoOpForegroundWindowService : IForegroundWindowService
{
    public IntPtr GetForegroundWindow() => IntPtr.Zero;

    public bool IsWindowValid(IntPtr hwnd) => false;

    public bool SetForegroundWindow(IntPtr hwnd) => false;

    public uint GetWindowProcessId(IntPtr hwnd) => 0;

    public uint CurrentProcessId => 0;
}
