using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using QTranslateNext.App.Services;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Platform;
using AvaloniaWindowState = Avalonia.Controls.WindowState;
using CoreWindowState = QTranslateNext.Core.Models.WindowState;

namespace QTranslateNext.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly ISettingsService _settings;
    private bool _compact;
    private bool _maximizedThisSession;
    private PixelPoint? _sessionLastPosition;
    private CancellationTokenSource? _saveDebounce;

    public MainWindow(MainWindowViewModel viewModel, ISettingsService settings)
    {
        InitializeComponent();
        Icon = AppIcons.CreateWindowIcon();

        _viewModel = viewModel;
        _settings = settings;
        DataContext = viewModel;

        var ui = settings.Current.Ui;
        var plan = WindowGeometryPolicy.For(ui, ui.Window);
        Width = plan.Width;
        Height = plan.Height;

        if (plan.RestorePosition && ui.Window.X is { } x && ui.Window.Y is { } y)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x, y);
            _sessionLastPosition = Position;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        // Con inicio minimizado no se impone el Maximized heredado del settings.json:
        // la primera apertura explícita debe mostrarse con tamaño normal.
        if (plan.RestoreMaximized)
        {
            WindowState = AvaloniaWindowState.Maximized;
            _maximizedThisSession = true;
        }

        SizeChanged += (_, _) =>
        {
            UpdateLayoutMode();
            SaveWindowState();
        };
        LayoutUpdated += (_, _) => UpdateLayoutMode();
        PositionChanged += (_, _) =>
        {
            if (IsVisible && WindowState != AvaloniaWindowState.Minimized)
            {
                _sessionLastPosition = Position;
            }

            SaveWindowState();
        };
        Closing += (_, _) => SaveWindowState(immediate: true);
        KeyDown += OnKeyDown;

        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainWindowViewModel.IsPinned))
            {
                Topmost = _viewModel.IsPinned;
            }
            else if (args.PropertyName == nameof(MainWindowViewModel.IsHistoryVisible))
            {
                UpdateLayoutMode();
            }
        };
        _viewModel.FocusSourceRequested += (_, _) => FocusSource();
        PropertyChanged += (_, args) =>
        {
            if (args.Property.Name != nameof(WindowState))
            {
                return;
            }

            if (WindowState == AvaloniaWindowState.Maximized)
            {
                _maximizedThisSession = true;
            }
            else if (WindowState == AvaloniaWindowState.Minimized &&
                     _settings.Current.Ui.MinimizeToTray)
            {
                Hide();
            }
        };

        Topmost = _viewModel.IsPinned;
        UpdateLayoutMode();
    }

    private void UpdateLayoutMode()
    {
        // Se decide con el ancho realmente disponible para las tarjetas: al abrir
        // el historial (300 px) se apilan aunque la ventana siga midiendo 540 px.
        const double historyWidth = 300;
        var windowWidth = Bounds.Width > 0 ? Bounds.Width : Width;
        var available = ContentGrid.Bounds.Width > 0
            ? ContentGrid.Bounds.Width
            : windowWidth - 20 - (_viewModel.IsHistoryVisible ? historyWidth : 0);
        var compact = available < 470;
        if (compact == _compact)
        {
            return;
        }

        _compact = compact;
        ContentGrid.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "*,*");
        ContentGrid.RowDefinitions = new RowDefinitions(compact ? "Auto,*" : "*");

        Grid.SetColumn(SourcePanel, 0);
        Grid.SetRow(SourcePanel, 0);
        SourcePanel.MaxHeight = compact ? 110 : double.PositiveInfinity;

        Grid.SetColumn(TranslationPanel, compact ? 0 : 1);
        Grid.SetRow(TranslationPanel, compact ? 1 : 0);

        _viewModel.IsCompact = compact;
    }

    /// <summary>Muestra la ventana respetando Placement y devolviendo el estado desde minimizado.</summary>
    [SupportedOSPlatform("windows")]
    public void ShowAtPreferredLocation()
    {
        var state = WindowStateGuard.StateForShow(WindowState, _maximizedThisSession);
        WindowState = state == AvaloniaWindowState.Minimized
            ? AvaloniaWindowState.Normal
            : state;

        var cursor = CursorPosition.Get();
        var screen = Screens.ScreenFromPoint(new PixelPoint(cursor.X, cursor.Y)) ?? Screens.Primary;
        var area = screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
        var ui = _settings.Current.Ui;
        var last = WindowGeometryPolicy.ResolveLastPosition(
            ui.RememberWindowSize,
            ui.Window,
            _sessionLastPosition is { } session
                ? new ScreenPoint(session.X, session.Y)
                : null);

        var position = WindowPlacementCalculator.Calculate(
            ui.Placement,
            new ScreenRect(area.X, area.Y, area.Width, area.Height),
            Bounds.Width > 0 ? Bounds.Width : Width,
            Bounds.Height > 0 ? Bounds.Height : Height,
            new ScreenPoint(cursor.X, cursor.Y),
            last);

        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(position.X, position.Y);
        Show();
    }

    public void FocusSource() => SourceTextBox.Focus();

    private void OnKeyDown(object? sender, KeyEventArgs eventArgs)
    {
        if (eventArgs.Key == Key.Escape)
        {
            if (_viewModel.IsBusy)
            {
                _viewModel.CancelCommand.Execute(null);
            }
            else
            {
                Hide();
            }

            eventArgs.Handled = true;
        }
        else if (eventArgs.Key == Key.L &&
                 eventArgs.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            SourceTextBox.Focus();
            eventArgs.Handled = true;
        }
    }

    private void SaveWindowState(bool immediate = false)
    {
        if (!WindowStateGuard.CanSave(IsVisible, WindowState))
        {
            return;
        }

        var maximized = WindowState == AvaloniaWindowState.Maximized;
        var state = new CoreWindowState(
            (int)Width,
            (int)Height,
            maximized ? null : Position.X,
            maximized ? null : Position.Y,
            maximized);

        if (WindowGeometryPolicy.StateToPersist(_settings.Current.Ui.RememberWindowSize, state) is null)
        {
            // Tamaño/posición solo para esta sesión: no tocar settings.json.
            if (!maximized)
            {
                _sessionLastPosition = new PixelPoint(state.X ?? Position.X, state.Y ?? Position.Y);
            }

            _saveDebounce?.Cancel();
            _saveDebounce?.Dispose();
            _saveDebounce = null;
            return;
        }

        _saveDebounce?.Cancel();
        _saveDebounce?.Dispose();
        _saveDebounce = new CancellationTokenSource();
        var token = _saveDebounce.Token;

        if (immediate)
        {
            SaveNow(state, token);
        }
        else
        {
            _ = SaveAfterDelayAsync(state, token);
        }
    }

    private async Task SaveAfterDelayAsync(CoreWindowState state, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(300, cancellationToken);
            SaveNow(state, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Llegó otro cambio de tamaño: se guardará el estado más reciente.
        }
    }

    private void SaveNow(CoreWindowState state, CancellationToken cancellationToken)
    {
        var current = _settings.Current;
        if (current.Ui.Window == state)
        {
            return;
        }

        _ = _settings.SaveAsync(current with
        {
            Ui = current.Ui with { Window = state }
        }, cancellationToken);
    }
}
