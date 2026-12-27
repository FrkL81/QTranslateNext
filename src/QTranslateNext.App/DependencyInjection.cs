using Microsoft.Extensions.DependencyInjection;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Core.Services;
using QTranslateNext.Infrastructure.Language;
using QTranslateNext.Infrastructure.Localization;
using QTranslateNext.Infrastructure.Platform;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.App.Services;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.App;

/// <summary>Composition root: aquí se conocen las implementaciones concretas.</summary>
internal static class DependencyInjection
{
    public static IServiceProvider Build(
        UserDataPaths paths,
        ISettingsService persistedSettings,
        IAppLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(persistedSettings);

        logger ??= AppLog.Current;

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("El MVP de QTranslateNext requiere Windows 10/11.");
        }

        var useMock = Environment.GetEnvironmentVariable("QTN_MOCK") == "1";
        ISettingsService settings = useMock ? new MockSettingsService(persistedSettings) : persistedSettings;
        ISecretStore secrets = new DpapiSecretStore(paths);

        var providers = new List<ITranslationProvider>();
        if (useMock)
        {
            var mock = new MockProvider
            {
                ChunkDelay = TimeSpan.FromMilliseconds(90),
                ResponseFactory = prompt => MockChunks(prompt.UserText)
            };
            providers.Add(mock);
        }
        else
        {
            providers.Add(new OpenAiCompatibleProvider(settings, secrets, new HttpClient(), logger));
        }

        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddSingleton<IAppLogger>(logger);
        services.AddSingleton(settings);
        services.AddSingleton(secrets);
        services.AddSingleton<IProviderRegistry>(new ProviderRegistry(providers));
        services.AddSingleton<ILocalizationService>(_ => new JsonLocalizationService(paths, settings, logger));
        services.AddSingleton<IUiTranslationService>(sp => new LlmUiTranslationService(
            sp.GetRequiredService<IProviderRegistry>(), settings,
            sp.GetRequiredService<ILocalizationService>(), paths, logger));

        services.AddSingleton<ITerminologyRepository, JsonTerminologyRepository>();
        services.AddSingleton<ITerminologyService, TerminologyService>();
        services.AddSingleton<IProfileRepository, JsonProfileRepository>();
        services.AddSingleton<IPromptRepository, EmbeddedPromptRepository>();
        services.AddSingleton<ILanguageDetector>(sp =>
            new LinguaLanguageDetector(sp.GetRequiredService<ISettingsService>()));
        services.AddSingleton<ILanguageResolver, LanguageResolver>();
        services.AddSingleton<ILanguageFallbackDetector>(sp =>
            new LlmLanguageFallbackDetector(
                sp.GetRequiredService<IProviderRegistry>(),
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<IAppLogger>()));
        services.AddSingleton<IPromptBuilder, PromptBuilder>();

        services.AddSingleton<SqliteTranslationStore>(_ => new SqliteTranslationStore(paths.DatabasePath));
        services.AddSingleton<ITranslationCache>(sp => sp.GetRequiredService<SqliteTranslationStore>());
        services.AddSingleton<IHistoryRepository>(sp => sp.GetRequiredService<SqliteTranslationStore>());
        services.AddSingleton<ITranslationOrchestrator, TranslationOrchestrator>();

        services.AddSingleton<IClipboardService, Win32ClipboardService>();
        services.AddSingleton<IKeyboardSimulator, Win32KeyboardSimulator>();
        services.AddSingleton<ICaptureScheduler, TaskCaptureScheduler>();
        services.AddSingleton<DoubleCopyState>();
        services.AddSingleton<IForegroundWindowService, Win32ForegroundWindowService>();
        services.AddSingleton<TargetWindowState>();
        services.AddSingleton<ISelectionCaptureService, Win32SelectionCaptureService>();
        services.AddSingleton<ITextReplacementService, TextReplacementCoordinator>();
        services.AddSingleton<TriggerCoordinator>();
        services.AddSingleton<IHotkeyService, Win32HotkeyService>();
        services.AddSingleton<WindowsStartupService>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();
        services.AddTransient<SettingsViewModel>();

        return services.BuildServiceProvider();
    }

    private static IEnumerable<string> MockChunks(string text)
    {
        const int wordsPerChunk = 12;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            yield return "[traducción simulada]";
            yield break;
        }

        for (var i = 0; i < words.Length; i += wordsPerChunk)
        {
            var count = Math.Min(wordsPerChunk, words.Length - i);
            yield return string.Join(' ', words, i, count) + " ";
        }
    }
}
