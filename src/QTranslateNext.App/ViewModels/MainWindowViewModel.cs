using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Language;

namespace QTranslateNext.App.ViewModels;

/// <summary>Estado y comandos de la ventana principal.</summary>
public partial class MainWindowViewModel : ObservableObject
{
    private readonly ITranslationOrchestrator _orchestrator;
    private readonly ISettingsService _settings;
    private readonly IClipboardService _clipboard;
    private readonly ILanguageDetector _detector;
    private readonly IAppLogger _logger;
    private CancellationTokenSource? _cancellation;

    public MainWindowViewModel(
        ITranslationOrchestrator orchestrator,
        ISettingsService settings,
        IClipboardService clipboard,
        HistoryViewModel history,
        ILanguageDetector? detector = null,
        IAppLogger? logger = null)
    {
        _orchestrator = orchestrator;
        _settings = settings;
        _clipboard = clipboard;
        _detector = detector ?? new LinguaLanguageDetector(settings);
        _logger = logger ?? AppLog.Current;
        History = history;
        history.EntrySelected += (_, result) => ShowHistoryResult(result);

        // auto → auto permite al resolvedor elegir destino según el idioma detectado.
        SourceLanguage = "auto";
        TargetLanguage = "auto";
        SelectedProfile = settings.Current.CurrentProfile;
        RefreshLanguageOptions(settings.Current.Languages);
        RefreshProviderIndicator();
        settings.Changed += (_, updated) =>
        {
            RefreshLanguageOptions(updated.Languages);
            SelectedProfile = updated.CurrentProfile;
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
    [ObservableProperty] private string resolvedLanguagePair = string.Empty;

    public HistoryViewModel History { get; }

    public ObservableCollection<string> LanguageOptions { get; } = [];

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
        ResolvedLanguagePair = string.Empty;

        double detectionConfidence = 1.0;
        if (IsAuto(SourceLanguage))
        {
            detectionConfidence = _detector.Detect(SourceText).Confidence;
            _logger.Info(
                $"language detection requested confidence={detectionConfidence:0.000} " +
                $"textLength={SourceText.Length}");
        }

        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();
        var progress = new BufferedProgress(text => TranslatedText = text);

        try
        {
            // contracts §7: "auto" en destino se envía como null para aplicar Primary/Secondary.
            var request = new TranslationRequest(
                SourceText,
                SourceLanguage,
                IsAuto(TargetLanguage) ? null : TargetLanguage,
                SelectedProfile);

            var result = await _orchestrator.TranslateAsync(request, progress, _cancellation.Token);

            progress.Flush(result.TranslatedText);
            TranslatedText = result.TranslatedText;
            IsFromCache = result.FromCache;
            ResolvedLanguagePair = $"{result.SourceLanguage} → {result.TargetLanguage}";
            StatusText = $"{(result.FromCache ? "Desde caché" : "Completado")} ({ResolvedLanguagePair})";
            _logger.Info(
                $"translation resolved source={result.SourceLanguage} target={result.TargetLanguage} " +
                $"confidence={detectionConfidence:0.000} cached={result.FromCache} " +
                $"textLength={SourceText.Length} resultLength={result.TranslatedText.Length}");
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
        var languages = _settings.Current.Languages;

        // Sin códigos fijos: "auto" se permuta usando la configuración del usuario.
        var newSource = IsAuto(TargetLanguage) ? languages.Secondary : TargetLanguage;
        var newTarget = IsAuto(SourceLanguage) ? languages.Primary : SourceLanguage;
        (SourceLanguage, TargetLanguage) = (newSource, newTarget);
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
        ResolvedLanguagePair = $"{result.SourceLanguage} → {result.TargetLanguage}";
        StatusText = $"Desde historial ({ResolvedLanguagePair})";
    }

    private static bool IsAuto(string language)
        => string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase);

    private void RefreshLanguageOptions(LanguageSettings languages)
    {
        var values = new List<string> { "auto" };
        foreach (var language in languages.GetAvailableLanguages())
        {
            if (!values.Any(existing => string.Equals(existing, language, StringComparison.OrdinalIgnoreCase)))
            {
                values.Add(language);
            }
        }

        foreach (var selected in new[] { SourceLanguage, TargetLanguage })
        {
            if (!IsAuto(selected) &&
                !values.Any(existing => string.Equals(existing, selected, StringComparison.OrdinalIgnoreCase)))
            {
                values.Add(selected);
            }
        }

        LanguageOptions.Clear();
        foreach (var value in values)
        {
            LanguageOptions.Add(value);
        }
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
