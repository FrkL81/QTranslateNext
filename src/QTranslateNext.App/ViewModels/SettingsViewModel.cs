using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.App.ViewModels;

/// <summary>Entrada legible del desplegable de temas.</summary>
public sealed record ThemeChoice(ThemeMode Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Estado editable de la ventana de ajustes (spec §3.5, H6).</summary>
public partial class SettingsViewModel : ObservableObject
{
    private const string ApiKeySecretName = "OpenAICompatible:ApiKey";

    private readonly ISettingsService _settings;
    private readonly ISecretStore _secrets;
    private readonly IProviderRegistry _providers;
    private readonly UserDataPaths _paths;
    private readonly IAppLogger _logger;
    private readonly string? _originalApiKey;

    public SettingsViewModel(
        ISettingsService settings,
        ISecretStore secrets,
        IProviderRegistry providers,
        UserDataPaths paths,
        IAppLogger? logger = null)
    {
        _settings = settings;
        _secrets = secrets;
        _providers = providers;
        _paths = paths;
        _logger = logger ?? AppLog.Current;
        _originalApiKey = secrets.Get(ApiKeySecretName);
        var informationalVersion = GetType().Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? GetType().Assembly.GetName().Version?.ToString()
            ?? "0.0.0";
        AppVersion = informationalVersion.Split('+')[0];

        var current = settings.Current;
        Endpoint = current.Provider.Endpoint ?? string.Empty;
        Model = current.Provider.Model;
        ApiKey = _originalApiKey ?? string.Empty;
        PrimaryLanguage = current.Languages.Primary;
        SecondaryLanguage = current.Languages.Secondary;
        AvailableLanguageCodes = string.Join(", ", current.Languages.GetAvailableLanguages());
        RefreshLanguageOptions(AvailableLanguageCodes);
        CurrentProfile = current.CurrentProfile;
        Theme = current.Ui.Theme;
        SelectedTheme = Themes.First(choice => choice.Value == Theme);
        CloseToTray = current.Ui.CloseToTray;
        MinimizeToTray = current.Ui.MinimizeToTray;
        StartWithSystem = current.Ui.StartWithSystem;
        StartMinimized = current.Ui.StartMinimized;
        AlwaysOnTop = current.Ui.AlwaysOnTop;
        Placement = current.Ui.Placement;
        AutoCopyResult = current.Ui.AutoCopyResult;
        RememberWindowSize = current.Ui.RememberWindowSize;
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
    [ObservableProperty] private string currentProfile = "Standard";
    [ObservableProperty] private ThemeMode theme;
    [ObservableProperty] private ThemeChoice? selectedTheme;
    [ObservableProperty] private bool closeToTray;
    [ObservableProperty] private bool minimizeToTray;
    [ObservableProperty] private bool startWithSystem;
    [ObservableProperty] private bool startMinimized;
    [ObservableProperty] private bool alwaysOnTop;
    [ObservableProperty] private WindowPlacement placement;
    [ObservableProperty] private bool autoCopyResult;
    [ObservableProperty] private bool rememberWindowSize;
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

    public IReadOnlyList<string> Profiles { get; } =
        ["Standard", "Technical", "Programming", "Academic", "Informal"];

    /// <summary>Orden visible: Oscuro, Claro, Suave (intermedio), Sistema.</summary>
    public IReadOnlyList<ThemeChoice> Themes { get; } =
    [
        new(ThemeMode.Dark, "Oscuro"),
        new(ThemeMode.Light, "Claro"),
        new(ThemeMode.Soft, "Suave (intermedio)"),
        new(ThemeMode.System, "Sistema")
    ];

    public IReadOnlyList<WindowPlacement> Placements { get; } = Enum.GetValues<WindowPlacement>();

    public ObservableCollection<string> AvailableModels { get; } = [];

    public string AppVersion { get; }

    public string AuthorHandle => "FrkL81";

    public string GitHubUrl => "https://github.com/FrkL81";

    public string LogoUri => AppIcons.PngUri;

    public string DataFolder => _paths.Root;

    public string LogsFolder => _logger.LogDirectory;

    public string SecretLocation => _secrets.Location;

    public event EventHandler? Saved;

    public event EventHandler? Closed;

    [RelayCommand]
    private async Task SaveAsync()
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
                ])),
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
                RememberWindowSize = RememberWindowSize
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
        Saved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Solo el botón Guardar cierra la ventana; guardados internos de pruebas no.</summary>
    [RelayCommand]
    private async Task SaveAndCloseAsync()
    {
        await SaveAsync();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Cancel() => Closed?.Invoke(this, EventArgs.Empty);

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
        ConnectionMessage = "Atajos restaurados. Pulsa Guardar para aplicarlos.";
    }

    [RelayCommand]
    private async Task ListModelsAsync()
    {
        IsTestingConnection = true;
        ConnectionMessage = "Consultando modelos…";
        try
        {
            // El proveedor lee la configuración del servicio; se guardan los cambios del formulario primero.
            await SaveAsync();
            var provider = _providers.Get(_settings.Current.Provider.Name);
            var models = await provider.ListModelsAsync();
            AvailableModels.Clear();
            foreach (var item in models)
            {
                AvailableModels.Add(item);
            }

            ConnectionMessage = models.Count == 0
                ? "El proveedor no devolvió modelos."
                : $"{models.Count} modelo(s) disponible(s).";
        }
        catch (TranslationException exception)
        {
            _logger.Warn($"models list failed: {exception.Message}");
            ConnectionMessage = exception.Message;
        }
        catch (Exception exception)
        {
            _logger.Error("models list failed unexpectedly.", exception);
            ConnectionMessage = $"No se pudo conectar: {exception.Message}";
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
        ConnectionMessage = "Probando conexión…";
        _logger.Info("connection test mode=real translation with selected model");
        try
        {
            await SaveAsync();
            if (string.IsNullOrWhiteSpace(Model))
            {
                ConnectionMessage = "Elige o escribe un modelo antes de probar la conexión.";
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
            ConnectionMessage = $"Conexión correcta. Prueba: {translated}";
        }
        catch (TranslationException exception)
        {
            _logger.Warn($"connection test failed: {exception.Message}");
            ConnectionMessage = exception.Message;
        }
        catch (Exception exception)
        {
            _logger.Error("connection test failed unexpectedly.", exception);
            ConnectionMessage = $"No se pudo conectar: {exception.Message}";
        }
        finally
        {
            IsTestingConnection = false;
        }
    }

    partial void OnThemeChanged(ThemeMode value)
        => SelectedTheme = Themes.FirstOrDefault(choice => choice.Value == value);

    partial void OnSelectedThemeChanged(ThemeChoice? value)
    {
        if (value is not null)
        {
            Theme = value.Value;
        }
    }

    partial void OnAvailableLanguageCodesChanged(string value) => RefreshLanguageOptions(value);

    partial void OnPrimaryLanguageChanged(string value) => EnsureLanguageOption(value);

    partial void OnSecondaryLanguageChanged(string value) => EnsureLanguageOption(value);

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
        LanguageValidationMessage = invalid.Length == 0
            ? string.Empty
            : "Códigos ignorados por no ser BCP 47 válidos: " + string.Join(", ", invalid);
    }

    private void EnsureLanguageOption(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) &&
            !LanguageOptions.Any(existing => string.Equals(existing, value, StringComparison.OrdinalIgnoreCase)))
        {
            LanguageOptions.Add(value);
        }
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
            ConnectionMessage = "No se pudo abrir el enlace en el navegador.";
        }
    }
}
