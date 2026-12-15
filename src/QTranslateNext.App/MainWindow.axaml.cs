using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using AvaloniaWindowState = Avalonia.Controls.WindowState;
using CoreWindowState = QTranslateNext.Core.Models.WindowState;

namespace QTranslateNext.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly ISettingsService _settings;
    private bool _compact;
    private CancellationTokenSource? _saveDebounce;

    public MainWindow(MainWindowViewModel viewModel, ISettingsService settings)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _settings = settings;
        DataContext = viewModel;

        var state = settings.Current.Ui.Window;
        Width = state.Width;
        Height = state.Height;

        if (state.X is { } x && state.Y is { } y)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x, y);
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (state.Maximized)
        {
            WindowState = AvaloniaWindowState.Maximized;
        }

        SizeChanged += (_, _) =>
        {
            UpdateLayoutMode();
            SaveWindowState();
        };
        PositionChanged += (_, _) => SaveWindowState();
        Closing += (_, _) => SaveWindowState(immediate: true);
        KeyDown += OnKeyDown;

        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainWindowViewModel.IsPinned))
            {
                Topmost = _viewModel.IsPinned;
            }
        };
        _viewModel.FocusSourceRequested += (_, _) => FocusSource();

        Topmost = _viewModel.IsPinned;
        UpdateLayoutMode();
    }

    private void UpdateLayoutMode()
    {
        var width = Bounds.Width > 0 ? Bounds.Width : Width;
        var compact = width < 560;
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
        var maximized = WindowState == AvaloniaWindowState.Maximized;
        var state = new CoreWindowState(
            (int)Width,
            (int)Height,
            maximized ? null : Position.X,
            maximized ? null : Position.Y,
            maximized);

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
