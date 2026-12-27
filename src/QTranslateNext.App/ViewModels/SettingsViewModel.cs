using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QTranslateNext.App.Services;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.App.ViewModels;

/// <summary>Opción enumerable con etiqueta localizada que se refresca en caliente.</summary>
public abstract class LocalizedChoice<T>(T value, string labelKey, ILocalizationService localization) : INotifyPropertyChanged
{
    public T Value { get; } = value;

    public string Label => localization.Get(labelKey);

    public override string ToString() => Label;

    public void RefreshLabel()
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class ThemeChoice(ThemeMode value, string labelKey, ILocalizationService localization)
    : LocalizedChoice<ThemeMode>(value, labelKey, localization);

public sealed class PlacementChoice(WindowPlacement value, string labelKey, ILocalizationService localization)
    : LocalizedChoice<WindowPlacement>(value, labelKey, localization);

/// <summary>Estado editable de la ventana de ajustes (spec §3.5, H6, I3).</summary>
public partial class SettingsViewModel : ObservableObject
{
    private const string ApiKeySecretName = "OpenAICompatible:ApiKey";

    private static readonly string[] SuggestedUiLanguages =
        ["fr", "de", "pt-BR", "it", "ja", "ko", "zh-Hans", "ru", "nl", "pl"];

    /// <summary>Barrido TUI ping-pong de 8 celdas junto al progreso de traducción de la interfaz.</summary>
    private static readonly string[] UiSweepFrames = BuildUiSweepFrames();

    private const int UiSweepCells = 8;
    private const int UiSweepWidth = 2;
    private const int UiSpinnerIntervalMs = 100;

    private readonly ISettingsService _settings;
    private readonly ISecretStore _secrets;
    private readonly IProviderRegistry _providers;
    private readonly UserDataPaths _paths;
    private readonly IAppLogger _logger;
    private readonly ILocalizationService _localization;
    private readonly IUiTranslationService? _uiTranslationService;
    private readonly string? _originalApiKey;
    private readonly string _originalUiLanguage;
    private bool _savedExplicitly;
    private bool _revertApplied;
    private readonly ThemeChoice[] _themeChoices;
    private readonly PlacementChoice[] _placementChoices;
    private string? _lastConnectionMessage;
    private string? _lastInvalidCodes;
    private string _uiTranslationBaseText = string.Empty;
    private Timer? _uiSpinnerTimer;
    private int _uiSpinnerGeneration;
    private int _uiSpinnerFrame;
    private bool _uiSpinnerActive;
    private CancellationTokenSource? _uiTranslationCancellation;

