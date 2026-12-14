using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Platform;
using System.Runtime.Versioning;
using AvaloniaWindowState = Avalonia.Controls.WindowState;

namespace QTranslateNext.App;

[SupportedOSPlatform("windows")]
public partial class App : Application
{
    public static IServiceProvider Services { get; set; } = null!;

    private static event Action? ActivateRequested;

    private TrayIcon? _trayIcon;
    private AppSettings _lastAppliedSettings = null!;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var settings = Services.GetRequiredService<ISettingsService>();
        _lastAppliedSettings = settings.Current;
        ApplyTheme(settings.Current.Ui.Theme);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = Services.GetRequiredService<MainWindow>();
            desktop.MainWindow = window;

            var viewModel = Services.GetRequiredService<MainWindowViewModel>();
            viewModel.OpenSettingsRequested += (_, _) => OpenSettings(window);

            var hotkeys = Services.GetRequiredService<IHotkeyService>();
            hotkeys.Triggered += (_, kind) =>
                Dispatcher.UIThread.Post(() => OnTriggered(kind, window, viewModel));

            if (!hotkeys.Start(settings.Current.Hotkeys))
            {
                viewModel.StatusText = "Atajo ocupado: " + string.Join("; ", hotkeys.RegistrationErrors);
            }

            // La geometría de la ventana también dispara Changed: solo reaccionamos a lo relevante.
            settings.Changed += (_, updated) =>
            {
                if (updated.Ui.Theme != _lastAppliedSettings.Ui.Theme)
                {
                    ApplyTheme(updated.Ui.Theme);
                }

                if (updated.Hotkeys != _lastAppliedSettings.Hotkeys)
                {
                    _ = Task.Run(() => Services.GetRequiredService<IHotkeyService>().Start(updated.Hotkeys));
                }

                if (updated.Ui.StartWithSystem != _lastAppliedSettings.Ui.StartWithSystem)
                {
                    Services.GetRequiredService<WindowsStartupService>()
                        .SetEnabled(updated.Ui.StartWithSystem);
                }

                _lastAppliedSettings = updated;
            };

            SetupTray(window, viewModel, hotkeys);
            Services.GetRequiredService<WindowsStartupService>().SetEnabled(settings.Current.Ui.StartWithSystem);

            if (settings.Current.Ui.StartMinimized)
            {
                window.Hide();
            }

            ActivateRequested += () =>
            {
                window.Show();
                window.Activate();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Lo llama una segunda instancia para activar la ventana existente.</summary>
    public static void RequestActivation()
        => Dispatcher.UIThread.Post(() => ActivateRequested?.Invoke());

    public void ApplyTheme(ThemeMode mode)
    {
        RequestedThemeVariant = mode switch
        {
            ThemeMode.Dark => ThemeVariant.Dark,
            ThemeMode.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default
        };
    }

    private async void OnTriggered(
        TriggerKind kind,
        MainWindow window,
        MainWindowViewModel viewModel)
    {
        if (kind == TriggerKind.ToggleWindow)
        {
            ToggleWindow(window);
            return;
        }

        // La ventana se muestra ANTES de capturar (spec §9.1, objetivo < 150 ms).
        window.Show();
        if (window.WindowState == AvaloniaWindowState.Minimized)
        {
            window.WindowState = AvaloniaWindowState.Normal;
        }

        window.Activate();

        var capture = Services.GetRequiredService<ISelectionCaptureService>();
        var text = await capture.CaptureAsync(kind);

        if (!string.IsNullOrWhiteSpace(text))
        {
            viewModel.SetSourceAndTranslate(text);
        }
        else
        {
            viewModel.SourceText = string.Empty;
            window.FocusSource();
        }
    }

    private void SetupTray(
        MainWindow window,
        MainWindowViewModel viewModel,
        IHotkeyService hotkeys)
    {
        var icon = new WindowIcon(
            AssetLoader.Open(new Uri("avares://QTranslateNext.App/Assets/qtn.ico")));

        _trayIcon = new TrayIcon
        {
            Icon = icon,
            ToolTipText = "QTranslateNext"
        };
        _trayIcon.Clicked += (_, _) => ToggleWindow(window);

        var menu = new NativeMenu();
        AddMenuItem(menu, "Mostrar", () =>
        {
            window.Show();
            window.Activate();
        });
        AddMenuItem(menu, "Traducir portapapeles", async () =>
        {
            var clipboard = Services.GetRequiredService<IClipboardService>();
            var text = await clipboard.ReadTextAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                window.Show();
                window.Activate();
                viewModel.SetSourceAndTranslate(text);
            }
        });

        var paused = false;
        AddMenuItem(menu, "Pausar atajos", () =>
        {
            paused = !paused;
            hotkeys.SetPaused(paused);
        });
        AddMenuItem(menu, "Ajustes", () => OpenSettings(window));
        AddMenuItem(menu, "Salir", () =>
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown());
        _trayIcon.Menu = menu;

        var settings = Services.GetRequiredService<ISettingsService>();
        window.Closing += (_, args) =>
        {
            if (!settings.Current.Ui.CloseToTray)
            {
                return;
            }

            args.Cancel = true;
            window.Hide();
        };
    }

    private void OpenSettings(Window owner)
    {
        var viewModel = Services.GetRequiredService<SettingsViewModel>();
        viewModel.Saved += (_, _) => ApplyTheme(
            Services.GetRequiredService<ISettingsService>().Current.Ui.Theme);
        new SettingsWindow(viewModel).ShowDialog(owner);
    }

    private static void ToggleWindow(Window window)
    {
        if (window.IsVisible)
        {
            window.Hide();
        }
        else
        {
            window.Show();
            window.Activate();
        }
    }

    private static void AddMenuItem(NativeMenu menu, string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }
}
