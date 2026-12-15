using Avalonia;
using Avalonia.Threading;

namespace QTranslateNext.App.Services;

/// <summary>
/// Publica una acción en el dispatcher de UI cuando Avalonia está arrancado.
/// Sin aplicación (pruebas unitarias) la ejecuta directamente para no crear
/// Dispatcher.UIThread antes de UsePlatformDetect.
/// </summary>
internal static class UiThread
{
    public static void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        Dispatcher.UIThread.Post(action);
    }
}
