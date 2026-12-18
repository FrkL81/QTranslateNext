using System.Text.Json;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Core.Services;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Tests.Fakes;
using CoreWindowState = QTranslateNext.Core.Models.WindowState;

namespace QTranslateNext.Tests.App;

public class MainWindowViewModelTests
{
    [Fact]
    public async Task AutoTarget_IsSentAsNull_AndResolvedPairIsShown()
    {
        var settings = new FakeSettingsService();
        var detector = new DelegateDetector(text =>
            text.Contains("Hello", StringComparison.OrdinalIgnoreCase)
                ? new LanguageDetection("en", 0.97)
                : new LanguageDetection("es", 0.96));
        var orchestrator = new ResolvingOrchestrator(new LanguageResolver(detector, settings));
        var logger = new RecordingLogger();
        var viewModel = CreateViewModel(settings, orchestrator, detector, logger);

        viewModel.SourceText = "Hello world";
        await viewModel.TranslateCommand.ExecuteAsync(null);

        Assert.Equal("auto", viewModel.SourceLanguage);
        Assert.Equal("auto", viewModel.TargetLanguage);
        Assert.Null(orchestrator.LastRequest!.TargetLanguage);
        Assert.Equal("en → es", viewModel.ResolvedLanguagePair);
        Assert.Contains("Completado (en → es)", viewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("source=en target=es confidence=0.970", logger.Lines.Last(), StringComparison.Ordinal);

        viewModel.SourceText = "Hola mundo";
        await viewModel.TranslateCommand.ExecuteAsync(null);

        Assert.Null(orchestrator.LastRequest.TargetLanguage);
        Assert.Equal("es → en", viewModel.ResolvedLanguagePair);
    }

    [Fact]
    public void SwapLanguages_UsesConfiguredPrimaryInsteadOfHardcodedSpanish()
    {
        var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
        {
            Languages = new LanguageSettings("fr", "en")
        });
        var viewModel = CreateViewModel(settings, new ResolvingOrchestrator(
            new LanguageResolver(new FakeLanguageDetector("fr"), settings)));

        viewModel.SourceLanguage = "auto";
        viewModel.TargetLanguage = "auto";
        viewModel.SwapLanguagesCommand.Execute(null);

        Assert.Equal("en", viewModel.SourceLanguage);
        Assert.Equal("fr", viewModel.TargetLanguage);
    }

    [Fact]
    public void LanguageSettings_OldSettingsWithoutAvailableStillDeserialize()
    {
        var json = JsonSerializer.Serialize(Defaults.CreateAppSettings() with
        {
            Languages = new LanguageSettings("es", "en")
        });

        var loaded = JsonSerializer.Deserialize<AppSettings>(json)!;

        Assert.Null(loaded.Languages.Available);
        Assert.Contains("es", loaded.Languages.GetAvailableLanguages(), StringComparer.Ordinal);
        Assert.Contains("en", loaded.Languages.GetAvailableLanguages(), StringComparer.Ordinal);
    }

    [Fact]
    public async Task GeometrySave_DoesNotResetLanguageOrProfile()
    {
        var settings = new FakeSettingsService();
        var viewModel = CreateViewModel(settings, new ResolvingOrchestrator(
            new LanguageResolver(new FakeLanguageDetector("en"), settings)));

        viewModel.TargetLanguage = "fr";
        viewModel.SelectedProfile = "Technical";
        var geometryOnly = settings.Current with
        {
            Ui = settings.Current.Ui with
            {
                Window = new CoreWindowState(600, 400, 10, 20, false)
            }
        };
        await settings.SaveAsync(geometryOnly);

        Assert.Equal("fr", viewModel.TargetLanguage);
        Assert.Equal("Technical", viewModel.SelectedProfile);
    }

    [Fact]
    public async Task ClearCommand_ResetsVisibleStateAndCancelsWork()
    {
        var settings = new FakeSettingsService();
        var orchestrator = new DelayingOrchestrator();
        var viewModel = CreateViewModel(settings, orchestrator);

        viewModel.SourceText = "primero";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.FirstStarted.Task;
        viewModel.HasError = true;
        viewModel.IsFromCache = true;

        await viewModel.ClearCommand.ExecuteAsync(null);
        await running;

        Assert.Equal(string.Empty, viewModel.SourceText);
        Assert.Equal(string.Empty, viewModel.TranslatedText);
        Assert.Equal(string.Empty, viewModel.ErrorMessage);
        Assert.False(viewModel.HasError);
        Assert.False(viewModel.IsFromCache);
        Assert.Equal("Listo", viewModel.StatusText);
        Assert.True(orchestrator.FirstCancelled);
    }

