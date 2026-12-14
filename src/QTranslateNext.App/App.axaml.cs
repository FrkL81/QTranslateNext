using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using QTranslateNext.App.Platform;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.App;

public partial class App : Application
{
    public static IServiceProvider Services { get; set; } = null!;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        ApplyTheme(Services.GetRequiredService<ISettingsService>().Current.Ui.Theme);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = Services.GetRequiredService<MainWindow>();
            desktop.MainWindow = window;
            Services.GetRequiredService<AvaloniaClipboardService>().Bind(window);

            var viewModel = Services.GetRequiredService<MainWindowViewModel>();
            viewModel.OpenSettingsRequested += (_, _) => OpenSettings(window);
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void ApplyTheme(ThemeMode mode)
    {
        RequestedThemeVariant = mode switch
        {
            ThemeMode.Dark => ThemeVariant.Dark,
            ThemeMode.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default
        };
    }

    private void OpenSettings(Window owner)
    {
        var viewModel = Services.GetRequiredService<SettingsViewModel>();
        viewModel.Saved += (_, _) => ApplyTheme(
            Services.GetRequiredService<ISettingsService>().Current.Ui.Theme);
        var settingsWindow = new SettingsWindow(viewModel);
        settingsWindow.ShowDialog(owner);
    }
}