    public SettingsViewModel(
        ISettingsService settings,
        ISecretStore secrets,
        IProviderRegistry providers,
        UserDataPaths paths,
        IAppLogger? logger = null,
        ILocalizationService? localization = null,
        IUiTranslationService? uiTranslationService = null)
    {
        _settings = settings;
        _secrets = secrets;
        _providers = providers;
        _paths = paths;
        _logger = logger ?? AppLog.Current;
        _localization = localization ?? FallbackLocalizationService.Instance;
        _originalUiLanguage = _localization.CurrentLanguage;
        _uiTranslationService = uiTranslationService;
        Loc = new Loc(_localization);
        _localization.LanguageChanged += (_, _) => UiThread.Post(RefreshLocalizedText);
        _originalApiKey = secrets.Get(ApiKeySecretName);
        var informationalVersion = GetType().Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? GetType().Assembly.GetName().Version?.ToString()
            ?? "0.0.0";
        AppVersion = informationalVersion.Split('+')[0];

        _themeChoices =
        [
            new ThemeChoice(ThemeMode.Dark, "Themes.Dark", _localization),
            new ThemeChoice(ThemeMode.Light, "Themes.Light", _localization),
            new ThemeChoice(ThemeMode.Soft, "Themes.Soft", _localization),
            new ThemeChoice(ThemeMode.System, "Themes.System", _localization)
        ];
        _placementChoices =
        [
            new PlacementChoice(WindowPlacement.NearCursor, "Placement.NearCursor", _localization),
            new PlacementChoice(WindowPlacement.LastPosition, "Placement.LastPosition", _localization),
            new PlacementChoice(WindowPlacement.Center, "Placement.Center", _localization)
        ];

        var current = settings.Current;
        Endpoint = current.Provider.Endpoint ?? string.Empty;
        Model = current.Provider.Model;
        ApiKey = _originalApiKey ?? string.Empty;
        PrimaryLanguage = current.Languages.Primary;
        SecondaryLanguage = current.Languages.Secondary;
        AvailableLanguageCodes = string.Join(", ", current.Languages.GetAvailableLanguages());
        RefreshLanguageOptions(AvailableLanguageCodes);
        UseLlmDetectionFallback = current.Languages.UseLlmDetectionFallback;
        CurrentProfile = current.CurrentProfile;
        Theme = current.Ui.Theme;
        SelectedTheme = _themeChoices.First(choice => choice.Value == Theme);
        CloseToTray = current.Ui.CloseToTray;
        MinimizeToTray = current.Ui.MinimizeToTray;
        StartWithSystem = current.Ui.StartWithSystem;
        StartMinimized = current.Ui.StartMinimized;
        AlwaysOnTop = current.Ui.AlwaysOnTop;
        Placement = current.Ui.Placement;
        SelectedPlacement = _placementChoices.First(choice => choice.Value == Placement);
        AutoCopyResult = current.Ui.AutoCopyResult;
        RememberWindowSize = current.Ui.RememberWindowSize;
        RefreshUiLanguages(current.Ui.UiLanguage);
        UiTranslationTarget = SuggestedUiLanguages[0];
        TranslateSelectionHotkey = current.Hotkeys.TranslateSelection;
        ToggleWindowHotkey = current.Hotkeys.ToggleWindow;
        DoubleCopyEnabled = current.Hotkeys.DoubleCopyEnabled;
        DoubleCopyIntervalMs = current.Hotkeys.DoubleCopyIntervalMs;
        RestoreClipboard = current.Hotkeys.RestoreClipboard;
        UseClipboardFallback = current.Hotkeys.UseClipboardFallback;
        SaveTranslations = current.Storage.SaveTranslations;
        MaxEntries = current.Storage.MaxEntries;
        RetryOnce = current.Errors.RetryOnce;
        InactivityTimeoutSeconds = current.Errors.InactivityTimeoutSeconds;
        FallbackProvider = current.Errors.FallbackProvider ?? string.Empty;
        ChunkFallbackChars = current.Errors.ChunkFallbackChars;
    }

    [ObservableProperty] private string endpoint = string.Empty;
    [ObservableProperty] private string model = string.Empty;
    [ObservableProperty] private string apiKey = string.Empty;
    [ObservableProperty] private string primaryLanguage = "es";
    [ObservableProperty] private string secondaryLanguage = "en";
    [ObservableProperty] private string availableLanguageCodes = string.Empty;
    [ObservableProperty] private bool useLlmDetectionFallback = true;
    [ObservableProperty] private string currentProfile = "Standard";
    [ObservableProperty] private ThemeMode theme;
    [ObservableProperty] private ThemeChoice? selectedTheme;
    [ObservableProperty] private bool closeToTray;
    [ObservableProperty] private bool minimizeToTray;
    [ObservableProperty] private bool startWithSystem;
    [ObservableProperty] private bool startMinimized;
    [ObservableProperty] private bool alwaysOnTop;
    [ObservableProperty] private WindowPlacement placement;
    [ObservableProperty] private PlacementChoice? selectedPlacement;
    [ObservableProperty] private bool autoCopyResult;
    [ObservableProperty] private bool rememberWindowSize;
    [ObservableProperty] private string selectedUiLanguage = "es";
    [ObservableProperty] private string uiTranslationTarget = "fr";
    [ObservableProperty] private bool isTranslatingUi;
    [ObservableProperty] private string uiTranslationMessage = string.Empty;
    [ObservableProperty] private bool hasUiOverride;
    [ObservableProperty] private string translateSelectionHotkey = "Ctrl+Alt+Q";
    [ObservableProperty] private string toggleWindowHotkey = "Ctrl+Alt+W";
    [ObservableProperty] private bool doubleCopyEnabled;
    [ObservableProperty] private int doubleCopyIntervalMs;
    [ObservableProperty] private bool restoreClipboard;
    [ObservableProperty] private bool useClipboardFallback;
    [ObservableProperty] private bool saveTranslations;
    [ObservableProperty] private int maxEntries;
    [ObservableProperty] private bool retryOnce;
    [ObservableProperty] private int inactivityTimeoutSeconds;
    [ObservableProperty] private string fallbackProvider = string.Empty;
    [ObservableProperty] private int chunkFallbackChars;
    [ObservableProperty] private string connectionMessage = string.Empty;
    [ObservableProperty] private bool isTestingConnection;
    [ObservableProperty] private string languageValidationMessage = string.Empty;