    [Fact]
    public async Task NewTrigger_CancelsPreviousTranslationAndUsesNewText()
    {
        var settings = new FakeSettingsService();
        var orchestrator = new DelayingOrchestrator();
        var viewModel = CreateViewModel(settings, orchestrator);

        viewModel.SourceText = "primero";
        var first = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.FirstStarted.Task;

        var second = viewModel.SetSourceAndTranslate("segundo");
        await orchestrator.SecondCompleted.Task;
        await second;
        await first;

        Assert.True(orchestrator.FirstCancelled);
        Assert.Equal(["primero", "segundo"], orchestrator.SeenTexts);
        Assert.Equal("segundo", viewModel.SourceText);
        Assert.Contains("Completado", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void LanguageSettings_ParseNormalizesConfiguredList()
    {
        var languages = LanguageSettings.Parse("es, en, pt-BR, zh-Hans, BAD_CODE, es");

        Assert.Equal(["es", "en", "pt-BR", "zh-Hans"], languages);
    }

    [Fact]
    public void LanguageSettings_ValueEqualityIgnoresInstanceAndCase()
    {
        var first = new LanguageSettings("es", "en", ["es", "en", "pt-BR"]);
        var second = new LanguageSettings("ES", "EN", ["ES", "EN", "PT-BR"]);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, new LanguageSettings("es", "fr", ["es", "fr", "pt-BR"]));
    }

    [Fact]
    public async Task SettingsChanged_NeverLeavesLanguageSelectorsNull()
    {
        var settings = new FakeSettingsService();
        var viewModel = CreateViewModel(settings, new ResolvingOrchestrator(
            new LanguageResolver(new FakeLanguageDetector("en"), settings)));
        viewModel.SourceLanguage = "en";
        viewModel.TargetLanguage = "fr";

        // Misma configuración en otra instancia: no debe refrescar nada.
        await settings.SaveAsync(settings.Current with
        {
            Languages = new LanguageSettings("es", "en", Defaults.DefaultLanguages)
        });
        Assert.Equal("en", viewModel.SourceLanguage);
        Assert.Equal("fr", viewModel.TargetLanguage);

        // Configuración distinta: el Clear() del binding no puede dejar null.
        await settings.SaveAsync(settings.Current with
        {
            Languages = new LanguageSettings("de", "ja", ["de", "ja"])
        });
        Assert.Equal("en", viewModel.SourceLanguage);
        Assert.Equal("fr", viewModel.TargetLanguage);
        Assert.Contains("de", viewModel.LanguageOptions);
        Assert.Contains("ja", viewModel.LanguageOptions);
        Assert.Contains("en", viewModel.LanguageOptions);
        Assert.Contains("fr", viewModel.LanguageOptions);
    }

    [Fact]
    public async Task ExternalCaptureResetsToAuto_ButManualTranslationKeepsLanguages()
    {
        var settings = new FakeSettingsService();
        var orchestrator = new ResolvingOrchestrator(new LanguageResolver(
            new FakeLanguageDetector("en"), settings));
        var viewModel = CreateViewModel(settings, orchestrator);
        viewModel.SourceLanguage = "en";
        viewModel.TargetLanguage = "fr";
        viewModel.SourceText = "Hello";

        await viewModel.TranslateCommand.ExecuteAsync(null);

        Assert.Equal("en", orchestrator.LastRequest!.SourceLanguage);
        Assert.Equal("fr", orchestrator.LastRequest.TargetLanguage);
        Assert.Equal("en", viewModel.SourceLanguage);
        Assert.Equal("fr", viewModel.TargetLanguage);

        await viewModel.SetSourceAndTranslate("Hola");

        Assert.Equal("auto", viewModel.SourceLanguage);
        Assert.Equal("auto", viewModel.TargetLanguage);
        Assert.Equal("auto", orchestrator.LastRequest!.SourceLanguage);
        Assert.Null(orchestrator.LastRequest.TargetLanguage);
    }

    [Fact]
    public async Task HistoryViewModel_UsesConfiguredLanguagesAndPreservesFilter()
    {
        var settings = new FakeSettingsService();
        var history = new HistoryViewModel(new InMemoryHistory(), new InMemoryCache(), settings);

        Assert.Contains("pt-BR", history.LanguageOptions);
        history.LanguageFilter = "ja";

        await settings.SaveAsync(settings.Current with
        {
            Languages = new LanguageSettings("fr", "ja", ["fr", "ja", "de"])
        });

        Assert.Contains("de", history.LanguageOptions);
        Assert.Contains("ja", history.LanguageOptions);
        Assert.DoesNotContain("pt-BR", history.LanguageOptions);
        Assert.Equal("ja", history.LanguageFilter);
    }

    [Fact]
    public async Task CanReplaceNow_RequiresCapturedTargetAndFinishedTranslation()
    {
        var settings = new FakeSettingsService();
        var replacement = new FakeTextReplacementService { CanReplace = true };
        var viewModel = CreateViewModel(
            settings,
            new ResolvingOrchestrator(new LanguageResolver(new FakeLanguageDetector("en"), settings)),
            replacement: replacement);

        // Manual translation does not capture an external window.
        viewModel.SourceText = "Hola";
        await viewModel.TranslateCommand.ExecuteAsync(null);
        Assert.False(viewModel.CanReplaceNow);

        // External capture records the target before translating.
        await viewModel.SetSourceAndTranslate("Hello");
        Assert.True(viewModel.HasReplacementTarget);
        Assert.True(viewModel.CanReplaceNow);
    }

    [Fact]
    public async Task ClearCommand_DisablesReplacementAndClearsTarget()
    {
        var settings = new FakeSettingsService();
        var replacement = new FakeTextReplacementService { CanReplace = true };
        var viewModel = CreateViewModel(
            settings,
            new ResolvingOrchestrator(new LanguageResolver(new FakeLanguageDetector("en"), settings)),
            replacement: replacement);

        await viewModel.SetSourceAndTranslate("Hello");
        Assert.True(viewModel.CanReplaceNow);

        await viewModel.ClearCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasReplacementTarget);
        Assert.False(viewModel.CanReplaceNow);
        Assert.Equal(1, replacement.ClearCalls);
    }

