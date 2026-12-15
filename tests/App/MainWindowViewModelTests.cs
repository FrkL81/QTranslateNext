using System.Text.Json;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Core.Services;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Tests.Fakes;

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
    public void LanguageSettings_ParseNormalizesConfiguredList()
    {
        var languages = LanguageSettings.Parse("es, en, pt-BR, zh-Hans, BAD_CODE, es");

        Assert.Equal(["es", "en", "pt-BR", "zh-Hans"], languages);
    }

    private static MainWindowViewModel CreateViewModel(
        FakeSettingsService settings,
        ITranslationOrchestrator orchestrator,
        ILanguageDetector? detector = null,
        IAppLogger? logger = null)
    {
        var history = new HistoryViewModel(new InMemoryHistory(), new InMemoryCache());
        return new MainWindowViewModel(
            orchestrator,
            settings,
            new FakeClipboard(),
            history,
            detector ?? new FakeLanguageDetector("en"),
            logger ?? new RecordingLogger());
    }

    private sealed class DelegateDetector(Func<string, LanguageDetection> detect) : ILanguageDetector
    {
        public LanguageDetection Detect(string text) => detect(text);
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
