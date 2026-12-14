using System.Diagnostics;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>Planificador real basado en Stopwatch y Task.Delay.</summary>
public sealed class TaskCaptureScheduler : ICaptureScheduler
{
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public long ElapsedMilliseconds => _stopwatch.ElapsedMilliseconds;

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        => Task.Delay(delay, cancellationToken);
}
