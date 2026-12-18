using System.Diagnostics;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Lógica de captura independiente de P/Invoke: espera modificadores, guarda el
/// portapapeles, simula Copiar, espera al contador y restaura. Testeable con dobles.
/// </summary>
public sealed class SelectionCaptureCoordinator
{
    private const int ModifierPollMs = 10;
    private const int CounterPollMs = 20;

    private readonly IClipboardService _clipboard;
    private readonly IKeyboardSimulator _keyboard;
    private readonly ICaptureScheduler _scheduler;
    private readonly ISettingsService _settings;
    private readonly DoubleCopyState _doubleCopyState;
    private readonly IForegroundWindowService _foreground;
    private readonly TargetWindowState _targetWindow;
    private readonly IAppLogger _logger;

    public SelectionCaptureCoordinator(
        IClipboardService clipboard,
        IKeyboardSimulator keyboard,
        ICaptureScheduler scheduler,
        ISettingsService settings,
        IAppLogger? logger = null,
        DoubleCopyState? doubleCopyState = null,
        IForegroundWindowService? foreground = null,
        TargetWindowState? targetWindowState = null)
    {
        _clipboard = clipboard;
        _keyboard = keyboard;
        _scheduler = scheduler;
        _settings = settings;
        _doubleCopyState = doubleCopyState ?? new DoubleCopyState();
        _foreground = foreground ?? new NoOpForegroundWindowService();
        _targetWindow = targetWindowState ?? new TargetWindowState();
        _logger = logger ?? AppLog.Current;
    }

    public TimeSpan ModifierTimeout { get; init; } = TimeSpan.FromMilliseconds(700);

    public TimeSpan FirstCopyTimeout { get; init; } = TimeSpan.FromMilliseconds(800);

    public TimeSpan SecondCopyTimeout { get; init; } = TimeSpan.FromMilliseconds(400);

    public TimeSpan DoubleCopyTimeout { get; init; } = TimeSpan.FromMilliseconds(400);

    public async Task<string?> CaptureAsync(
        TriggerKind kind,
        CancellationToken cancellationToken = default)
    {
        if (kind == TriggerKind.ToggleWindow)
        {
            return null;
        }

        // La aplicación de origen todavía tiene el foco: este es el HWND al que
        // se pegará la traducción si el usuario pulsa Reemplazar después.
        var targetHwnd = _foreground.GetForegroundWindow();

        if (kind == TriggerKind.DoubleCopy)
        {
            var doubleStopwatch = Stopwatch.StartNew();
            var hasTriggerState = _doubleCopyState.TryGetTrigger(
                out var firstCounter,
                out var triggerCounter);
            var baseline = hasTriggerState ? firstCounter : _clipboard.GetChangeCounter();
            _doubleCopyState.ClearTrigger();

            var doubleChanged = await WaitForCounterChangeAsync(baseline, DoubleCopyTimeout, cancellationToken);
            var after = _clipboard.GetChangeCounter();
            var doubleCaptured = await _clipboard.ReadTextAsync(cancellationToken);
            _logger.Info(
                $"capture DoubleCopy baseline={baseline} triggerCounter={triggerCounter} " +
                $"counterAfter={after} changed={doubleChanged} " +
                $"result={LogSanitizer.DescribeText(doubleCaptured)} " +
                $"elapsedMs={doubleStopwatch.ElapsedMilliseconds}");
            TrackTargetWindow(targetHwnd, doubleCaptured, doubleStopwatch);
            return doubleCaptured;
        }

        var stopwatch = Stopwatch.StartNew();
        _logger.Info($"capture requested kind={kind} {ThreadInfo.Current()}");

        var modifiersReleased = await WaitForModifiersReleasedAsync(cancellationToken);
        _logger.Info(
            $"capture modifiers released={modifiersReleased} elapsedMs={stopwatch.ElapsedMilliseconds}");

        var preferences = _settings.Current.Hotkeys;
        var original = await _clipboard.ReadTextAsync(cancellationToken);
        var before = _clipboard.GetChangeCounter();
        _logger.Info(
            $"capture clipboard saved counterBefore={before} original={LogSanitizer.DescribeText(original)} " +
            $"elapsedMs={stopwatch.ElapsedMilliseconds}");

        _keyboard.SendShortcut(CopyShortcut.CtrlC);
        _logger.Info($"capture shortcut=Ctrl+C scanCodes=true elapsedMs={stopwatch.ElapsedMilliseconds}");

        var changed = await WaitForCounterChangeAsync(before, FirstCopyTimeout, cancellationToken);
        var method = "Ctrl+C";
        _logger.Info(
            $"capture counterChanged={changed} counterAfter={_clipboard.GetChangeCounter()} " +
            $"method={method} elapsedMs={stopwatch.ElapsedMilliseconds}");

        if (!changed)
        {
            method = "Ctrl+Insert";
            _keyboard.SendShortcut(CopyShortcut.CtrlInsert);
            _logger.Warn($"capture first copy failed; retry method=Ctrl+Insert elapsedMs={stopwatch.ElapsedMilliseconds}");
            changed = await WaitForCounterChangeAsync(before, SecondCopyTimeout, cancellationToken);
            _logger.Info(
                $"capture counterChanged={changed} counterAfter={_clipboard.GetChangeCounter()} " +
                $"method={method} elapsedMs={stopwatch.ElapsedMilliseconds}");
        }

        var captured = changed
            ? await _clipboard.ReadTextAsync(cancellationToken)
            : null;

        if (!string.IsNullOrWhiteSpace(captured))
        {
            if (preferences.RestoreClipboard && original is not null)
            {
                await _clipboard.WriteTextAsync(original, cancellationToken);
                _logger.Info($"capture clipboard restored elapsedMs={stopwatch.ElapsedMilliseconds}");
            }

            _logger.Info(
                $"capture result method={method} {LogSanitizer.DescribeText(captured)} " +
                $"elapsedMs={stopwatch.ElapsedMilliseconds}");
            TrackTargetWindow(targetHwnd, captured, stopwatch);
            return captured;
        }

        _logger.Warn(
            $"capture no text method={method} fallback={preferences.UseClipboardFallback} " +
            $"elapsedMs={stopwatch.ElapsedMilliseconds}");
        var fallback = preferences.UseClipboardFallback ? original : null;
        TrackTargetWindow(targetHwnd, fallback, stopwatch);
        return fallback;
    }