    [Fact]
    public async Task ReplaceCommand_HidesWindowAndClearsTargetOnSuccess()
    {
        var settings = new FakeSettingsService();
        var replacement = new FakeTextReplacementService { CanReplace = true };
        var viewModel = CreateViewModel(
            settings,
            new ResolvingOrchestrator(new LanguageResolver(new FakeLanguageDetector("en"), settings)),
            replacement: replacement);
        await viewModel.SetSourceAndTranslate("Hello");
        var hides = 0;
        viewModel.HideWindowRequested += (_, _) => hides++;

        await viewModel.ReplaceCommand.ExecuteAsync(null);

        Assert.Equal(["Traducción"], replacement.ReplacedTexts);
        Assert.NotNull(replacement.LastHideCallback);
        replacement.LastHideCallback!();
        Assert.Equal(1, hides);
        Assert.Equal("Texto reemplazado", viewModel.StatusText);
        Assert.False(viewModel.HasReplacementTarget);
        Assert.False(viewModel.CanReplaceNow);
    }

    [Fact]
    public async Task ReplaceCommand_KeepsTargetAndShowsWarningOnFailure()
    {
        var settings = new FakeSettingsService();
        var replacement = new FakeTextReplacementService { CanReplace = true, Result = false };
        var viewModel = CreateViewModel(
            settings,
            new ResolvingOrchestrator(new LanguageResolver(new FakeLanguageDetector("en"), settings)),
            replacement: replacement);
        await viewModel.SetSourceAndTranslate("Hello");

        await viewModel.ReplaceCommand.ExecuteAsync(null);

        Assert.Equal("No se pudo reemplazar en la aplicación de origen", viewModel.StatusText);
        Assert.True(viewModel.HasReplacementTarget);
        Assert.True(viewModel.CanReplaceNow);
    }

    private static MainWindowViewModel CreateViewModel(
        FakeSettingsService settings,
        ITranslationOrchestrator orchestrator,
        ILanguageDetector? detector = null,
        IAppLogger? logger = null,
        ITextReplacementService? replacement = null)
    {
        var history = new HistoryViewModel(new InMemoryHistory(), new InMemoryCache(), settings);
        return new MainWindowViewModel(
            orchestrator,
            settings,
            new FakeClipboard(),
            history,
            detector ?? new FakeLanguageDetector("en"),
            logger ?? new RecordingLogger(),
            replacement);
    }

    private sealed class DelegateDetector(Func<string, LanguageDetection> detect) : ILanguageDetector
    {
        public LanguageDetection Detect(string text) => detect(text);
    }

    private sealed class DelayingOrchestrator : ITranslationOrchestrator
    {
        private int _calls;

        public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> SeenTexts { get; } = [];
        public bool FirstCancelled { get; private set; }

        public async Task<TranslationResult> TranslateAsync(
            TranslationRequest request,
            IProgress<string>? partial = null,
            CancellationToken cancellationToken = default)
        {
            var call = Interlocked.Increment(ref _calls);
            SeenTexts.Add(request.Text);
            if (call == 1)
            {
                FirstStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    FirstCancelled = true;
                    throw;
                }
            }

            SecondCompleted.TrySetResult();
            return new TranslationResult(
                "Traducción",
                request.Text,
                "en",
                request.TargetLanguage ?? "es",
                request.ProfileName,
                "Mock",
                "mock-model",
                new string('b', 64),
                DateTime.UtcNow,
                false);
        }
    }

    private sealed class ResolvingOrchestrator(ILanguageResolver resolver) : ITranslationOrchestrator
    {
        public TranslationRequest? LastRequest { get; private set; }

        public Task<TranslationResult> TranslateAsync(
            TranslationRequest request,
            IProgress<string>? partial = null,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            var pair = resolver.Resolve(request.Text, request.SourceLanguage, request.TargetLanguage);
            partial?.Report("Traducción");
            return Task.FromResult(new TranslationResult(
                "Traducción",
                request.Text,
                pair.Source,
                pair.Target,
                request.ProfileName,
                "Mock",
                "mock-model",
                new string('a', 64),
                DateTime.UtcNow,
                false));
        }
    }
}
