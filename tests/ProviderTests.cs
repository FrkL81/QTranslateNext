using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Language;
using QTranslateNext.Infrastructure.Platform;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests;

public class ProviderTests
{
    private static readonly TranslationPrompt Prompt =
        new("Eres un traductor. Devuelve solo la traducción.", "Hola mundo");

    [Fact]
    public async Task Streaming_YieldsSseFragmentsAndSendsExpectedRequest()
    {
        var (provider, handler, _) = CreateProvider();
        handler.EnqueueSse(
            "{\"choices\":[{\"delta\":{\"content\":\"Hello \"},\"finish_reason\":null}]}",
            "{\"choices\":[{\"delta\":{\"content\":\"world\"},\"finish_reason\":\"stop\"}]}");
        var chunks = new List<string>();

        await foreach (var chunk in provider.StreamTranslationAsync(Prompt, "modelo-x"))
        {
            chunks.Add(chunk);
        }

        Assert.Equal("Hello world", string.Concat(chunks));
        using var body = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal("modelo-x", body.RootElement.GetProperty("model").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("messages").GetArrayLength());
        Assert.Equal("Bearer", handler.LastRequest!.Headers.Authorization!.Scheme);
        Assert.Equal("clave-prueba", handler.LastRequest.Headers.Authorization.Parameter);
        Assert.EndsWith("/v1/chat/completions", handler.LastRequest.RequestUri!.ToString());
    }

    [Fact]
    public async Task RateLimit_MapsStatusAndRetryAfter()
    {
        var (provider, handler, _) = CreateProvider();
        handler.EnqueueResponse(
            HttpStatusCode.TooManyRequests,
            "{\"error\":{\"message\":\"rate limited\"}}",
            header: ("Retry-After", "2"));

        var exception = await Assert.ThrowsAsync<TranslationException>(
            async () => { await foreach (var _ in provider.StreamTranslationAsync(Prompt, "modelo-x")) { } });

        Assert.Equal(TranslationErrorKind.RateLimit, exception.Kind);
        Assert.Equal(TimeSpan.FromSeconds(2), exception.RetryAfter);
    }

    [Fact]
    public async Task Unauthorized_MapsAuth()
    {
        var (provider, handler, _) = CreateProvider();
        handler.EnqueueResponse(HttpStatusCode.Unauthorized, "{\"error\":{\"message\":\"bad key\"}}");

        var exception = await Assert.ThrowsAsync<TranslationException>(
            async () => { await foreach (var _ in provider.StreamTranslationAsync(Prompt, "modelo-x")) { } });

        Assert.Equal(TranslationErrorKind.Auth, exception.Kind);
    }

    [Fact]
    public async Task FinishReasonLength_MapsContextLength()
    {
        var (provider, handler, _) = CreateProvider();
        handler.EnqueueSse(
            "{\"choices\":[{\"delta\":{\"content\":\"parcial\"},\"finish_reason\":\"length\"}]}");

        var exception = await Assert.ThrowsAsync<TranslationException>(
            async () => { await foreach (var _ in provider.StreamTranslationAsync(Prompt, "modelo-x")) { } });

        Assert.Equal(TranslationErrorKind.ContextLength, exception.Kind);
    }

    [Fact]
    public async Task CancellationMidStream_MapsCancelled()
    {
        var (provider, handler, _) = CreateProvider();
        handler.EnqueueSlowSse();
        using var cts = new CancellationTokenSource(150);

        var exception = await Assert.ThrowsAsync<TranslationException>(
            async () =>
            {
                await foreach (var _ in provider.StreamTranslationAsync(Prompt, "modelo-x", cts.Token))
                {
                }
            });

        Assert.Equal(TranslationErrorKind.Cancelled, exception.Kind);
    }

    [Fact]
    public async Task ListModels_ParsesModelIds()
    {
        var (provider, handler, _) = CreateProvider();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"data\":[{\"id\":\"modelo-a\"},{\"id\":\"modelo-b\"}]}");

        var models = await provider.ListModelsAsync();

