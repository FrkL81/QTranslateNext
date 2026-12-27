using System.Collections.ObjectModel;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QTranslateNext.App.Services;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Language;

namespace QTranslateNext.App.ViewModels;

/// <summary>Estado y comandos de la ventana principal.</summary>
public partial class MainWindowViewModel : ObservableObject
{
    /// <summary>Barra TUI de barrido ping-pong (~8 celdas) mientras espera el primer fragmento.</summary>
    private static readonly string[] SweepFrames = BuildSweepFrames();

    /// <summary>Indicador TUI móvil de 3 puntos al final del texto durante el streaming.</summary>
    private static readonly string[] StreamingFrames = ["●○○", "○●○", "○○●"];

    private const int SweepCells = 8;
    private const int SweepWidth = 2;
    private const int SpinnerIntervalMs = 100;
    private const int SpinnerElapsedThresholdSeconds = 2;

    private readonly ITranslationOrchestrator _orchestrator;
    private readonly ISettingsService _settings;
    private readonly IClipboardService _clipboard;
    private readonly ITextReplacementService _replacement;
    private readonly ILanguageDetector _detector;
    private readonly IAppLogger _logger;
    private readonly ILocalizationService _localization;
    private readonly object _translationSync = new();

    private CancellationTokenSource? _cancellation;
    private Task _activeTranslation = Task.CompletedTask;
    private LanguageSettings _lastLanguages;
    private string _lastProfile;
    private ProviderSettings _lastProvider;
    private string _lastStatusKey = "Status.Ready";
    private string _lastStatusPair = string.Empty;
    private string? _lastErrorKey;
    private string? _lastRawError;
    private Timer? _spinnerTimer;
    private int _spinnerGeneration;
    private int _spinnerFrame;
    private DateTimeOffset _spinnerStartedAt;
    private bool _spinnerActive;

    public MainWindowViewModel(
        ITranslationOrchestrator orchestrator,
        ISettingsService settings,
        IClipboardService clipboard,
        HistoryViewModel history,
        ILanguageDetector? detector = null,
        IAppLogger? logger = null,
        ITextReplacementService? replacement = null,
        ILocalizationService? localization = null)
    {
        _orchestrator = orchestrator;
        _settings = settings;
        _clipboard = clipboard;
        _replacement = replacement ?? new NoOpTextReplacementService();
        _detector = detector ?? new LinguaLanguageDetector(settings);
        _logger = logger ?? AppLog.Current;
        _localization = localization ?? FallbackLocalizationService.Instance;
        Loc = new Loc(_localization);
        _localization.LanguageChanged += (_, _) => UiThread.Post(RefreshLocalizedText);
        History = history;
        history.EntrySelected += (_, result) => ShowHistoryResult(result);

        // auto → auto permite al resolvedor elegir destino según el idioma detectado.
        SourceLanguage = "auto";
        TargetLanguage = "auto";
        SelectedProfile = settings.Current.CurrentProfile;
        _lastLanguages = settings.Current.Languages;
        _lastProfile = settings.Current.CurrentProfile;
        _lastProvider = settings.Current.Provider;
        RefreshLanguageOptions(_lastLanguages);
        RefreshProviderIndicator();
        SetStatus("Status.Ready");

        settings.Changed += (_, updated) => UiThread.Post(() =>
        {
            // Guardar la geometría también dispara Changed: solo reaccionamos a bloques cambiados.
            if (!Equals(updated.Languages, _lastLanguages))
            {
                _lastLanguages = updated.Languages;
                RefreshLanguageOptions(updated.Languages);
            }

            if (updated.CurrentProfile != _lastProfile)
            {
                _lastProfile = updated.CurrentProfile;
                SelectedProfile = updated.CurrentProfile;
            }

            if (!Equals(updated.Provider, _lastProvider))
            {
                _lastProvider = updated.Provider;
                RefreshProviderIndicator();
            }
        });
    }

