using System.Runtime.Versioning;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.App;

internal static class Program
{
    [STAThread]
    [SupportedOSPlatform("windows")]
    public static async Task<int> Main(string[] args)
    {
        var paths = new UserDataPaths();
        await UserDataInitializer.EnsureInitializedAsync(paths);
        var settings = await JsonSettingsService.CreateAsync(paths);
        App.Services = DependencyInjection.Build(paths, settings);

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
