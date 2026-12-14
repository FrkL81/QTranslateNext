using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Providers;

/// <summary>
/// Proveedor compatible con OpenAI (ADR-011): POST {endpoint}/chat/completions con
/// SSE y GET {endpoint}/models. Acepta el endpoint con o sin /v1 y recuerda la
/// variante que funcionó durante la sesión.
/// </summary>
public sealed class OpenAiCompatibleProvider : ITranslationProvider
{
    private const string ApiKeySecretName = "OpenAICompatible:ApiKey";

    private readonly HttpClient _http;
    private readonly ISettingsService _settings;
    private readonly ISecretStore _secrets;
    private readonly IAppLogger _logger;

    private string? _workingBase;
    private string? _workingRoot;

    public OpenAiCompatibleProvider(
        ISettingsService settings,
        ISecretStore secrets,
        HttpClient httpClient,
        IAppLogger? logger = null)
    {
        _settings = settings;
        _secrets = secrets;
        _http = httpClient;
        _logger = logger ?? AppLog.Current;
    }

    public string Name => "OpenAICompatible";

    public async IAsyncEnumerable<string> StreamTranslationAsync(
        TranslationPrompt prompt,
        string model,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        var body = JsonSerializer.Serialize(new
        {
            model,
            messages = new[]
            {
                new { role = "system", content = prompt.SystemPrompt },
                new { role = "user", content = prompt.UserText }
            },
            stream = true,
            temperature = 0
        });

        _logger.Info(
            $"provider translation model={LogSanitizer.SingleLine(model)} " +
            $"prompt={LogSanitizer.DescribeText(prompt.UserText)}");

        var (response, url) = await SendWithFallbackAsync(
            baseUrl =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/chat/completions");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                AddApiKey(request);
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        using (response)
        {
            await EnsureSuccessAsync(response, url, cancellationToken);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream);

            while (true)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken);
                }
                catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
                {
                    throw Cancelled(ex);
                }
                catch (IOException ex)
                {
                    throw new TranslationException(TranslationErrorKind.Network,
                        $"Se interrumpió la conexión con el proveedor en {url}.", ex);
                }

                if (line is null)
                {
                    break;
                }

                if (!line.StartsWith("data:", StringComparison.Ordinal))
                {
                    continue;
                }

