using System.Runtime.CompilerServices;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Providers;

/// <summary>
/// Proveedor determinista para pruebas y para QTN_MOCK=1.
/// Permite encolar fragmentos, errores y retardos para verificar la política del orquestador.
/// </summary>
public sealed class MockProvider : ITranslationProvider
{
    private readonly Queue<Func<CancellationToken, IAsyncEnumerable<string>>> _responses = new();

    public string Name { get; init; } = "Mock";

    public int CallCount { get; private set; }

    public TranslationPrompt? LastPrompt { get; private set; }

    /// <summary>Genera fragmentos a partir del prompt cuando no hay respuestas encoladas.</summary>
    public Func<TranslationPrompt, IEnumerable<string>>? ResponseFactory { get; set; }

    /// <summary>Retardo entre fragmentos; permite observar el streaming en modo QTN_MOCK.</summary>
    public TimeSpan ChunkDelay { get; set; } = TimeSpan.Zero;

    public void EnqueueChunks(params string[] chunks)
        => _responses.Enqueue(ct => ChunksAsync(chunks, TimeSpan.Zero, ct));

    public void EnqueueDelay(TimeSpan delay, params string[] chunks)
        => _responses.Enqueue(ct => ChunksAsync(chunks, delay, ct));

    public void EnqueueError(TranslationErrorKind kind, TimeSpan? retryAfter = null)
        => _responses.Enqueue(ct => ErrorAsync(kind, retryAfter, ct));

    public async IAsyncEnumerable<string> StreamTranslationAsync(
        TranslationPrompt prompt,
        string model,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        CallCount++;
        LastPrompt = prompt;
        cancellationToken.ThrowIfCancellationRequested();

        var response = _responses.Count > 0
            ? _responses.Dequeue()
            : new Func<CancellationToken, IAsyncEnumerable<string>>(ct => ChunksAsync(
                (ResponseFactory?.Invoke(prompt) ?? new[] { "traducción simulada" }).ToArray(),
                ChunkDelay,
                ct));

        await foreach (var chunk in response(cancellationToken).WithCancellation(cancellationToken))
        {
            yield return chunk;
        }
    }

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(true);

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<string>>(["mock-model"]);

    private static async IAsyncEnumerable<string> ChunksAsync(
        string[] chunks,
        TimeSpan delay,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, cancellationToken);
        }

        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }

            yield return chunk;
        }
    }

    private static async IAsyncEnumerable<string> ErrorAsync(
        TranslationErrorKind kind,
        TimeSpan? retryAfter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        throw new TranslationException(kind, $"Error simulado: {kind}", retryAfter: retryAfter);
#pragma warning disable CS0162 // La excepción se lanza siempre; el yield break hace el método iterador.
        yield break;
#pragma warning restore CS0162
    }
}
