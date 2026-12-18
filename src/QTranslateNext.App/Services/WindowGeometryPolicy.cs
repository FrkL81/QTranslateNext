using Avalonia;
using QTranslateNext.Core.Models;
using CoreWindowState = QTranslateNext.Core.Models.WindowState;

namespace QTranslateNext.App.Services;

/// <summary>Qué geometría aplicar al crear la ventana principal.</summary>
public readonly record struct WindowGeometryPlan(
    int Width,
    int Height,
    bool CenterScreen,
    bool RestoreMaximized)
{
    public bool RestorePosition => !CenterScreen;

    public static WindowGeometryPlan For(UiSettings ui, CoreWindowState persisted)
        => ui.RememberWindowSize
            ? new WindowGeometryPlan(
                persisted.Width,
                persisted.Height,
                persisted.X is null || persisted.Y is null,
                persisted.Maximized && !ui.StartMinimized)
            : new WindowGeometryPlan(
                Defaults.WindowWidth,
                Defaults.WindowHeight,
                CenterScreen: true,
                RestoreMaximized: false);
}

/// <summary>Reglas puras de persistencia y posición de la sesión.</summary>
public static class WindowGeometryPolicy
{
    public static WindowGeometryPlan For(UiSettings ui, CoreWindowState persisted)
        => WindowGeometryPlan.For(ui, persisted);

    /// <summary>Con recordar desactivado no se escribe <c>Ui.Window</c> en settings.json.</summary>
    public static CoreWindowState? StateToPersist(bool rememberWindowSize, CoreWindowState state)
        => rememberWindowSize ? state : null;

    /// <summary>
    /// <c>NearCursor/LastPosition</c> usa la posición de la sesión cuando no se
    /// recuerda la geometría entre reinicios; con recordar activado usa la persistida.
    /// </summary>
    public static ScreenPoint? ResolveLastPosition(
        bool rememberWindowSize,
        CoreWindowState persisted,
        ScreenPoint? sessionPosition)
        => rememberWindowSize
            ? persisted.X is { } x && persisted.Y is { } y ? new ScreenPoint(x, y) : null
            : sessionPosition;
}
