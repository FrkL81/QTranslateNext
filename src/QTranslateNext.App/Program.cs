using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.App;

internal static class Program
{
    private const string MutexName = "QTranslateNext_SingleInstance";
    private const string ActivationEventName = "QTranslateNext_Activate";

    [STAThread]
    [SupportedOSPlatform("windows")]
    public static int Main(string[] args)
    {
        var paths = new UserDataPaths();
        var logger = new FileAppLogger(Path.Combine(paths.Root, "logs"));
        AppLog.Use(logger);
        GlobalExceptionHandlers.Install(logger);
        LogStartup(logger, "Main (hilo inicial)");

        if (Environment.GetEnvironmentVariable("QTN_LOG_SELFTEST") == "1")
        {
            logger.Error(
                "Prueba deliberada del log (QTN_LOG_SELFTEST=1).",
                new InvalidOperationException("Excepción de diagnóstico; no es un fallo de la aplicación."));
        }

        using var mutex = new Mutex(true, MutexName, out var firstInstance);
        if (!firstInstance)
        {
            logger.Info("Segunda instancia: señalando la ventana existente.");
            SignalExistingInstance();
            return 0;
        }

        using var activation = new EventWaitHandle(
            false, EventResetMode.AutoReset, ActivationEventName);
        using var shutdown = new CancellationTokenSource();

        _ = Task.Run(() =>
        {
            try
            {
                while (!shutdown.IsCancellationRequested)
                {
                    if (shutdown.Token.WaitHandle.WaitOne(200))
                    {
                        break;
                    }

                    if (activation.WaitOne(0) && OperatingSystem.IsWindows())
                    {
                        App.RequestActivation();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Salida normal: el hilo de activación termina sin ObjectDisposedException.
            }
        });

        logger.Info("Inicialización asíncrona iniciada.");
        UserDataInitializer.EnsureInitializedAsync(paths).GetAwaiter().GetResult();
        var settings = JsonSettingsService.CreateAsync(paths).GetAwaiter().GetResult();
        LogStartup(logger, "Inicialización completada en el hilo STA original (antes de DI/Avalonia)");

        App.Services = DependencyInjection.Build(paths, settings, logger);
        logger.Info("DI construida; iniciando StartWithClassicDesktopLifetime. " + ThreadInfo.Current());
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            shutdown.Cancel();
            App.Cleanup();
            logger.Info("Salida: hotkeys y bandeja detenidos.");
        }
    }

    private static void LogStartup(IAppLogger logger, string phase)
    {
        var version = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(Program).Assembly.GetName().Version?.ToString()
            ?? "desconocida";

        logger.Info(
            $"arranque phase={phase} version={version} os={RuntimeInformation.OSDescription} " +
            ThreadInfo.Current());
    }

    [SupportedOSPlatform("windows")]
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    [SupportedOSPlatform("windows")]
    private static void SignalExistingInstance()
    {
        try
        {
            using var activation = EventWaitHandle.OpenExisting(ActivationEventName);
            activation.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // La otra instancia está terminando: se abre una ventana nueva.
        }
    }
}
