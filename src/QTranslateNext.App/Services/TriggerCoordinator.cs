using System.Diagnostics;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.App.Services;

/// <summary>Operaciones de ventana necesarias tras una captura (sin Avalonia en la firma).</summary>
public interface ITriggerWindow
{
    void RestoreFromMinimized();

    void Show();

    void Activate();

    void FocusSource();
}

/// <summary>Resultado de un disparo ya coordinado.</summary>
public sealed record TriggerHandledResult(string? Text, bool HasText, long ElapsedMs);

/// <summary>
/// Orden correcto del flujo (spec §3.3/§9.1): capturar primero y mostrar la ventana
/// después. Se prueba con dobles para evitar regresiones del foco.
/// </summary>
public sealed class TriggerCoordinator
{
    private readonly ISelectionCaptureService _capture;
    private readonly IAppLogger _logger;

    public TriggerCoordinator(ISelectionCaptureService capture, IAppLogger? logger = null)
    {
        _capture = capture;
        _logger = logger ?? AppLog.Current;
    }

    public async Task<TriggerHandledResult> HandleAsync(
        TriggerKind kind,
        ITriggerWindow window,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        _logger.Info($"trigger received kind={kind} {ThreadInfo.Current()}");

        // La captura ocurre mientras la aplicación de origen conserva el foco.
        var text = await _capture.CaptureAsync(kind, cancellationToken);
        var hasText = !string.IsNullOrWhiteSpace(text);
        _logger.Info(
            $"capture before window kind={kind} hasText={hasText} " +
            $"result={LogSanitizer.DescribeText(text)} elapsedMs={stopwatch.ElapsedMilliseconds}");

        window.RestoreFromMinimized();
        window.Show();
        window.Activate();
        _logger.Info($"window shown AFTER capture kind={kind} elapsedMs={stopwatch.ElapsedMilliseconds}");

        if (!hasText)
        {
            window.FocusSource();
        }

        return new TriggerHandledResult(
            hasText ? text : null,
            hasText,
            stopwatch.ElapsedMilliseconds);
    }
}
