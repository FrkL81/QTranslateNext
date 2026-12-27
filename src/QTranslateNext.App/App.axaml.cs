using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using QTranslateNext.App.Services;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Platform;
using System.Runtime.Versioning;
using AvaloniaWindowState = Avalonia.Controls.WindowState;

namespace QTranslateNext.App;

[SupportedOSPlatform("windows")]
public partial class App : Application
{
    /// <summary>
    /// Variante intermedia: hereda los recursos Fluent de Dark y sustituye las
    /// superficies por la paleta pizarra definida en App.axaml.
    /// </summary>
    public static readonly ThemeVariant SoftThemeVariant = new("Soft", ThemeVariant.Dark);

    public static IServiceProvider Services { get; set; } = null!;

    private static event Action? ActivateRequested;

    private static event Action? CleanupRequested;

    private static int _cleanupInvoked;

    private TrayIcon? _trayIcon;
    private AppSettings _lastAppliedSettings = null!;
    private ILocalizationService _localization = null!;
    private Services.Loc _loc = null!;
    private Action? _refreshTrayMenu;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var log = AppLog.Current;
        log.Info($"OnFrameworkInitializationCompleted {ThreadInfo.Current()}");
        _localization = Services.GetRequiredService<ILocalizationService>();
        _loc = new Services.Loc(_localization);

        // Solo aquí es seguro tocar Dispatcher.UIThread: UsePlatformDetect ya se ejecutó.
        GlobalExceptionHandlers.InstallDispatcherHandler();

        if (!string.Equals(ThreadInfo.Apartment(), "STA", StringComparison.Ordinal))
        {
            const string critical =
                "Error crítico: el hilo de la interfaz no es STA. " +
                "El portapapeles de Avalonia puede congelarse. Reinstala la aplicación.";
            log.Error(critical);
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime failedDesktop)
            {
                var errorWindow = new Window
                {
                    Title = _loc.Get("Status.InitErrorTitle"),
                    Width = 520,
                    Height = 180,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Content = new TextBlock
                    {
                        Text = _loc.Get("Status.InitErrorSta"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(16)
                    }
                };
                failedDesktop.MainWindow = errorWindow;
                errorWindow.Show();
            }

            base.OnFrameworkInitializationCompleted();
            return;
        }

        MainWindowViewModel? errorViewModel = null;
        GlobalExceptionHandlers.SetStatusReporter(message =>
        {
            if (errorViewModel is not null)
            {
                errorViewModel.StatusText = message;
            }
        });

