using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>Posición física del cursor para WindowPlacement.NearCursor.</summary>
[SupportedOSPlatform("windows")]
public static class CursorPosition
{
    public static (int X, int Y) Get()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (0, 0);
        }

        return GetCursorPos(out var point) ? (point.X, point.Y) : (0, 0);
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }
}
