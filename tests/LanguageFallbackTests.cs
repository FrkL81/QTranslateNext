using System.Text.Json;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Core.Services;
using QTranslateNext.Infrastructure.Language;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests;

/// <summary>Pruebas del hito I1: fallback de detección por LLM y formato "auto".</summary>
public class LanguageFallbackTests
{
    private static readonly TranslationRequest AutoRequest = new("Hola", "auto", null, "Standard");

    [Fact]
    public async Task LocalDetectionSucceeds_FallbackDetectorIsNotCalled()
    {
        var fallback = new FakeFallbackDetector("fr");
        var (orchestrator, provider, _) = Create(fallback, "es");
        provider.EnqueueChunks("Hello");

        var result = await orchestrator.TranslateAsync(AutoRequest);

        Assert.Equal(0, fallback.Calls);
        Assert.Equal("es", result.SourceLanguage);
        Assert.Equal("en", result.TargetLanguage);
    }

    [Fact]
    public async Task UnknownWithFallbackEnabled_DetectsEsAndRetargetsToEn()
    {
        var fallback = new FakeFallbackDetector("es");
        var (orchestrator, provider, _) = Create(fallback, "unknown", UseLlmDetectionFallback: true);
        provider.EnqueueChunks("Hello");

        var result = await orchestrator.TranslateAsync(AutoRequest);

        Assert.Equal(1, fallback.Calls);
        Assert.Equal("es", result.SourceLanguage);
        Assert.Equal("en", result.TargetLanguage);
        Assert.Equal("Hello", result.TranslatedText);
    }

    [Fact]
    public async Task UnknownWithFallbackDisabled_DoesNotCallFallback()
    {
        var fallback = new FakeFallbackDetector("es");
        var (orchestrator, provider, _) = Create(fallback, "unknown", UseLlmDetectionFallback: false);
        provider.EnqueueChunks("Hello");

        var result = await orchestrator.TranslateAsync(AutoRequest);

        Assert.Equal(0, fallback.Calls);
        Assert.Equal("unknown", result.SourceLanguage);
        Assert.Equal("es", result.TargetLanguage);
    }

    [Fact]
    public async Task FallbackThrowsTranslationException_TranslationContinues()
    {
        var fallback = new FakeFallbackDetector("es") { Exception = new TranslationException(TranslationErrorKind.Network, "sin modelo") };
        var (orchestrator, provider, _) = Create(fallback, "unknown");
        provider.EnqueueChunks("Hello");

        var result = await orchestrator.TranslateAsync(AutoRequest);

        Assert.Equal(1, fallback.Calls);
        Assert.Equal("Hello", result.TranslatedText);
        Assert.Equal("unknown", result.SourceLanguage);
    }

