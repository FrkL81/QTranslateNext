using System.Runtime.Versioning;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>Adaptador Win32 de <see cref="IForegroundWindowService"/>.</summary>
[SupportedOSPlatform("windows")]
public sealed class Win32ForegroundWindowService : IForegroundWindowService
{
    public IntPtr GetForegroundWindow() => NativeMethods.GetForegroundWindow();

    public bool IsWindowValid(IntPtr hwnd)
        => hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd);

    public bool SetForegroundWindow(IntPtr hwnd)
        => hwnd != IntPtr.Zero && NativeMethods.SetForegroundWindow(hwnd);

    public uint GetWindowProcessId(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return 0;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        return processId;
    }

    public uint CurrentProcessId => (uint)Environment.ProcessId;
}