    [ObservableProperty] private string sourceText = string.Empty;
    [ObservableProperty] private string translatedText = string.Empty;
    [ObservableProperty] private string sourceLanguage = "auto";
    [ObservableProperty] private string targetLanguage = "auto";
    [ObservableProperty] private string selectedProfile = "Standard";
    [ObservableProperty] private string statusText = FallbackLocalizationService.Instance.Get("Status.Ready");
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isFromCache;
    [ObservableProperty] private bool hasError;
    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private bool isPinned;
    [ObservableProperty] private bool isSourceVisible = true;
    [ObservableProperty] private bool isCompact;
    [ObservableProperty] private bool isHistoryVisible;
    [ObservableProperty] private string resolvedLanguagePair = string.Empty;
    [ObservableProperty] private bool hasResolvedLanguagePair;
    [ObservableProperty] private bool hasReplacementTarget;

    /// <summary>
    /// Texto visual del cuadro de traducción: añade el spinner TUI sin tocar
    /// TranslatedText, que sigue siendo el valor limpio de Copiar/Reemplazar.
    /// </summary>
    public string DisplayTranslatedText
    {
        get
        {
            if (!IsBusy || !_spinnerActive)
            {
                return TranslatedText;
            }

            return string.IsNullOrEmpty(TranslatedText)
                ? FormatSpinnerText()
                : $"{TranslatedText} {CurrentStreamingFrame}";
        }
    }

    /// <summary>El botón Reemplazar solo opera con destino capturado, traducción lista y sin trabajo en curso.</summary>
    public bool CanReplaceNow
        => HasReplacementTarget && !IsBusy && !string.IsNullOrEmpty(TranslatedText);

    public HistoryViewModel History { get; }

    public Loc Loc { get; }

    public ObservableCollection<string> LanguageOptions { get; } = [];

    public IReadOnlyList<string> Profiles { get; } =
        ["Standard", "Technical", "Programming", "Academic", "Informal"];

    public string ProviderIndicator { get; private set; } = string.Empty;

    /// <summary>La ventana abre este evento cuando el usuario pulsa Ajustes.</summary>
    public event EventHandler? OpenSettingsRequested;

    /// <summary>Pide a la ventana que devuelva el foco al campo de origen.</summary>
    public event EventHandler? FocusSourceRequested;

    /// <summary>Pide a la ventana que se oculte tras reemplazar la selección.</summary>
    public event EventHandler? HideWindowRequested;

    [RelayCommand]
    private Task TranslateAsync() => StartTranslationAsync(SourceText);

    private async Task StartTranslationAsync(string text)
    {
        Task previous;
        CancellationTokenSource? previousCancellation;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = new CancellationTokenSource();
        lock (_translationSync)
        {
            previous = _activeTranslation;
            previousCancellation = _cancellation;
            _activeTranslation = completion.Task;

            // spec §5.2: un nuevo disparo cancela la traducción anterior y la nueva gana.
            if (!previous.IsCompleted)
            {
                _logger.Info("translation superseded by a new trigger");
                previousCancellation?.Cancel();
            }

            _cancellation = cancellation;
        }

        try
        {
            if (!previous.IsCompleted)
            {
                await previous.ConfigureAwait(false);
            }

            previousCancellation?.Dispose();
            await RunTranslationAsync(text, cancellation).ConfigureAwait(false);
        }
        finally
        {
            cancellation.Dispose();
            completion.TrySetResult();
        }
    }

    private async Task RunTranslationAsync(string text, CancellationTokenSource cancellation)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // Un ComboBox puede dejar la selección a null al refrescar sus ítems.
        SourceLanguage = NormalizeLanguage(SourceLanguage);
        TargetLanguage = NormalizeLanguage(TargetLanguage);

        var token = cancellation.Token;

        IsBusy = true;
        HasError = false;
        ErrorMessage = string.Empty;
        _lastErrorKey = null;
        _lastRawError = null;
        TranslatedText = string.Empty;
        IsFromCache = false;
        _lastStatusKey = "Status.Translating";
        _lastStatusPair = string.Empty;
        StartSpinner();
        ResolvedLanguagePair = string.Empty;

        double detectionConfidence = 1.0;
        if (IsAuto(SourceLanguage))
        {
            detectionConfidence = _detector.Detect(text).Confidence;
            _logger.Info(
                $"language detection requested confidence={detectionConfidence:0.000} textLength={text.Length}");
        }