    public ObservableCollection<string> LanguageOptions { get; } = [];
    public ObservableCollection<string> UiLanguages { get; } = [];
    public ObservableCollection<string> UiTranslationTargets { get; } = new(SuggestedUiLanguages);

    public IReadOnlyList<string> Profiles { get; } =
        ["Standard", "Technical", "Programming", "Academic", "Informal"];

    /// <summary>Orden visible: Oscuro, Claro, Suave (intermedio), Sistema.</summary>
    public IReadOnlyList<ThemeChoice> Themes => _themeChoices;

    public IReadOnlyList<PlacementChoice> Placements => _placementChoices;

    public ObservableCollection<string> AvailableModels { get; } = [];

    public Loc Loc { get; }

    public string AppVersion { get; }

    public string AboutVersionText => Loc.Get("About.Version", AppVersion);

    public string AuthorHandle => "FrkL81";

    public string GitHubUrl => "https://github.com/FrkL81";

    public string LogoUri => AppIcons.PngUri;

    public string DataFolder => _paths.Root;

    public string LogsFolder => _logger.LogDirectory;

    public string SecretLocation => _secrets.Location;

    public string LocalesFolder => _localization.LocalesDirectory;

    public event EventHandler? Saved;

    public event EventHandler? Closed;

    [RelayCommand]
    private Task SaveAsync() => SaveCoreAsync(persistUiLanguage: true);

