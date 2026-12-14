namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Reloj y esperas usados por la captura. Las pruebas pueden avanzar el reloj sin
/// esperar en tiempo real.
/// </summary>
public interface ICaptureScheduler
{
    long ElapsedMilliseconds { get; }

    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default);
}