    /// <summary>
    /// Guarda el HWND externo solo cuando hubo texto y pertenece a otro proceso.
    /// El log registra metadatos, nunca el contenido.
    /// </summary>
    private void TrackTargetWindow(IntPtr hwnd, string? captured, Stopwatch stopwatch)
    {
        var pid = hwnd == IntPtr.Zero ? 0 : _foreground.GetWindowProcessId(hwnd);
        var external = !string.IsNullOrWhiteSpace(captured) &&
                       hwnd != IntPtr.Zero &&
                       _foreground.IsWindowValid(hwnd) &&
                       pid != 0 &&
                       pid != _foreground.CurrentProcessId;

        if (external)
        {
            _targetWindow.Set(hwnd);
            _logger.Info(
                $"replacement target captured hwnd={hwnd.ToInt64()} pid={pid} " +
                $"result={LogSanitizer.DescribeText(captured)} " +
                $"elapsedMs={stopwatch.ElapsedMilliseconds}");
            return;
        }

        _targetWindow.Clear();
        _logger.Info(
            $"replacement target cleared hwnd={hwnd.ToInt64()} pid={pid} " +
            $"hasText={!string.IsNullOrWhiteSpace(captured)} " +
            $"elapsedMs={stopwatch.ElapsedMilliseconds}");
    }

    private async Task<bool> WaitForModifiersReleasedAsync(CancellationToken cancellationToken)
    {
        var held = Enum.GetValues<CaptureModifier>()
            .Where(_keyboard.IsHeld)
            .ToArray();

        if (held.Length == 0)
        {
            return true;
        }

        _logger.Warn("capture modifiers held at trigger: " + string.Join(",", held));
        var start = _scheduler.ElapsedMilliseconds;
        while (true)
        {
            held = Enum.GetValues<CaptureModifier>()
                .Where(_keyboard.IsHeld)
                .ToArray();
            if (held.Length == 0)
            {
                return true;
            }

            if (_scheduler.ElapsedMilliseconds - start >= ModifierTimeout.TotalMilliseconds)
            {
                _logger.Warn("capture modifier wait timed out: " + string.Join(",", held));
                return false;
            }

            await _scheduler.DelayAsync(TimeSpan.FromMilliseconds(ModifierPollMs), cancellationToken);
        }
    }

    private async Task<bool> WaitForCounterChangeAsync(
        long before,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var start = _scheduler.ElapsedMilliseconds;
        while (true)
        {
            if (_clipboard.GetChangeCounter() != before)
            {
                return true;
            }

            if (_scheduler.ElapsedMilliseconds - start >= timeout.TotalMilliseconds)
            {
                return false;
            }

            await _scheduler.DelayAsync(TimeSpan.FromMilliseconds(CounterPollMs), cancellationToken);
        }
    }
}