    /// <summary>
    /// Persiste el formulario. Solo un Guardar explícito incluye UiLanguage y marca
    /// la sesión como guardada; los guardados internos para el proveedor conservan
    /// el idioma de interfaz original para no dejar previsualizaciones persistidas.
    /// </summary>
    private async Task SaveCoreAsync(bool persistUiLanguage)
    {
        var current = _settings.Current;
        var updated = current with
        {
            Languages = new LanguageSettings(
                PrimaryLanguage,
                SecondaryLanguage,
                LanguageSettings.Normalize(
                [
                    .. LanguageSettings.Parse(AvailableLanguageCodes),
                    PrimaryLanguage,
                    SecondaryLanguage
                ]),
                UseLlmDetectionFallback),
            Provider = new ProviderSettings(
                current.Provider.Name, Model, string.IsNullOrWhiteSpace(Endpoint) ? null : Endpoint.Trim()),
            Hotkeys = new HotkeySettings(
                TranslateSelectionHotkey, ToggleWindowHotkey, DoubleCopyEnabled,
                DoubleCopyIntervalMs, RestoreClipboard, UseClipboardFallback),
            Ui = current.Ui with
            {
                Theme = Theme,
                CloseToTray = CloseToTray,
                MinimizeToTray = MinimizeToTray,
                StartWithSystem = StartWithSystem,
                StartMinimized = StartMinimized,
                AlwaysOnTop = AlwaysOnTop,
                Placement = Placement,
                AutoCopyResult = AutoCopyResult,
                RememberWindowSize = RememberWindowSize,
                UiLanguage = persistUiLanguage ? SelectedUiLanguage : current.Ui.UiLanguage
            },
            Storage = new StorageSettings(SaveTranslations, MaxEntries),
            Errors = new ErrorSettings(
                RetryOnce, InactivityTimeoutSeconds,
                string.IsNullOrWhiteSpace(FallbackProvider) ? null : FallbackProvider.Trim(),
                ChunkFallbackChars),
            CurrentProfile = CurrentProfile
        };

        if (!string.IsNullOrEmpty(ApiKey))
        {
            _secrets.Set(ApiKeySecretName, ApiKey);
        }
        else if (_originalApiKey is not null)
        {
            _secrets.Remove(ApiKeySecretName);
        }

        await _settings.SaveAsync(updated);
        if (persistUiLanguage)
        {
            _savedExplicitly = true;
            _localization.SetLanguage(SelectedUiLanguage);
            Saved?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Solo el botón Guardar cierra la ventana; guardados internos de pruebas no.</summary>
    [RelayCommand]
    private async Task SaveAndCloseAsync()
    {
        CancelUiTranslation();
        await SaveAsync();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Cierra sin guardar y revierte cualquier previsualización de idioma de la UI.</summary>
    [RelayCommand]
    private void Cancel()
    {
        RevertIfNotSaved();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Restaura el idioma original si no se pulsó Guardar. Lo invoca Cancelar y el
    /// evento Closing de SettingsWindow (X o Esc) para que ambas rutas sean idénticas.
    /// Los archivos generados en locales\ se conservan en disco para uso posterior.
    /// </summary>
    public void RevertIfNotSaved()
    {
        // Se cancela cualquier traducción de UI en curso incluso si ya se Guardó antes.
        CancelUiTranslation();
        if (_savedExplicitly || _revertApplied)
        {
            return;
        }

        _revertApplied = true;
        if (!string.IsNullOrWhiteSpace(_originalUiLanguage))
        {
            _localization.SetLanguage(_originalUiLanguage);
        }
    }

    /// <summary>Restaura los atajos de fábrica; Guardar es quien los persiste.</summary>
    [RelayCommand]
    private void RestoreDefaultHotkeys()
    {
        var defaults = Defaults.CreateAppSettings().Hotkeys;
        TranslateSelectionHotkey = defaults.TranslateSelection;
        ToggleWindowHotkey = defaults.ToggleWindow;
        DoubleCopyEnabled = defaults.DoubleCopyEnabled;
        DoubleCopyIntervalMs = defaults.DoubleCopyIntervalMs;
        RestoreClipboard = defaults.RestoreClipboard;
        UseClipboardFallback = defaults.UseClipboardFallback;
        ConnectionMessage = Loc.Get("Settings.RestoreDefaultHotkeysDone");
    }

    [RelayCommand]
    private async Task ListModelsAsync()
    {
        IsTestingConnection = true;
        SetConnection("Settings.ListModelsProgress");
        try
        {
            // El proveedor lee la configuración del servicio; se guardan los cambios del formulario primero.
            await SaveCoreAsync(persistUiLanguage: false);
            var provider = _providers.Get(_settings.Current.Provider.Name);
            var models = await provider.ListModelsAsync();
            AvailableModels.Clear();
            foreach (var item in models)
            {
                AvailableModels.Add(item);
            }

            ConnectionMessage = models.Count == 0
                ? Loc.Get("Settings.ListModelsEmpty")
                : Loc.Get("Settings.ListModelsCount", models.Count);
            _lastConnectionMessage = null;
        }
        catch (TranslationException exception)
        {
            _logger.Warn($"models list failed: {exception.Message}");
            ConnectionMessage = exception.Message;
            _lastConnectionMessage = exception.Message;
        }
        catch (Exception exception)
        {
            _logger.Error("models list failed unexpectedly.", exception);
            ConnectionMessage = Loc.Get("Settings.ConnectionFailed", exception.Message);
            _lastConnectionMessage = exception.Message;
        }
        finally
        {
            IsTestingConnection = false;
        }
    }

    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        IsTestingConnection = true;
        SetConnection("Settings.TestConnectionProgress");
        _logger.Info("connection test mode=real translation with selected model");
        try
        {
            await SaveCoreAsync(persistUiLanguage: false);
            if (string.IsNullOrWhiteSpace(Model))
            {
                ConnectionMessage = Loc.Get("Settings.TestConnectionRequiresModel");
                return;
            }

            var provider = _providers.Get(_settings.Current.Provider.Name);
            var models = await provider.ListModelsAsync();
            AvailableModels.Clear();
            foreach (var item in models)
            {
                AvailableModels.Add(item);
            }

            var languages = _settings.Current.Languages;
            var target = string.Equals(languages.Primary, "en", StringComparison.OrdinalIgnoreCase)
                ? languages.Secondary
                : languages.Primary;
            var prompt = new TranslationPrompt(
                $"Traduce el texto del usuario al idioma {target}. Devuelve solo la traducción, sin explicaciones.",
                "Hello");

            var translated = new StringBuilder();
            await foreach (var fragment in provider.StreamTranslationAsync(prompt, Model.Trim()))
            {
                translated.Append(fragment);
            }

            _logger.Info(
                $"connection test ok model={LogSanitizer.SingleLine(Model)} target={target} " +
                $"result={LogSanitizer.DescribeText(translated.ToString())}");
            ConnectionMessage = Loc.Get("Settings.TestConnectionSuccess", translated.ToString());
            _lastConnectionMessage = null;
        }
        catch (TranslationException exception)
        {
            _logger.Warn($"connection test failed: {exception.Message}");
            ConnectionMessage = exception.Message;
            _lastConnectionMessage = exception.Message;
        }
        catch (Exception exception)
        {
            _logger.Error("connection test failed unexpectedly.", exception);
            ConnectionMessage = Loc.Get("Settings.ConnectionFailed", exception.Message);
            _lastConnectionMessage = exception.Message;
        }
        finally
        {
            IsTestingConnection = false;
        }
    }

    [RelayCommand]
    private async Task TranslateUiAsync()
    {
        if (_uiTranslationService is null)
        {
            UiTranslationMessage = Loc.Get("Settings.UiTranslationError", Loc.Get("Settings.UiTranslationRequiresModel"));
            return;
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            UiTranslationMessage = Loc.Get("Settings.UiTranslationRequiresModel");
            return;
        }

        var cancellation = new CancellationTokenSource();
        _uiTranslationCancellation = cancellation;
        _uiTranslationBaseText = Loc.Get("Settings.TranslatingUi");
        IsTranslatingUi = true;
        var progress = new Progress<string>(line => UiThread.Post(() => SetUiTranslationProgress(line)));
        StartUiSpinner();

        string? finalMessage = null;
        try
        {
            // El proveedor necesita Endpoint/Model/ApiKey actualizados, pero la
            // traducción de la UI es solo una previsualización hasta pulsar Guardar.
            await SaveCoreAsync(persistUiLanguage: false);
            var report = await _uiTranslationService.GenerateTranslationAsync(
                UiTranslationTarget, cancellation.Token, progress);
            RefreshUiLanguages(report.LanguageCode);
            _localization.SetLanguage(report.LanguageCode);
            finalMessage = Loc.Get(
                "Settings.UiTranslationSuccess",
                report.LanguageCode, report.TranslatedKeys, report.TotalKeys, report.FilePath);
        }
        catch (OperationCanceledException)
        {
            finalMessage = Loc.Get("Errors.Cancelled");
        }
        catch (Exception exception)
        {
            _logger.Warn($"ui translation failed: {exception.Message}");
            finalMessage = Loc.Get("Settings.UiTranslationError", exception.Message);
        }
        finally
        {
            // Detener antes de asignar el mensaje final evita que un callback en vuelo
            // vuelva a añadir la barra animada sobre el resultado o el error.
            StopUiSpinner();
            IsTranslatingUi = false;
            Interlocked.Exchange(ref _uiTranslationCancellation, null)?.Dispose();
        }

        if (finalMessage is not null)
        {
            UiTranslationMessage = finalMessage;
        }
    }

    [RelayCommand]
    private async Task OpenUiJsonAsync()
    {
        try
        {
            var file = await _localization.EnsureEditableFileAsync(SelectedUiLanguage);
            HasUiOverride = _localization.HasCustomOverride(SelectedUiLanguage);
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            }
        }
        catch (Exception exception)
        {
            _logger.Warn($"open ui json failed: {exception.Message}");
            UiTranslationMessage = Loc.Get("Settings.OpenJsonError", exception.Message);
        }
    }

    [RelayCommand]
    private void OpenLocalesFolder()
    {
        try
        {
            Directory.CreateDirectory(LocalesFolder);
            if (OperatingSystem.IsWindows())
            {
                Process.Start("explorer.exe", LocalesFolder);
            }
        }
        catch (Exception exception)
        {
            _logger.Warn($"open locales folder failed: {exception.Message}");
            UiTranslationMessage = Loc.Get("Settings.OpenFolderError", exception.Message);
        }
    }

    [RelayCommand]
    private void ResetUiOverride()
    {
        var language = SelectedUiLanguage;
        if (!_localization.DeleteOverride(language))
        {
            return;
        }

        RefreshUiLanguages(language);
        UiTranslationMessage = Loc.Get("Settings.ResetOverrideDone", language);
    }

    partial void OnThemeChanged(ThemeMode value)
        => SelectedTheme = _themeChoices.FirstOrDefault(choice => choice.Value == value);

    partial void OnSelectedThemeChanged(ThemeChoice? value)
    {
        if (value is not null)
        {
            Theme = value.Value;
        }
    }

    partial void OnPlacementChanged(WindowPlacement value)
        => SelectedPlacement = _placementChoices.FirstOrDefault(choice => choice.Value == value);

    partial void OnSelectedPlacementChanged(PlacementChoice? value)
    {
        if (value is not null)
        {
            Placement = value.Value;
        }
    }

    partial void OnAvailableLanguageCodesChanged(string value) => RefreshLanguageOptions(value);

    partial void OnPrimaryLanguageChanged(string value) => EnsureLanguageOption(value);

    partial void OnSecondaryLanguageChanged(string value) => EnsureLanguageOption(value);

    partial void OnSelectedUiLanguageChanged(string value)
    {
        HasUiOverride = _localization.HasCustomOverride(value);
        if (!string.IsNullOrWhiteSpace(value) &&
            UiLanguages.Any(lang => string.Equals(lang, value, StringComparison.OrdinalIgnoreCase)))
        {
            _localization.SetLanguage(value);
        }
    }

    private void RefreshLanguageOptions(string value)
    {
        var options = LanguageSettings.Parse(value)
            .Concat([PrimaryLanguage, SecondaryLanguage])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        LanguageOptions.Clear();
        foreach (var option in options)
        {
            LanguageOptions.Add(option);
        }

        var invalid = value.Split(
                [',', ';', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(part => !LanguageSettings.IsValidCode(part))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _lastInvalidCodes = invalid.Length == 0 ? null : string.Join(", ", invalid);
        LanguageValidationMessage = _lastInvalidCodes is null
            ? string.Empty
            : Loc.Get("Settings.InvalidLanguageCodes", _lastInvalidCodes);
    }

    private void RefreshUiLanguages(string? preferred)
    {
        var languages = _localization.AvailableLanguages;
        UiLanguages.Clear();
        foreach (var language in languages)
        {
            UiLanguages.Add(language);
        }

        var selected = languages.FirstOrDefault(lang =>
            string.Equals(lang, preferred, StringComparison.OrdinalIgnoreCase)) ?? languages[0];
        SelectedUiLanguage = selected;
        HasUiOverride = _localization.HasCustomOverride(selected);
    }

    private void EnsureLanguageOption(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) &&
            !LanguageOptions.Any(existing => string.Equals(existing, value, StringComparison.OrdinalIgnoreCase)))
        {
            LanguageOptions.Add(value);
        }
    }

    private void SetConnection(string key)
    {
        _lastConnectionMessage = null;
        ConnectionMessage = Loc.Get(key);
    }

    private static string[] BuildUiSweepFrames()
    {
        var frames = new List<string>();
        for (var position = 0; position <= UiSweepCells - UiSweepWidth; position++)
        {
            frames.Add(RenderUiSweepFrame(position));
        }

        for (var position = UiSweepCells - UiSweepWidth - 1; position >= 1; position--)
        {
            frames.Add(RenderUiSweepFrame(position));
        }

        return frames.ToArray();
    }

    private static string RenderUiSweepFrame(int position)
    {
        var cells = new char[UiSweepCells];
        Array.Fill(cells, '░');
        cells[position] = '▓';
        cells[position + 1] = '▓';
        return new string(cells);
    }

    private string CurrentUiSweepFrame => UiSweepFrames[_uiSpinnerFrame % UiSweepFrames.Length];

    private void SetUiTranslationProgress(string line)
    {
        if (!_uiSpinnerActive || !IsTranslatingUi)
        {
            UiTranslationMessage = line;
            return;
        }

        _uiTranslationBaseText = line;
        RenderUiSpinner();
    }

    /// <summary>Arranca el barrido TUI (~100 ms) junto al progreso de traducción de la interfaz.</summary>
    private void StartUiSpinner()
    {
        StopUiSpinner();
        _uiSpinnerActive = true;
        _uiSpinnerFrame = 0;
        RenderUiSpinner();

        var generation = Interlocked.Increment(ref _uiSpinnerGeneration);
        _uiSpinnerTimer = new Timer(_ =>
        {
            if (Volatile.Read(ref _uiSpinnerGeneration) != generation)
            {
                return;
            }

            UiThread.Post(() =>
            {
                if (Volatile.Read(ref _uiSpinnerGeneration) != generation)
                {
                    return;
                }

                _uiSpinnerFrame++;
                RenderUiSpinner();
            });
        }, null, UiSpinnerIntervalMs, UiSpinnerIntervalMs);
    }

    /// <summary>Libera el temporizador; los callbacks en vuelo se ignoran por generación.</summary>
    private void StopUiSpinner()
    {
        Interlocked.Increment(ref _uiSpinnerGeneration);
        Interlocked.Exchange(ref _uiSpinnerTimer, null)?.Dispose();
        _uiSpinnerActive = false;
    }

    private void CancelUiTranslation()
    {
        StopUiSpinner();
        try
        {
            _uiTranslationCancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // La traducción ya finalizó y liberó su CancellationTokenSource.
        }
    }

    private void RenderUiSpinner()
    {
        if (!_uiSpinnerActive)
        {
            return;
        }

        UiTranslationMessage = $"{_uiTranslationBaseText} {CurrentUiSweepFrame}";
    }

    private void RefreshLocalizedText()
    {
        foreach (var choice in _themeChoices)
        {
            choice.RefreshLabel();
        }

        foreach (var choice in _placementChoices)
        {
            choice.RefreshLabel();
        }

        OnPropertyChanged(nameof(Themes));
        OnPropertyChanged(nameof(Placements));
        OnPropertyChanged(nameof(SelectedTheme));
        OnPropertyChanged(nameof(SelectedPlacement));
        OnPropertyChanged(nameof(LocalesFolder));
        OnPropertyChanged(nameof(AboutVersionText));
        ConnectionMessage = _lastConnectionMessage is null
            ? ConnectionMessage
            : Loc.Get("Settings.ConnectionFailed", _lastConnectionMessage);
        LanguageValidationMessage = _lastInvalidCodes is null
            ? string.Empty
            : Loc.Get("Settings.InvalidLanguageCodes", _lastInvalidCodes);
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start("explorer.exe", _paths.Root);
        }
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        Directory.CreateDirectory(LogsFolder);
        if (OperatingSystem.IsWindows())
        {
            Process.Start("explorer.exe", LogsFolder);
        }
    }

    [RelayCommand]
    private void OpenGitHub()
    {
        try
        {
            Process.Start(new ProcessStartInfo(GitHubUrl) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            _logger.Warn($"open github failed: {exception.Message}");
            ConnectionMessage = Loc.Get("Settings.OpenLinkFailed");
        }
    }
}
