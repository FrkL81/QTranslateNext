using System.Diagnostics;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Core.Services;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests;

/// <summary>Pruebas contractuales obligatorias de contracts.md §6, punto 6.</summary>
public class OrchestratorTests
{
    private static readonly TranslationRequest Request = new(
        "Texto de prueba", "es", null, "Standard");

    [Fact]
    public async Task CacheHit_DoesNotCallProviderAndMarksFromCache()
    {
        var (orchestrator, provider, cache, _) = Create();
        provider.EnqueueChunks("Traducción");

        var first = await orchestrator.TranslateAsync(Request);
        var second = await orchestrator.TranslateAsync(Request);

        Assert.False(first.FromCache);
        Assert.True(second.FromCache);
        Assert.Equal(first.TranslatedText, second.TranslatedText);
        Assert.Equal(1, provider.CallCount);
        Assert.Equal(1, await cache.GetCountAsync());
    }

    [Fact]
    public async Task CacheHit_ResolvesUnderOneHundredMilliseconds()
    {
        var (orchestrator, provider, _, _) = Create();
        provider.EnqueueChunks("Traducción");
        await orchestrator.TranslateAsync(Request);

        // Se mide el mejor de varias lecturas: la primera puede incluir JIT o
        // cambios de hilo del scheduler y no representa una búsqueda en caché.
        var best = long.MaxValue;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var stopwatch = Stopwatch.StartNew();
            var second = await orchestrator.TranslateAsync(Request);
            stopwatch.Stop();

            Assert.True(second.FromCache);
            best = Math.Min(best, stopwatch.ElapsedMilliseconds);
        }

        Assert.True(best < 100,
            $"El acierto de caché tardó {best} ms (mejor de 5 lecturas).");
    }

    [Fact]
    public async Task CacheMiss_StreamsAccumulatedTextAndStoresResult()
    {
        var (orchestrator, provider, cache, _) = Create();
        provider.EnqueueChunks("Uno ", "dos ", "tres");
        var progress = new CollectProgress();

        var result = await orchestrator.TranslateAsync(Request, progress);

        Assert.Equal("Uno dos tres", result.TranslatedText);
        Assert.Equal("Uno dos tres", progress.Updates[^1]);
        Assert.Equal("es", result.SourceLanguage);
        Assert.Equal("en", result.TargetLanguage);
        Assert.Equal("Mock", result.Provider);
        Assert.Equal(64, result.CacheKey.Length);
        Assert.Equal(1, await cache.GetCountAsync());
    }

    [Fact]
    public async Task Cancellation_StopsStreaming()
    {
        var (orchestrator, provider, _, _) = Create();
        provider.EnqueueDelay(TimeSpan.FromSeconds(5), "Nunca llega");
        using var cts = new CancellationTokenSource(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => orchestrator.TranslateAsync(Request, cancellationToken: cts.Token));
    }

    [Fact]
    public async Task RateLimit_IsRetriedOnce()
    {
        var (orchestrator, provider, _, _) = Create();
        provider.EnqueueError(TranslationErrorKind.RateLimit, TimeSpan.FromMilliseconds(1));
        provider.EnqueueChunks("Traducción tras reintento");

        var result = await orchestrator.TranslateAsync(Request);

        Assert.Equal("Traducción tras reintento", result.TranslatedText);
        Assert.Equal(2, provider.CallCount);
    }

    [Fact]
    public async Task ContextLength_TranslatesInParts()
    {
        var (orchestrator, provider, _, _) = Create();
        var request = Request with { Text = "Párrafo uno\n\nPárrafo dos" };
        provider.EnqueueError(TranslationErrorKind.ContextLength);
        provider.EnqueueChunks("Parte uno");
        provider.EnqueueChunks("Parte dos");

        var result = await orchestrator.TranslateAsync(request);

        Assert.Equal("Parte uno\n\nParte dos", result.TranslatedText);
        Assert.Equal(3, provider.CallCount);
    }

    [Fact]
    public async Task Auth_IsNotRetried()
    {
        var (orchestrator, provider, _, _) = Create();
        provider.EnqueueError(TranslationErrorKind.Auth);

        var exception = await Assert.ThrowsAsync<TranslationException>(
            () => orchestrator.TranslateAsync(Request));

        Assert.Equal(TranslationErrorKind.Auth, exception.Kind);
        Assert.Equal(1, provider.CallCount);
    }

    [Fact]
    public async Task SaveTranslationsFalse_DoesNotUseCache()
    {
        var settings = Defaults.CreateAppSettings() with
        {
            Provider = new ProviderSettings("Mock", "mock-model", null),
            Storage = new StorageSettings(false, 10000)
        };
        var (orchestrator, provider, cache, _) = Create(settings);
        provider.EnqueueChunks("A");
        provider.EnqueueChunks("B");

        await orchestrator.TranslateAsync(Request);
        var second = await orchestrator.TranslateAsync(Request);

        Assert.False(second.FromCache);
        Assert.Equal(2, provider.CallCount);
        Assert.Equal(0, await cache.GetCountAsync());
    }

    [Fact]
    public async Task FallbackProvider_IsUsedAfterRetryIsExhausted()
    {
        var settings = Defaults.CreateAppSettings() with
        {
            Provider = new ProviderSettings("Mock", "mock-model", null),
            Errors = new ErrorSettings(true, 30, "Fallback", 8000)
        };
        var primary = new MockProvider { Name = "Mock" };
        primary.EnqueueError(TranslationErrorKind.Network);
        primary.EnqueueError(TranslationErrorKind.Network);
        var fallback = new MockProvider { Name = "Fallback" };
        fallback.EnqueueChunks("Traducción alternativa");

        var registry = new MockProviderRegistry(primary, fallback);
        var cache = new InMemoryCache();
        var orchestrator = Build(registry, cache, new FakeSettingsService(settings));

        var result = await orchestrator.TranslateAsync(Request);

        Assert.Equal("Traducción alternativa", result.TranslatedText);
        Assert.Equal("Fallback", result.Provider);
        Assert.Equal(2, primary.CallCount);
        Assert.Equal(1, fallback.CallCount);
    }

    private static (TranslationOrchestrator Orchestrator, MockProvider Provider, InMemoryCache Cache, FakeSettingsService Settings) Create(
        AppSettings? settings = null)
    {
        var provider = new MockProvider();
        var cache = new InMemoryCache();
        var settingsService = new FakeSettingsService(settings ?? Defaults.CreateAppSettings() with
        {
            Provider = new ProviderSettings("Mock", "mock-model", null)
        });
        return (Build(new MockProviderRegistry(provider), cache, settingsService), provider, cache, settingsService);
    }

    private static TranslationOrchestrator Build(
        IProviderRegistry registry,
        ITranslationCache cache,
        ISettingsService settings)
    {
        var detector = new FakeLanguageDetector("es");
        var resolver = new LanguageResolver(detector, settings);
        var termRepository = new InMemoryTerminologyRepository();
        var terms = new TerminologyService(termRepository);
        var prompts = new PromptBuilder(new FakePromptRepository());

        return new TranslationOrchestrator(
            registry, cache, resolver, terms, prompts,
            new InMemoryHistory(), settings, new InMemoryProfileRepository());
    }

    private sealed class CollectProgress : IProgress<string>
    {
        public List<string> Updates { get; } = [];

        public void Report(string value) => Updates.Add(value);
    }
}