        var settings = Services.GetRequiredService<ISettingsService>();
        _lastAppliedSettings = settings.Current;
        ApplyTheme(settings.Current.Ui.Theme);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var plan = StartupWindowPlan.For(settings.Current.Ui);
            if (plan.UseExplicitShutdown)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            }

            desktop.ShutdownRequested += (_, _) => Cleanup();

            var window = Services.GetRequiredService<MainWindow>();
            new AppLifecyclePolicy(message => log.Info(message)).ApplyStartup(
                plan,
                () => desktop.MainWindow = window,
                () => window.Show());

            var viewModel = Services.GetRequiredService<MainWindowViewModel>();
            errorViewModel = viewModel;
            viewModel.IsPinned = settings.Current.Ui.AlwaysOnTop;
            viewModel.OpenSettingsRequested += (_, _) => OpenSettings(window);
            viewModel.HideWindowRequested += (_, _) => window.Hide();

            var hotkeys = Services.GetRequiredService<IHotkeyService>();
            hotkeys.Triggered += (_, kind) =>
                Dispatcher.UIThread.Post(() => OnTriggered(kind, window, viewModel));

            var hotkeysStarted = hotkeys.Start(settings.Current.Hotkeys);
            log.Info(
                $"hotkeys applied success={hotkeysStarted} translate={settings.Current.Hotkeys.TranslateSelection} " +
                $"toggle={settings.Current.Hotkeys.ToggleWindow} errors=[{string.Join(" | ", hotkeys.RegistrationErrors)}]");
            if (!hotkeysStarted)
            {
                viewModel.StatusText = _loc.Get("Status.HotkeyBusy", string.Join("; ", hotkeys.RegistrationErrors));
            }

            // La geometría de la ventana también dispara Changed: solo reaccionamos a lo relevante.
            settings.Changed += (_, updated) => UiThread.Post(() =>
            {
                if (updated.Ui.Theme != _lastAppliedSettings.Ui.Theme)
                {
                    ApplyTheme(updated.Ui.Theme);
                }

                if (updated.Hotkeys != _lastAppliedSettings.Hotkeys)
                {
                    _ = Task.Run(() =>
                    {
                        var started = hotkeys.Start(updated.Hotkeys);
                        var errors = hotkeys.RegistrationErrors;
                        Dispatcher.UIThread.Post(() =>
                        {
                            viewModel.StatusText = started
                                ? _loc.Get("Status.HotkeysUpdated")
                                : _loc.Get("Status.HotkeyBusy", string.Join("; ", errors));
                        });
                    });
                }

                if (updated.Ui.StartWithSystem != _lastAppliedSettings.Ui.StartWithSystem)
                {
                    Services.GetRequiredService<WindowsStartupService>()
                        .SetEnabled(updated.Ui.StartWithSystem);
                }

                if (updated.Ui.AlwaysOnTop != _lastAppliedSettings.Ui.AlwaysOnTop)
                {
                    viewModel.IsPinned = updated.Ui.AlwaysOnTop;
                }

                _lastAppliedSettings = updated;
            });

            SetupTray(desktop, window, viewModel, hotkeys);
            Services.GetRequiredService<WindowsStartupService>().SetEnabled(settings.Current.Ui.StartWithSystem);

            ActivateRequested += () =>
            {
                window.ShowAtPreferredLocation();
                window.Activate();
            };

            CleanupRequested += () =>
            {
                hotkeys.Stop();
                _trayIcon?.Dispose();
                _trayIcon = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Lo llama una segunda instancia para activar la ventana existente.</summary>
    public static void RequestActivation()
        => Dispatcher.UIThread.Post(() => ActivateRequested?.Invoke());

    /// <summary>Detiene atajos y bandeja una sola vez, tanto en ShutdownRequested como al salir de Main.</summary>
    public static void Cleanup()
    {
        if (Interlocked.Exchange(ref _cleanupInvoked, 1) == 0)
        {
            CleanupRequested?.Invoke();
        }

        CleanupRequested = null;
        ActivateRequested = null;
    }

    public void ApplyTheme(ThemeMode mode)
    {
        RequestedThemeVariant = mode switch
        {
            ThemeMode.Dark => ThemeVariant.Dark,
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.Soft => SoftThemeVariant,
            _ => ThemeVariant.Default
        };
        AppLog.Current.Info($"theme applied mode={mode} variant={RequestedThemeVariant}");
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

        try
        {
            var coordinator = Services.GetRequiredService<TriggerCoordinator>();
            var result = await coordinator.HandleAsync(kind, new AvaloniaTriggerWindow(window));

            if (result.HasText)
            {
                await viewModel.SetSourceAndTranslate(result.Text!);
            }
            else
            {
                viewModel.SourceText = string.Empty;
                viewModel.StatusText = _loc.Get("Status.NoSelection");
            }
        }
        catch (Exception exception)
        {
            GlobalExceptionHandlers.Record("OnTriggered", exception);
        }
    }

    /// <summary>Adapta MainWindow a la interfaz usada por TriggerCoordinator.</summary>
    private sealed class AvaloniaTriggerWindow : ITriggerWindow
    {
        private readonly MainWindow _window;

        public AvaloniaTriggerWindow(MainWindow window) => _window = window;

        public void RestoreFromMinimized()
        {
            if (_window.WindowState == AvaloniaWindowState.Minimized)
            {
                _window.WindowState = AvaloniaWindowState.Normal;
            }
        }

        public void Show() => _window.ShowAtPreferredLocation();

        public void Activate() => _window.Activate();

        public void FocusSource() => _window.FocusSource();
    }

    private void SetupTray(
        IClassicDesktopStyleApplicationLifetime desktop,
        MainWindow window,
        MainWindowViewModel viewModel,
        IHotkeyService hotkeys)
    {
        var icon = AppIcons.CreateWindowIcon();
        AppLog.Current.Info($"official icon loaded uri={AppIcons.IcoUri}");

        _trayIcon = new TrayIcon
        {
            Icon = icon,
            ToolTipText = _loc.Get("Tray.ToolTip")
        };
        _trayIcon.Clicked += (_, _) => ToggleWindow(window);

        var menu = new NativeMenu();
        var showItem = AddMenuItem(menu, "Tray.Show", () =>
        {
            window.ShowAtPreferredLocation();
            window.Activate();
        });
        var translateClipboardItem = AddMenuItem(menu, "Tray.TranslateClipboard", async () =>
        {
            var clipboard = Services.GetRequiredService<IClipboardService>();
            var text = await clipboard.ReadTextAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                // El portapapeles no captura una selección de ventana externa.
                Services.GetRequiredService<ITextReplacementService>().ClearTarget();
                window.ShowAtPreferredLocation();
                window.Activate();
                await viewModel.SetSourceAndTranslate(text);
            }
        });

        var paused = false;
        NativeMenuItem? pauseItem = null;
        pauseItem = AddMenuItem(menu, "Tray.PauseHotkeys", () =>
        {
            paused = !paused;
            hotkeys.SetPaused(paused);
            if (pauseItem is not null)
            {
                pauseItem.Header = _loc.Get(paused ? "Tray.ResumeHotkeys" : "Tray.PauseHotkeys");
            }
        });
        var settingsItem = AddMenuItem(menu, "Tray.Settings", () => OpenSettings(window));
        var exitItem = AddMenuItem(menu, "Tray.Exit", () => desktop.Shutdown());
        _trayIcon.Menu = menu;

        _refreshTrayMenu = () =>
        {
            _trayIcon.ToolTipText = _loc.Get("Tray.ToolTip");
            showItem.Header = _loc.Get("Tray.Show");
            translateClipboardItem.Header = _loc.Get("Tray.TranslateClipboard");
            pauseItem.Header = _loc.Get(paused ? "Tray.ResumeHotkeys" : "Tray.PauseHotkeys");
            settingsItem.Header = _loc.Get("Tray.Settings");
            exitItem.Header = _loc.Get("Tray.Exit");
        };
        _localization.LanguageChanged += (_, _) => UiThread.Post(() => _refreshTrayMenu?.Invoke());

        var settings = Services.GetRequiredService<ISettingsService>();
        var lifecycle = new AppLifecyclePolicy(message => AppLog.Current.Info(message));
        window.Closing += (_, args) =>
            args.Cancel = lifecycle.HandleWindowClosing(
                settings.Current.Ui,
                () => desktop.Shutdown(),
                () => window.Hide());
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
        else if (window is MainWindow mainWindow)
        {
            mainWindow.ShowAtPreferredLocation();
            window.Activate();
        }
        else
        {
            window.Show();
            window.Activate();
        }
    }

    private NativeMenuItem AddMenuItem(NativeMenu menu, string labelKey, Action action)
    {
        var item = new NativeMenuItem(_loc.Get(labelKey));
        item.Click += (_, _) => action();
        menu.Items.Add(item);
        return item;
    }
}