                var data = line["data:".Length..].Trim();
                if (data.Length == 0 || data == "[DONE]")
                {
                    continue;
                }

                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(data);
                }
                catch (JsonException ex)
                {
                    throw new TranslationException(TranslationErrorKind.InvalidResponse,
                        $"El proveedor envió un fragmento no válido desde {url}.", ex);
                }

                using (document)
                {
                    var root = document.RootElement;

                    if (root.TryGetProperty("error", out var error))
                    {
                        throw MapError(response.StatusCode, error.ToString(), response.Headers, url);
                    }

                    if (!root.TryGetProperty("choices", out var choices) ||
                        choices.GetArrayLength() == 0)
                    {
                        continue;
                    }

                    var choice = choices[0];

                    if (choice.TryGetProperty("finish_reason", out var finishReason) &&
                        finishReason.ValueKind == JsonValueKind.String &&
                        string.Equals(finishReason.GetString(), "length", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new TranslationException(TranslationErrorKind.ContextLength,
                            "El modelo alcanzó el límite de longitud de contexto.");
                    }

                    if (!choice.TryGetProperty("delta", out var delta) ||
                        !delta.TryGetProperty("content", out var content) ||
                        content.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var fragment = content.GetString();
                    if (!string.IsNullOrEmpty(fragment))
                    {
                        yield return fragment;
                    }
                }
            }
        }
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await ListModelsAsync(cancellationToken);
            return true;
        }
        catch (Exception exception)
        {
            _logger.Warn($"provider availability check failed: {LogSanitizer.SingleLine(exception.Message)}");
            return false;
        }
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(
        CancellationToken cancellationToken = default)
    {
        var (response, url) = await SendWithFallbackAsync(
            baseUrl =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models");
                AddApiKey(request);
                return request;
            },
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);

        using (response)
        {
            await EnsureSuccessAsync(response, url, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);

            try
            {
                using var document = JsonDocument.Parse(json);
                if (!document.RootElement.TryGetProperty("data", out var data))
                {
                    return [];
                }

                return data.EnumerateArray()
                    .Select(item => item.TryGetProperty("id", out var id) ? id.GetString() : null)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => id!)
                    .ToArray();
            }
            catch (JsonException ex)
            {
                throw new TranslationException(TranslationErrorKind.InvalidResponse,
                    $"La lista de modelos desde {url} no tiene el formato esperado.", ex);
            }
        }
    }

    private async Task<(HttpResponseMessage Response, string Url)> SendWithFallbackAsync(
        Func<string, HttpRequestMessage> requestFactory,
        HttpCompletionOption completion,
        CancellationToken cancellationToken)
    {
        var candidates = EndpointCandidates();

        for (var index = 0; index < candidates.Count; index++)
        {
            var baseUrl = candidates[index];
            using var request = requestFactory(baseUrl);
            var url = LogSanitizer.SafeUrl(request.RequestUri?.ToString() ?? baseUrl);
            var stopwatch = Stopwatch.StartNew();
            _logger.Info($"provider request {request.Method} {url}");

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, completion, cancellationToken);
            }
            catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
            {
                _logger.Warn($"provider cancelled {url} elapsedMs={stopwatch.ElapsedMilliseconds}");
                throw Cancelled(ex);
            }
            catch (HttpRequestException ex)
            {
                _logger.Error($"provider network error {url} elapsedMs={stopwatch.ElapsedMilliseconds}", ex);
                throw new TranslationException(TranslationErrorKind.Network,
                    $"No se pudo conectar con el proveedor en {url}.", ex);
            }

            if (response.StatusCode == HttpStatusCode.NotFound && index < candidates.Count - 1)
            {
                _logger.Warn($"provider 404 {url}; retrying alternate endpoint");
                response.Dispose();
                continue;
            }

            _logger.Info(
                $"provider response {request.Method} {url} status={(int)response.StatusCode} " +
                $"elapsedMs={stopwatch.ElapsedMilliseconds}");
            if (response.IsSuccessStatusCode)
            {
                RememberWorking(baseUrl);
            }

            return (response, url);
        }

        throw new TranslationException(TranslationErrorKind.Network,
            "No se pudo construir una URL válida para el proveedor.");
    }

    private IReadOnlyList<string> EndpointCandidates()
    {
        var configured = _settings.Current.Provider.Endpoint;
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new TranslationException(TranslationErrorKind.Unknown,
                "Configura el endpoint del proveedor en Ajustes.");
        }

        var trimmed = configured.Trim().TrimEnd('/');
        if (trimmed.Length == 0)
        {
            throw new TranslationException(TranslationErrorKind.Unknown,
                "Configura el endpoint del proveedor en Ajustes.");
        }

        var root = BaseRoot(trimmed);
        var alternate = trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? root
            : root + "/v1";

        var candidates = new List<string> { trimmed, alternate };
        if (_workingBase is not null && string.Equals(_workingRoot, root, StringComparison.OrdinalIgnoreCase))
        {
            candidates.RemoveAll(item =>
                string.Equals(item, _workingBase, StringComparison.OrdinalIgnoreCase));
            candidates.Insert(0, _workingBase);
        }
        else
        {
            _workingBase = null;
            _workingRoot = root;
        }

        return candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string BaseRoot(string endpoint)
    {
        var trimmed = endpoint.TrimEnd('/');
        return trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^3].TrimEnd('/')
            : trimmed;
    }

    private void RememberWorking(string baseUrl)
    {
        if (string.Equals(_workingBase, baseUrl, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _workingBase = baseUrl;
        _workingRoot = BaseRoot(baseUrl);
        _logger.Info($"provider endpoint remembered: {LogSanitizer.SafeUrl(baseUrl)}");
    }

    private void AddApiKey(HttpRequestMessage request)
    {
        var key = _secrets.Get(ApiKeySecretName);
        if (!string.IsNullOrWhiteSpace(key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        string url,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw MapError(response.StatusCode, body, response.Headers, url);
    }

    private static TranslationException MapError(
        HttpStatusCode status,
        string body,
        HttpResponseHeaders headers,
        string url)
    {
        var message = ExtractErrorMessage(body);
        var suffix = $"HTTP {(int)status} en {url}";

        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new TranslationException(TranslationErrorKind.Auth,
                $"Clave API inválida o sin permisos ({suffix}). Revisa la clave en Ajustes. {message}");
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            return new TranslationException(TranslationErrorKind.RateLimit,
                $"El proveedor ha alcanzado el límite de uso ({suffix}). Se reintentará automáticamente. {message}",
                retryAfter: ParseRetryAfter(headers));
        }

        if (ContainsContextLength(body))
        {
            return new TranslationException(TranslationErrorKind.ContextLength,
                $"El texto supera el contexto del modelo ({suffix}). Prueba a traducirlo por partes. {message}");
        }

        if ((int)status >= 500)
        {
            return new TranslationException(TranslationErrorKind.Network,
                $"El proveedor devolvió {suffix}. {message}");
        }

        return new TranslationException(TranslationErrorKind.InvalidResponse,
            $"Respuesta inesperada del proveedor ({suffix}). {message}");
    }

    private static string ExtractErrorMessage(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var message))
            {
                return message.GetString() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            // Cuerpo no JSON: se devuelve un fragmento legible.
        }

        return body.Length > 200 ? body[..200] : body;
    }

    private static bool ContainsContextLength(string body)
        => body.Contains("context length", StringComparison.OrdinalIgnoreCase) ||
           body.Contains("context_length", StringComparison.OrdinalIgnoreCase) ||
           body.Contains("maximum context", StringComparison.OrdinalIgnoreCase);

    private static TimeSpan? ParseRetryAfter(HttpResponseHeaders headers)
    {
        var retryAfter = headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
        {
            return delta;
        }

        if (retryAfter?.Date is { } date)
        {
            var remaining = date - DateTimeOffset.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        return null;
    }

    private static TranslationException Cancelled(OperationCanceledException inner)
        => new(TranslationErrorKind.Cancelled, "Traducción cancelada por el usuario.", inner);
}
