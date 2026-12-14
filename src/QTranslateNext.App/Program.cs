using System.Runtime.Versioning;
using Avalonia;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.App;

internal static class Program
{
    private const string MutexName = "QTranslateNext_SingleInstance";
    private const string ActivationEventName = "QTranslateNext_Activate";

    [STAThread]
    [SupportedOSPlatform("windows")]
    public static async Task<int> Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out var firstInstance);
        if (!firstInstance)
        {
            SignalExistingInstance();
            return 0;
        }

        using var activation = new EventWaitHandle(
            false, EventResetMode.AutoReset, ActivationEventName);

        _ = Task.Run(() =>
        {
            while (true)
            {
                activation.WaitOne();
                if (OperatingSystem.IsWindows())
                {
                    App.RequestActivation();
                }
            }
        });

        var paths = new UserDataPaths();
        await UserDataInitializer.EnsureInitializedAsync(paths);
        var settings = await JsonSettingsService.CreateAsync(paths);
        App.Services = DependencyInjection.Build(paths, settings);

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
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
