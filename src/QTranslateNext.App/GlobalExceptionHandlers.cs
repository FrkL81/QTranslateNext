using Avalonia.Threading;
using QTranslateNext.App.Services;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.App;

/// <summary>
/// Manejadores globales. AppDomain y TaskScheduler se instalan antes de Avalonia;
/// el manejador del Dispatcher debe instalarse después de UsePlatformDetect para
/// no crear Dispatcher.UIThread con una plataforma todavía no inicializada.
/// Ningún fallo debe cerrar la aplicación en silencio (spec §4.6).
/// </summary>
internal static class GlobalExceptionHandlers
{
    private static readonly object Sync = new();
    private static IAppLogger? _logger;
    private static Action<string>? _statusReporter;
    private static bool _installed;
    private static bool _dispatcherInstalled;

    public static void Install(IAppLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        lock (Sync)
        {
            _logger = logger;
            if (_installed)
            {
                return;
            }

            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            _installed = true;
        }

        logger.Info("Manejadores globales (AppDomain/TaskScheduler) instalados.");
    }

    /// <summary>
    /// Se llama desde OnFrameworkInitializationCompleted, cuando Avalonia ya tiene
    /// plataforma asignada. Acceder a Dispatcher.UIThread antes provocaba que
    /// Dispatcher.MainLoop lanzara PlatformNotSupportedException al arrancar.
    /// </summary>
    public static void InstallDispatcherHandler()
    {
        lock (Sync)
        {
            if (_dispatcherInstalled)
            {
                return;
            }

            Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;
            _dispatcherInstalled = true;
        }

        (_logger ?? AppLog.Current).Info("Manejador Dispatcher.UIThread instalado tras inicializar Avalonia.");
    }

    /// <summary>
    /// Permite mostrar el error en la barra de estado cuando ya existe UI.
    /// Los manejadores de AppDomain/TaskScheduler llegan desde hilos cualquiera:
    /// el reporter se publica siempre en el dispatcher de Avalonia.
    /// </summary>
    public static void SetStatusReporter(Action<string> reporter)
    {
        ArgumentNullException.ThrowIfNull(reporter);
        lock (Sync)
        {
            _statusReporter = message => UiThread.Post(() => reporter(message));
        }
    }

    /// <summary>Registro directo para pruebas y para fallos detectados en hilos secundarios.</summary>
    public static void Record(string origin, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        IAppLogger? logger;
        Action<string>? reporter;
        lock (Sync)
        {
            logger = _logger;
            reporter = _statusReporter;
        }

        var text = $"Excepción no controlada ({origin}) en {ThreadInfo.Current()}";
        (logger ?? AppLog.Current).Error(text, exception);
        reporter?.Invoke($"Error interno registrado en el log: {exception.GetType().Name}");
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        var exception = args.ExceptionObject as Exception
            ?? new InvalidOperationException(args.ExceptionObject?.ToString() ?? "Excepción desconocida");
        Record("AppDomain.UnhandledException", exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        Record("TaskScheduler.UnobservedTaskException", args.Exception);
        args.SetObserved();
    }

    private static void OnDispatcherUnhandledException(
        object? sender,
        DispatcherUnhandledExceptionEventArgs args)
    {
        Record("Dispatcher.UIThread.UnhandledException", args.Exception);

        // Se marca como manejada para no cerrar la app por un evento de UI ya aislado.
        args.Handled = true;
    }
}
