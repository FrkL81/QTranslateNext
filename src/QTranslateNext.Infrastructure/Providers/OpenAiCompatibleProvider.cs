using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Diagnostics;
using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Providers;

/// <summary>
/// Proveedor único del MVP (ADR-011): API compatible con OpenAI
/// POST {endpoint}/chat/completions con stream:true (SSE) y GET {endpoint}/models.
/// Traduce todos los errores a TranslationException; no reintenta por su cuenta.
/// </summary>
public sealed class OpenAiCompatibleProvider : ITranslationProvider
{
    private const string ApiKeySecretName = "OpenAICompatible:ApiKey";

    private readonly HttpClient _http;
    private readonly ISettingsService _settings;
    private readonly ISecretStore _secrets;
    private readonly IAppLogger _logger;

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

        var requestUrl = LogSanitizer.SafeUrl(Endpoint + "/chat/completions");
        _logger.Info($"provider POST {requestUrl} model={LogSanitizer.SingleLine(model)} prompt={LogSanitizer.DescribeText(prompt.UserText)}");
        var stopwatch = Stopwatch.StartNew();

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        AddApiKey(request);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            _logger.Info($"provider response POST {requestUrl} status={(int)response.StatusCode} elapsedMs={stopwatch.ElapsedMilliseconds}");
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Warn($"provider cancelled POST {requestUrl} elapsedMs={stopwatch.ElapsedMilliseconds}");
            throw Cancelled(ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.Error($"provider network error POST {requestUrl} elapsedMs={stopwatch.ElapsedMilliseconds}", ex);
            throw new TranslationException(TranslationErrorKind.Network,
                $"No se pudo conectar con el proveedor en {requestUrl}.", ex);
        }

        using (response)
        {
            await EnsureSuccessAsync(response, cancellationToken);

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
                        "Se interrumpió la conexión con el proveedor.", ex);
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
                        "El proveedor envió un fragmento no válido.", ex);
                }

                using (document)
                {
                    var root = document.RootElement;

                    if (root.TryGetProperty("error", out var error))
                    {
                        throw MapError(response.StatusCode, error.ToString(), response.Headers);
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
        var requestUrl = LogSanitizer.SafeUrl(Endpoint + "/models");
        _logger.Info($"provider GET {requestUrl}");
        var stopwatch = Stopwatch.StartNew();

        using var request = new HttpRequestMessage(HttpMethod.Get, requestUrl);
        AddApiKey(request);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken);
            _logger.Info($"provider response GET {requestUrl} status={(int)response.StatusCode} elapsedMs={stopwatch.ElapsedMilliseconds}");
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Warn($"provider cancelled GET {requestUrl} elapsedMs={stopwatch.ElapsedMilliseconds}");
            throw Cancelled(ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.Error($"provider network error GET {requestUrl} elapsedMs={stopwatch.ElapsedMilliseconds}", ex);
            throw new TranslationException(TranslationErrorKind.Network,
                $"No se pudo conectar con el proveedor en {requestUrl}.", ex);
        }

        using (response)
        {
            await EnsureSuccessAsync(response, cancellationToken);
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
                    "La lista de modelos no tiene el formato esperado.", ex);
            }
        }
    }

    private string Endpoint
    {
        get
        {
            var endpoint = _settings.Current.Provider.Endpoint;
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                throw new TranslationException(TranslationErrorKind.Unknown,
                    "Configura el endpoint del proveedor en Ajustes.");
            }

            return endpoint.TrimEnd('/');
        }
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
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw MapError(response.StatusCode, body, response.Headers);
    }

    private static TranslationException MapError(
        HttpStatusCode status,
        string body,
        HttpResponseHeaders headers)
    {
        var message = ExtractErrorMessage(body);

        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new TranslationException(TranslationErrorKind.Auth,
                "Clave API inválida o sin permisos. Revisa la clave en Ajustes.");
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            return new TranslationException(TranslationErrorKind.RateLimit,
                "El proveedor ha alcanzado el límite de uso. Se reintentará automáticamente.",
                retryAfter: ParseRetryAfter(headers));
        }

        if (ContainsContextLength(body))
        {
            return new TranslationException(TranslationErrorKind.ContextLength,
                "El texto supera el contexto del modelo. Prueba a traducirlo por partes.");
        }

        if ((int)status >= 500)
        {
            return new TranslationException(TranslationErrorKind.Network,
                $"El proveedor devolvió el error {(int)status}. {message}");
        }

        return new TranslationException(TranslationErrorKind.InvalidResponse,
            $"Respuesta inesperada del proveedor ({(int)status}). {message}");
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