    [Fact]
    public async Task FallbackCancellation_PropagatesOperationCanceled()
    {
        var fallback = new FakeFallbackDetector("es") { Exception = new OperationCanceledException() };
        var (orchestrator, _, _) = Create(fallback, "unknown");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => orchestrator.TranslateAsync(AutoRequest));
    }

    [Fact]
    public async Task MainWindowViewModel_NeverShowsUnknownInPairOrStatus()
    {
        var settings = new FakeSettingsService();
        var orchestrator = new UnknownOrchestrator();
        var viewModel = new MainWindowViewModel(
            orchestrator, settings, new FakeClipboard(),
            new HistoryViewModel(new InMemoryHistory(), new InMemoryCache(), settings),
            new FakeLanguageDetector("unknown"),
            new RecordingLoggerStub());

        viewModel.SourceText = "Hola";
        await viewModel.TranslateCommand.ExecuteAsync(null);

        Assert.Equal("auto → es", viewModel.ResolvedLanguagePair);
        Assert.Equal("Completado (auto → es)", viewModel.StatusText);
        Assert.DoesNotContain("unknown", viewModel.ResolvedLanguagePair, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unknown", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("es", "es")]
    [InlineData("  pt-BR \n", "pt-BR")]
    [InlineData("```\nfr\n```", "fr")]
    [InlineData("\"zh-Hans\"", "zh-Hans")]
    [InlineData("unknown", null)]
    [InlineData("El idioma es francés", null)]
    [InlineData("This is a long explanation about the detected language", null)]
    [InlineData("es.", null)]
    public void ParseCode_AcceptsOnlyCleanBcp47Codes(string response, string? expected)
        => Assert.Equal(expected, LlmLanguageFallbackDetector.ParseCode(response));

    [Fact]
    public async Task LlmLanguageFallbackDetector_WithMockProvider_ExtractsCodeFromMarkdown()
    {
        var provider = new MockProvider();
        provider.EnqueueChunks("```json\n", "\"fr\"\n", "```");
        var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
        {
            Provider = new ProviderSettings("Mock", "mock-model", null)
        });
        var detector = new LlmLanguageFallbackDetector(new MockProviderRegistry(provider), settings, new RecordingLoggerStub());

        var code = await detector.DetectLanguageCodeAsync(new string('a', 900));

        Assert.Equal("fr", code);
        Assert.Equal(1, provider.CallCount);
        Assert.Equal(500, provider.LastPrompt!.UserText.Length);
    }

    [Fact]
    public void LanguageSettings_ValueEqualityIncludesFallbackAndOldSettingsDeserialize()
    {
        var withFallback = new LanguageSettings("es", "en", ["es", "en"], UseLlmDetectionFallback: true);
        var withoutFallback = new LanguageSettings("es", "en", ["es", "en"], UseLlmDetectionFallback: false);

        Assert.NotEqual(withFallback, withoutFallback);
        Assert.True(withFallback.UseLlmDetectionFallback);

        var legacy = JsonSerializer.Deserialize<AppSettings>("""
            {
              "Languages": { "Primary": "es", "Secondary": "en" },
              "Ui": { "Theme": 0 }
            }
            """)!;

        Assert.True(legacy.Languages.UseLlmDetectionFallback);
        Assert.Null(legacy.Ui.UiLanguage);
    }

    private static (TranslationOrchestrator Orchestrator, MockProvider Provider, FakeSettingsService Settings) Create(
        ILanguageFallbackDetector fallback,
        string localLanguage,
        bool UseLlmDetectionFallback = true)
    {
        var provider = new MockProvider();
        var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
        {
            Provider = new ProviderSettings("Mock", "mock-model", null),
            Languages = Defaults.CreateAppSettings().Languages with
            {
                UseLlmDetectionFallback = UseLlmDetectionFallback
            }
        });
        var resolver = new LanguageResolver(new FakeLanguageDetector(localLanguage), settings);
        var orchestrator = new TranslationOrchestrator(
            new MockProviderRegistry(provider),
            new InMemoryCache(),
            resolver,
            new TerminologyService(new InMemoryTerminologyRepository()),
            new PromptBuilder(new FakePromptRepository()),
            new InMemoryHistory(),
            settings,
            new InMemoryProfileRepository(),
            fallback);
        return (orchestrator, provider, settings);
    }

    private sealed class FakeFallbackDetector(string? code) : ILanguageFallbackDetector
    {
        public int Calls { get; private set; }

        public Exception? Exception { get; set; }

        public Task<string?> DetectLanguageCodeAsync(
            string text,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Exception is not null)
            {
                throw Exception;
            }

            return Task.FromResult(code);
        }
    }

    private sealed class UnknownOrchestrator : ITranslationOrchestrator
    {
        public Task<TranslationResult> TranslateAsync(
            TranslationRequest request,
            IProgress<string>? partial = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new TranslationResult(
                "Hello", request.Text, "unknown", "es", request.ProfileName,
                "Mock", "mock-model", new string('a', 64), DateTime.UtcNow, false));
    }

    private sealed class RecordingLoggerStub : Infrastructure.Diagnostics.IAppLogger
    {
        public string LogDirectory => Path.GetTempPath();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? exception = null) { }
    }
}