        Assert.Equal(["modelo-a", "modelo-b"], models);
        Assert.EndsWith("/v1/models", handler.LastRequest!.RequestUri!.ToString());
    }

    [Fact]
    public async Task ListModels_RetriesWithV1_WhenRootReturns404_AndRemembersVariant()
    {
        var (provider, handler, _) = CreateProvider("http://localhost:1234");
        handler.EnqueueResponse(HttpStatusCode.NotFound, "sin modelos en la raíz");
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"data\":[{\"id\":\"modelo-a\"}]}");

        var models = await provider.ListModelsAsync();

        Assert.Equal(["modelo-a"], models);
        Assert.Equal("http://localhost:1234/v1/models", handler.LastRequest!.RequestUri!.ToString());

        handler.EnqueueResponse(HttpStatusCode.OK, "{\"data\":[{\"id\":\"modelo-a\"}]}");
        await provider.ListModelsAsync();

        Assert.Equal("http://localhost:1234/v1/models", handler.LastRequest!.RequestUri!.ToString());
    }

    [Fact]
    public async Task Streaming_RetriesWithV1_WhenRootReturns404()
    {
        var (provider, handler, _) = CreateProvider("http://localhost:1234");
        handler.EnqueueResponse(HttpStatusCode.NotFound, "sin chat en la raíz");
        handler.EnqueueSse(
            "{\"choices\":[{\"delta\":{\"content\":\"Hello\"},\"finish_reason\":\"stop\"}]}");

        var chunks = new List<string>();
        await foreach (var chunk in provider.StreamTranslationAsync(Prompt, "modelo-x"))
        {
            chunks.Add(chunk);
        }

        Assert.Equal("Hello", string.Concat(chunks));
        Assert.Equal(
            "http://localhost:1234/v1/chat/completions",
            handler.LastRequest!.RequestUri!.ToString());
    }

    [Fact]
    public async Task Errors_IncludeStatusCodeAndExactUrlWithoutApiKey()
    {
        var (provider, handler, secrets) = CreateProvider("http://localhost:1234");
        handler.EnqueueResponse(
            HttpStatusCode.BadRequest,
            "{\"error\":{\"message\":\"bad request\"}}");

        var exception = await Assert.ThrowsAsync<TranslationException>(
            async () => { await foreach (var _ in provider.StreamTranslationAsync(Prompt, "modelo-x")) { } });

        Assert.Contains("HTTP 400", exception.Message, StringComparison.Ordinal);
        Assert.Contains("http://localhost:1234/chat/completions", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secrets.Get("OpenAICompatible:ApiKey")!, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllEndpointVariantsReturning404_ReportsHttp404AndFinalUrl()
    {
        var (provider, handler, _) = CreateProvider("http://localhost:1234");
        handler.EnqueueResponse(HttpStatusCode.NotFound, "raíz");
        handler.EnqueueResponse(HttpStatusCode.NotFound, "v1");

        var exception = await Assert.ThrowsAsync<TranslationException>(
            () => provider.ListModelsAsync());

        Assert.Contains("HTTP 404", exception.Message, StringComparison.Ordinal);
        Assert.Contains("http://localhost:1234/v1/models", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IsAvailable_ReturnsFalseOnNetworkFailure()
    {
        var (provider, handler, _) = CreateProvider();
        handler.EnqueueNetworkFailure();

        Assert.False(await provider.IsAvailableAsync());
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void DpapiSecretStore_RoundTripsWithoutPlaintext()
    {
        var root = Path.Combine(Path.GetTempPath(), "qtn-secrets-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DpapiSecretStore(new UserDataPaths(root));

            store.Set("OpenAICompatible:ApiKey", "clave-super-secreta");

            Assert.Equal("clave-super-secreta", store.Get("OpenAICompatible:ApiKey"));
            var file = File.ReadAllText(store.Location);
            Assert.DoesNotContain("clave-super-secreta", file, StringComparison.Ordinal);
            store.Remove("OpenAICompatible:ApiKey");
            Assert.Null(store.Get("OpenAICompatible:ApiKey"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("Esta es una frase normal en español con palabras comunes y acentos", "es")]
    [InlineData("This is a normal English sentence with common words and no accents", "en")]
    public void LinguaDetector_IdentifiesRestrictedLanguages(string text, string expected)
    {
        var detector = new LinguaLanguageDetector();

        var detection = detector.Detect(text);

        Assert.Equal(expected, detection.Language);
        Assert.True(detection.Confidence > 0);
    }

    [Fact]
    public void LinguaDetector_EmptyTextReturnsUnknown()
    {
        var detection = new LinguaLanguageDetector().Detect(string.Empty);

        Assert.Equal("unknown", detection.Language);
        Assert.Equal(0, detection.Confidence);
    }

    private static (OpenAiCompatibleProvider Provider, StubHttpHandler Handler, FakeSecretStore Secrets) CreateProvider(
        string endpoint = "http://localhost:1234/v1")
    {
        var handler = new StubHttpHandler();
        var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
        {
            Provider = new ProviderSettings("OpenAICompatible", "modelo-x", endpoint)
        });
        var secrets = new FakeSecretStore();
        secrets.Set("OpenAICompatible:ApiKey", "clave-prueba");

        return (new OpenAiCompatibleProvider(settings, secrets, new HttpClient(handler)), handler, secrets);
    }
}