        var progress = new BufferedProgress(fragment => TranslatedText = fragment);

        try
        {
            // contracts §7: "auto" en destino se envía como null para aplicar Primary/Secondary.
            var request = new TranslationRequest(
                text,
                SourceLanguage,
                IsAuto(TargetLanguage) ? null : TargetLanguage,
                SelectedProfile);

            var result = await _orchestrator.TranslateAsync(request, progress, token);

            progress.Flush(result.TranslatedText);
            TranslatedText = result.TranslatedText;
            IsFromCache = result.FromCache;
            ResolvedLanguagePair = $"{DisplayLanguage(result.SourceLanguage)} → {DisplayLanguage(result.TargetLanguage)}";
            SetStatus(result.FromCache ? "Status.FromCache" : "Status.Completed", ResolvedLanguagePair);
            _logger.Info(
                $"translation resolved source={result.SourceLanguage} target={result.TargetLanguage} " +
                $"confidence={detectionConfidence:0.000} cached={result.FromCache} " +
                $"textLength={text.Length} resultLength={result.TranslatedText.Length}");
            RefreshProviderIndicator();

            if (IsHistoryVisible)
            {
                _ = History.RefreshAsync();
            }

            if (_settings.Current.Ui.AutoCopyResult)
            {
                await _clipboard.WriteTextAsync(result.TranslatedText, token);
            }
        }
        catch (OperationCanceledException)
        {
            progress.Flush();
            TranslatedText = string.Empty;
            SetStatus("Status.Cancelled");
            _logger.Info("translation cancelled");
        }
        catch (TranslationException ex)
        {
            progress.Flush();
            TranslatedText = string.Empty;
            HasError = true;
            _lastErrorKey = "Errors." + ex.Kind;
            _lastRawError = null;
            ErrorMessage = Loc.Get(_lastErrorKey);
            SetStatus("Status.Error");
            _logger.Warn(
                $"translation failed kind={ex.Kind} textLength={text.Length}: {ex.Message}");
        }
        catch (Exception ex)
        {
            progress.Flush();
            TranslatedText = string.Empty;
            HasError = true;
            _lastErrorKey = "Status.UnexpectedError";
            _lastRawError = ex.Message;
            ErrorMessage = Loc.Get(_lastErrorKey, ex.Message);
            SetStatus("Status.Error");
            _logger.Error($"translation failed unexpectedly textLength={text.Length}", ex);
        }
        finally
        {
            StopSpinner();
            IsBusy = false;
            if (ReferenceEquals(_cancellation, cancellation))
            {
                _cancellation = null;
            }
        }
    }

    [RelayCommand]
    private void Cancel() => _cancellation?.Cancel();

    [RelayCommand]
    private async Task ClearAsync()
    {
        Task previous;
        CancellationTokenSource? cancellation;
        lock (_translationSync)
        {
            previous = _activeTranslation;
            cancellation = _cancellation;
        }

        if (!previous.IsCompleted)
        {
            cancellation?.Cancel();
            await previous.ConfigureAwait(false);
        }

        _replacement.ClearTarget();
        HasReplacementTarget = false;
        SourceText = string.Empty;
        TranslatedText = string.Empty;
        HasError = false;
        ErrorMessage = string.Empty;
        IsFromCache = false;
        ResolvedLanguagePair = string.Empty;
        _lastErrorKey = null;
        _lastRawError = null;
        StopSpinner();
        SetStatus("Status.Ready");
        FocusSourceRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (!string.IsNullOrEmpty(TranslatedText))
        {
            await _clipboard.WriteTextAsync(TranslatedText);
        }
    }

    [RelayCommand]
    private async Task ReplaceAsync()
    {
        if (!CanReplaceNow)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var replaced = await _replacement.ReplaceAsync(
                TranslatedText,
                () => UiThread.Post(() => HideWindowRequested?.Invoke(this, EventArgs.Empty)));

            if (replaced)
            {
                HasReplacementTarget = false;
                SetStatus("Status.TextReplaced");
            }
            else
            {
                HasReplacementTarget = _replacement.CanReplace;
                SetStatus("Status.ReplaceFailed");
            }
        }
        catch (Exception exception)
        {
            HasReplacementTarget = _replacement.CanReplace;
            SetStatus("Status.ReplaceFailed");
            _logger.Warn($"replace failed unexpectedly: {exception.Message}");
        }
        finally
        {
            IsBusy = false;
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
    private void Retry() => _ = StartTranslationAsync(SourceText);

    /// <summary>
    /// Disparo global (Ctrl+Alt+Q, doble copia o portapapeles): cada captura vuelve
    /// a autodetectar en ambos sentidos aunque antes hubiera un par manual visible.
    /// </summary>
    public Task SetSourceAndTranslate(string text)
    {
        SourceText = text;
        SourceLanguage = "auto";
        TargetLanguage = "auto";
        HasReplacementTarget = _replacement.CanReplace;
        return StartTranslationAsync(text);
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
        ResolvedLanguagePair = $"{DisplayLanguage(result.SourceLanguage)} → {DisplayLanguage(result.TargetLanguage)}";
        SetStatus("History.FromHistory", ResolvedLanguagePair);
    }

    partial void OnResolvedLanguagePairChanged(string value)
        => HasResolvedLanguagePair = !string.IsNullOrWhiteSpace(value);

    partial void OnHasReplacementTargetChanged(bool value)
        => OnPropertyChanged(nameof(CanReplaceNow));

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanReplaceNow));
        OnPropertyChanged(nameof(DisplayTranslatedText));
    }

    partial void OnTranslatedTextChanged(string value)
    {
        OnPropertyChanged(nameof(CanReplaceNow));
        OnPropertyChanged(nameof(DisplayTranslatedText));
        if (_spinnerActive)
        {
            // Al llegar el primer fragmento el estado pasa de barrido a puntos móviles.
            StatusText = FormatSpinnerText();
        }
    }

    private static bool IsAuto(string? language)
        => string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase);

    /// <summary>La UI nunca muestra "unknown": si no se determinó el idioma, indica "auto".</summary>
    private static string DisplayLanguage(string? language)
        => string.IsNullOrWhiteSpace(language) ||
           string.Equals(language, "unknown", StringComparison.OrdinalIgnoreCase)
            ? "auto"
            : language;

    private static string NormalizeLanguage(string? language)
        => string.IsNullOrWhiteSpace(language) ? "auto" : language.Trim();

    private void RefreshLanguageOptions(LanguageSettings languages)
    {
        // El Clear() dispara el binding bidireccional de SelectedItem; capturamos
        // la selección y la restauramos después para que nunca quede a null.
        var previousSource = NormalizeLanguage(SourceLanguage);
        var previousTarget = NormalizeLanguage(TargetLanguage);

        var values = new List<string> { "auto" };
        foreach (var language in languages.GetAvailableLanguages())
        {
            if (!values.Any(existing => string.Equals(existing, language, StringComparison.OrdinalIgnoreCase)))
            {
                values.Add(language);
            }
        }

        foreach (var selected in new[] { previousSource, previousTarget })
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

        SourceLanguage = RestoreSelection(previousSource, values);
        TargetLanguage = RestoreSelection(previousTarget, values);
    }

    private static string RestoreSelection(string candidate, IReadOnlyList<string> values)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return "auto";
        }

        return values.Any(value => string.Equals(value, candidate, StringComparison.OrdinalIgnoreCase))
            ? candidate
            : "auto";
    }

    private string FormatStatus()
        => _lastStatusPair.Length > 0
            ? Loc.Get("Status.CompletedPair", Loc.Get(_lastStatusKey), _lastStatusPair)
            : Loc.Get(_lastStatusKey);

    private void SetStatus(string key, string? pair = null)
    {
        _lastStatusKey = key;
        _lastStatusPair = pair ?? string.Empty;
        StatusText = FormatStatus();
    }

    /// <summary>Arranca el spinner TUI sin tocar TranslatedText (Copiar/Reemplazar siguen limpios).</summary>
    private void StartSpinner(DateTimeOffset? startedAt = null)
    {
        StopSpinner();
        _spinnerActive = true;
        _spinnerFrame = 0;
        _spinnerStartedAt = startedAt ?? DateTimeOffset.UtcNow;
        RenderSpinnerStatus();

        var generation = Interlocked.Increment(ref _spinnerGeneration);
        _spinnerTimer = new Timer(_ =>
        {
            if (Volatile.Read(ref _spinnerGeneration) != generation)
            {
                return;
            }

            UiThread.Post(() =>
            {
                if (Volatile.Read(ref _spinnerGeneration) != generation)
                {
                    return;
                }

                _spinnerFrame++;
                RenderSpinnerStatus();
            });
        }, null, SpinnerIntervalMs, SpinnerIntervalMs);
    }

    /// <summary>Detiene y libera el temporizador; los callbacks en vuelo se ignoran por generación.</summary>
    private void StopSpinner()
    {
        Interlocked.Increment(ref _spinnerGeneration);
        Interlocked.Exchange(ref _spinnerTimer, null)?.Dispose();
        _spinnerActive = false;
        OnPropertyChanged(nameof(DisplayTranslatedText));
    }

    private static string[] BuildSweepFrames()
    {
        var frames = new List<string>();
        for (var position = 0; position <= SweepCells - SweepWidth; position++)
        {
            frames.Add(RenderSweepFrame(position));
        }

        for (var position = SweepCells - SweepWidth - 1; position >= 1; position--)
        {
            frames.Add(RenderSweepFrame(position));
        }

        return frames.ToArray();
    }

    private static string RenderSweepFrame(int position)
    {
        var cells = new char[SweepCells];
        Array.Fill(cells, '░');
        cells[position] = '▓';
        cells[position + 1] = '▓';
        return $"[{new string(cells)}]";
    }

    private string CurrentSweepFrame => SweepFrames[_spinnerFrame % SweepFrames.Length];

    private string CurrentStreamingFrame => StreamingFrames[_spinnerFrame % StreamingFrames.Length];

    private string FormatSpinnerText()
    {
        var frame = string.IsNullOrEmpty(TranslatedText) ? CurrentSweepFrame : CurrentStreamingFrame;
        var label = Loc.Get("Status.Translating");
        var elapsed = (int)Math.Max(0, (DateTimeOffset.UtcNow - _spinnerStartedAt).TotalSeconds);
        return elapsed >= SpinnerElapsedThresholdSeconds
            ? $"{frame} {label} ({elapsed}s)"
            : $"{frame} {label}";
    }

    private void RenderSpinnerStatus()
    {
        if (!_spinnerActive)
        {
            return;
        }

        StatusText = FormatSpinnerText();
        OnPropertyChanged(nameof(DisplayTranslatedText));
    }

    private void RefreshLocalizedText()
    {
        if (_spinnerActive)
        {
            // Se libera el temporizador anterior y se reinicia con el texto ya traducido,
            // conservando el tiempo transcurrido para no interrumpir la animación.
            var startedAt = _spinnerStartedAt;
            StartSpinner(startedAt);
        }
        else
        {
            StatusText = FormatStatus();
            OnPropertyChanged(nameof(DisplayTranslatedText));
        }
        if (HasError && _lastErrorKey is not null)
        {
            ErrorMessage = _lastRawError is null
                ? Loc.Get(_lastErrorKey)
                : Loc.Get(_lastErrorKey, _lastRawError);
        }

        RefreshProviderIndicator();
    }

    private void RefreshProviderIndicator()
    {
        var provider = _settings.Current.Provider;
        ProviderIndicator = string.IsNullOrWhiteSpace(provider.Model)
            ? Loc.Get("Main.ProviderNoModel", provider.Name)
            : Loc.Get("Main.ProviderWithModel", provider.Name, provider.Model);
        OnPropertyChanged(nameof(ProviderIndicator));
    }

    /// <summary>Servicio inerte para construcciones de pruebas sin captura externa.</summary>
    private sealed class NoOpTextReplacementService : ITextReplacementService
    {
        public bool CanReplace => false;

        public void ClearTarget()
        {
        }

        public Task<bool> ReplaceAsync(
            string text,
            Action? hideTranslatorWindow = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }
}
