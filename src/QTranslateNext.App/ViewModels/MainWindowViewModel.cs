using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.App.ViewModels;

/// <summary>Estado y comandos de la ventana principal.</summary>
public partial class MainWindowViewModel : ObservableObject
{
    private readonly ITranslationOrchestrator _orchestrator;
    private readonly ISettingsService _settings;
    private readonly IClipboardService _clipboard;
    private CancellationTokenSource? _cancellation;

    public MainWindowViewModel(
        ITranslationOrchestrator orchestrator,
        ISettingsService settings,
        IClipboardService clipboard,
        HistoryViewModel history)
    {
        _orchestrator = orchestrator;
        _settings = settings;
        _clipboard = clipboard;
        History = history;
        history.EntrySelected += (_, result) => ShowHistoryResult(result);

        SourceLanguage = "auto";
        TargetLanguage = settings.Current.Languages.Secondary;
        SelectedProfile = settings.Current.CurrentProfile;
        RefreshProviderIndicator();
        settings.Changed += (_, _) =>
        {
            TargetLanguage = settings.Current.Languages.Secondary;
            SelectedProfile = settings.Current.CurrentProfile;
            RefreshProviderIndicator();
        };
    }

    [ObservableProperty] private string sourceText = string.Empty;
    [ObservableProperty] private string translatedText = string.Empty;
    [ObservableProperty] private string sourceLanguage = "auto";
    [ObservableProperty] private string targetLanguage = "en";
    [ObservableProperty] private string selectedProfile = "Standard";
    [ObservableProperty] private string statusText = "Listo";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isFromCache;
    [ObservableProperty] private bool hasError;
    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private bool isPinned;
    [ObservableProperty] private bool isSourceVisible = true;
    [ObservableProperty] private bool isCompact;
    [ObservableProperty] private bool isHistoryVisible;

    public HistoryViewModel History { get; }

    public IReadOnlyList<string> LanguageOptions { get; } =
        ["auto", "es", "en", "pt-BR", "fr", "de", "it", "zh-Hans"];

    public IReadOnlyList<string> Profiles { get; } =
        ["Standard", "Technical", "Programming", "Academic", "Informal"];

    public string ProviderIndicator { get; private set; } = string.Empty;

    /// <summary>La ventana abre este evento cuando el usuario pulsa Ajustes.</summary>
    public event EventHandler? OpenSettingsRequested;

    [RelayCommand]
    private async Task TranslateAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(SourceText))
        {
            return;
        }

        IsBusy = true;
        HasError = false;
        ErrorMessage = string.Empty;
        TranslatedText = string.Empty;
        IsFromCache = false;
        StatusText = "Traduciendo…";

        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();
        var progress = new BufferedProgress(text => TranslatedText = text);

        try
        {
            var request = new TranslationRequest(
                SourceText, SourceLanguage, TargetLanguage, SelectedProfile);

            var result = await _orchestrator.TranslateAsync(request, progress, _cancellation.Token);

            progress.Flush(result.TranslatedText);
            TranslatedText = result.TranslatedText;
            IsFromCache = result.FromCache;
            StatusText = result.FromCache ? "Desde caché" : "Completado";
            RefreshProviderIndicator();
            if (IsHistoryVisible)
            {
                _ = History.RefreshAsync();
            }

            if (_settings.Current.Ui.AutoCopyResult)
            {
                await _clipboard.WriteTextAsync(result.TranslatedText, _cancellation.Token);
            }
        }
        catch (OperationCanceledException)
        {
            progress.Flush();
            TranslatedText = string.Empty;
            StatusText = "Cancelado";
        }
        catch (TranslationException ex)
        {
            progress.Flush();
            TranslatedText = string.Empty;
            HasError = true;
            ErrorMessage = DescribeError(ex);
            StatusText = "Error";
        }
        catch (Exception ex)
        {
            progress.Flush();
            TranslatedText = string.Empty;
            HasError = true;
            ErrorMessage = $"Error inesperado: {ex.Message}";
            StatusText = "Error";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cancellation?.Cancel();

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (!string.IsNullOrEmpty(TranslatedText))
        {
            await _clipboard.WriteTextAsync(TranslatedText);
        }
    }

    [RelayCommand]
    private void SwapLanguages()
    {
        (SourceLanguage, TargetLanguage) = (TargetLanguage, SourceLanguage == "auto" ? "es" : SourceLanguage);
    }

    [RelayCommand]
    private void TogglePin() => IsPinned = !IsPinned;

    [RelayCommand]
    private void ToggleHistory()
    {
        IsHistoryVisible = !IsHistoryVisible;
        if (IsHistoryVisible)
        {
            _ = History.RefreshAsync();
        }
    }

    [RelayCommand]
    private void OpenSettings() => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Retry() => TranslateCommand.Execute(null);

    /// <summary>La captura por atajo sustituye el origen y traduce (spec §5.2).</summary>
    public void SetSourceAndTranslate(string text)
    {
        SourceText = text;
        TranslateCommand.Execute(null);
    }

    /// <summary>Reutiliza una entrada del historial sin contactar con el proveedor.</summary>
    private void ShowHistoryResult(TranslationResult result)
    {
        SourceText = result.OriginalText;
        TranslatedText = result.TranslatedText;
        SourceLanguage = result.SourceLanguage;
        TargetLanguage = result.TargetLanguage;
        SelectedProfile = result.ProfileName;
        IsFromCache = true;
        HasError = false;
        ErrorMessage = string.Empty;
        StatusText = "Desde historial";
    }

    private void RefreshProviderIndicator()
    {
        var provider = _settings.Current.Provider;
        ProviderIndicator = string.IsNullOrWhiteSpace(provider.Model)
            ? $"{provider.Name} · sin modelo"
            : $"{provider.Name} · {provider.Model}";
        OnPropertyChanged(nameof(ProviderIndicator));
    }

    private static string DescribeError(TranslationException exception) => exception.Kind switch
    {
        TranslationErrorKind.Auth => "Clave API inválida o sin permisos. Revisa la clave en Ajustes.",
        TranslationErrorKind.RateLimit => "Límite de uso del proveedor alcanzado. Pulsa Reintentar.",
        TranslationErrorKind.Network => "No se pudo conectar con el proveedor. Comprueba el endpoint.",
        TranslationErrorKind.Timeout => "El proveedor dejó de responder.",
        TranslationErrorKind.ContextLength => "El texto supera el contexto del modelo. Prueba con un texto más corto.",
        TranslationErrorKind.InvalidResponse => "El proveedor devolvió una respuesta inesperada.",
        TranslationErrorKind.Cancelled => "Traducción cancelada.",
        _ => exception.Message
    };
}
