using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace QTranslateNext.Tests.Fakes;

/// <summary>Servidor HTTP simulado a nivel de HttpMessageHandler (sin red).</summary>
public sealed class StubHttpHandler : HttpMessageHandler
{
    private readonly Queue<Func<CancellationToken, Task<HttpResponseMessage>>> _responses = new();

    public HttpRequestMessage? LastRequest { get; private set; }

    public string? LastRequestBody { get; private set; }

    public void EnqueueSse(params string[] dataLines)
    {
        var content = string.Concat(dataLines.Select(line => $"data: {line}\n\n")) + "data: [DONE]\n\n";
        EnqueueResponse(HttpStatusCode.OK, content, "text/event-stream");
    }

    public void EnqueueResponse(
        HttpStatusCode status,
        string body,
        string contentType = "application/json",
        (string Name, string Value)? header = null)
    {
        _responses.Enqueue(_ =>
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType)
            };

            if (header is { } h)
            {
                response.Headers.TryAddWithoutValidation(h.Name, h.Value);
            }

            return Task.FromResult(response);
        });
    }

    public void EnqueueSlowSse()
        => _responses.Enqueue(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new SlowSseContent() }));

    public void EnqueueNetworkFailure()
        => _responses.Enqueue(_ => throw new HttpRequestException("Sin conexión"));

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        LastRequest = request;
        if (request.Content is not null)
        {
            LastRequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
        }

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException("No hay respuestas simuladas pendientes.");
        }

        return await _responses.Dequeue()(cancellationToken);
    }

    private sealed class SlowSseContent : HttpContent
    {
        private static readonly byte[] FirstChunk = Encoding.UTF8.GetBytes(
            "data: {\"choices\":[{\"delta\":{\"content\":\"primero\"},\"finish_reason\":null}]}\n\n");

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(FirstChunk);
            await stream.FlushAsync();
            await Task.Delay(TimeSpan.FromSeconds(5));
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
