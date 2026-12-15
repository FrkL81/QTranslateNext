using QTranslateNext.Core.Models;

namespace QTranslateNext.App.Services;

/// <summary>Tipos simples para calcular posición sin depender de Avalonia en las pruebas.</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

public readonly record struct ScreenPoint(int X, int Y);

/// <summary>Calcula la esquina superior izquierda dentro del WorkingArea indicado.</summary>
public static class WindowPlacementCalculator
{
    public const int CursorOffset = 16;

    public static ScreenPoint Calculate(
        WindowPlacement placement,
        ScreenRect workingArea,
        double windowWidth,
        double windowHeight,
        ScreenPoint cursor,
        ScreenPoint? lastPosition = null)
    {
        var width = (int)Math.Min(Math.Max(1, windowWidth), Math.Max(1, workingArea.Width));
        var height = (int)Math.Min(Math.Max(1, windowHeight), Math.Max(1, workingArea.Height));

        var maxX = workingArea.Right - width;
        var maxY = workingArea.Bottom - height;

        return placement switch
        {
            WindowPlacement.NearCursor => new ScreenPoint(
                Clamp(cursor.X + CursorOffset, workingArea.X, maxX),
                Clamp(cursor.Y + CursorOffset, workingArea.Y, maxY)),

            WindowPlacement.LastPosition when lastPosition is { } last &&
                Fits(last, workingArea, width, height) => last,

            WindowPlacement.LastPosition => Center(workingArea, width, height),

            _ => Center(workingArea, width, height)
        };
    }

    private static ScreenPoint Center(ScreenRect area, int width, int height)
        => new(
            Clamp(area.X + (area.Width - width) / 2, area.X, area.Right - width),
            Clamp(area.Y + (area.Height - height) / 2, area.Y, area.Bottom - height));

    private static bool Fits(ScreenPoint point, ScreenRect area, int width, int height)
        => point.X >= area.X && point.Y >= area.Y &&
           point.X + width <= area.Right && point.Y + height <= area.Bottom;

    private static int Clamp(int value, int min, int max)
        => max <= min ? min : Math.Clamp(value, min, max);
}
