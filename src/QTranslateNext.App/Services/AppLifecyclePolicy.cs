using QTranslateNext.Core.Models;
using AvaloniaWindowState = Avalonia.Controls.WindowState;

namespace QTranslateNext.App.Services;

/// <summary>Decisión de arranque de la ventana principal (sin depender de GUI).</summary>
public enum StartupWindowMode
{
    MinimizedToTray,
    Normal
}

/// <summary>
/// Plan puro calculado una sola vez a partir de los ajustes. La aplicación lo
/// ejecuta contra el lifetime de Avalonia; las pruebas lo inspeccionan sin crear
/// ventanas ni iniciar el bucle de UI.
/// </summary>
public readonly record struct StartupWindowPlan(
    StartupWindowMode Mode,
    bool AssignMainWindow,
    bool ShowWindow,
    bool UseExplicitShutdown,
    string LogMessage)
{
    public static StartupWindowPlan For(UiSettings ui)
        => ui.StartMinimized
            ? new StartupWindowPlan(
                StartupWindowMode.MinimizedToTray,
                AssignMainWindow: false,
                ShowWindow: false,
                UseExplicitShutdown: true,
                "startup mode=minimized-to-tray")
            : new StartupWindowPlan(
                StartupWindowMode.Normal,
                AssignMainWindow: true,
                ShowWindow: false,
                UseExplicitShutdown: true,
                "startup mode=normal");
}

/// <summary>
/// Aplica el plan de arranque y la decisión de cierre mediante delegados, de modo
/// que se pueda verificar la asignación, el Show y el Shutdown sin GUI real.
/// </summary>
public sealed class AppLifecyclePolicy
{
    private readonly Action<string> _info;

    public AppLifecyclePolicy(Action<string> info)
        => _info = info ?? throw new ArgumentNullException(nameof(info));

    public void ApplyStartup(StartupWindowPlan plan, Action assignMainWindow, Action showWindow)
    {
        ArgumentNullException.ThrowIfNull(assignMainWindow);
        ArgumentNullException.ThrowIfNull(showWindow);

        _info(plan.LogMessage);
        if (plan.AssignMainWindow)
        {
            assignMainWindow();
        }

        if (plan.ShowWindow)
        {
            showWindow();
        }
    }

    /// <summary>
    /// Devuelve <c>true</c> cuando el cierre debe cancelarse para ocultar la
    /// ventana en la bandeja; con <c>CloseToTray = false</c> termina la aplicación.
    /// </summary>
    public bool HandleWindowClosing(UiSettings ui, Action shutdown, Action hideToTray)
    {
        ArgumentNullException.ThrowIfNull(shutdown);
        ArgumentNullException.ThrowIfNull(hideToTray);

        if (!ui.CloseToTray)
        {
            shutdown();
            return false;
        }

        hideToTray();
        return true;
    }
}

/// <summary>Reglas puras de persistencia y restauración del estado de la ventana.</summary>
public static class WindowStateGuard
{
    /// <summary>Una ventana oculta o minimizada no debe sobrescribir la geometría guardada.</summary>
    public static bool CanSave(bool isVisible, AvaloniaWindowState state)
        => isVisible && state != AvaloniaWindowState.Minimized;

    /// <summary>
    /// Un estado Maximized heredado del settings.json no debe imponerse en la
    /// primera apertura explícita tras un arranque minimizado.
    /// </summary>
    public static AvaloniaWindowState StateForShow(
        AvaloniaWindowState current,
        bool maximizedThisSession)
        => current == AvaloniaWindowState.Maximized && !maximizedThisSession
            ? AvaloniaWindowState.Normal
            : current;
}
