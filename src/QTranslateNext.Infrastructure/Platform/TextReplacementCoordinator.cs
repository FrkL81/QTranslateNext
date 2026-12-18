using System.Diagnostics;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Pega una traducción en la ventana externa de la que se capturó la selección.
/// Toda la lógica depende de abstracciones para probarla sin P/Invoke ni GUI.
/// </summary>
public sealed class TextReplacementCoordinator : ITextReplacementService
{
    private const int ModifierPollMs = 10;
    private const int FocusPollMs = 15;

    private readonly IClipboardService _clipboard;
    private readonly IKeyboardSimulator _keyboard;
    private readonly ICaptureScheduler _scheduler;
    private readonly ISettingsService _settings;
    private readonly IForegroundWindowService _foreground;
    private readonly TargetWindowState _target;
    private readonly IAppLogger _logger;

    public TextReplacementCoordinator(
        IClipboardService clipboard,
        IKeyboardSimulator keyboard,
        ICaptureScheduler scheduler,
        ISettingsService settings,
        IForegroundWindowService foreground,
        TargetWindowState target,
        IAppLogger? logger = null)
    {
        _clipboard = clipboard;
        _keyboard = keyboard;
        _scheduler = scheduler;
        _settings = settings;
        _foreground = foreground;
        _target = target;
        _logger = logger ?? AppLog.Current;
    }

    public TimeSpan ModifierTimeout { get; set; } = TimeSpan.FromMilliseconds(700);

    public TimeSpan FocusTimeout { get; set; } = TimeSpan.FromMilliseconds(300);

    public TimeSpan PasteRestoreDelay { get; set; } = TimeSpan.FromMilliseconds(220);

    public bool CanReplace
    {
        get
        {
            var hwnd = _target.Current;
            return hwnd != IntPtr.Zero && _foreground.IsWindowValid(hwnd);
        }
    }

    public void ClearTarget() => _target.Clear();

    public async Task<bool> ReplaceAsync(
        string text,
        Action? hideTranslatorWindow = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var hwnd = _target.Current;

        if (string.IsNullOrEmpty(text) || hwnd == IntPtr.Zero || !_foreground.IsWindowValid(hwnd))
        {
            _logger.Warn(
                $"replace rejected reason=invalid-input-or-target hwnd={hwnd.ToInt64()} " +
                $"text={LogSanitizer.DescribeText(text)} elapsedMs={stopwatch.ElapsedMilliseconds}");
            return false;
        }

        var modifiersReleased = await WaitForModifiersReleasedAsync(cancellationToken);
        if (!modifiersReleased)
        {
            _logger.Warn(
                $"replace rejected reason=modifiers-held hwnd={hwnd.ToInt64()} " +
                $"elapsedMs={stopwatch.ElapsedMilliseconds}");
            return false;
        }

        var original = await _clipboard.ReadTextAsync(cancellationToken);
        if (!await _clipboard.WriteTextAsync(text, cancellationToken))
        {
            _logger.Warn(
                $"replace rejected reason=clipboard-write-failed hwnd={hwnd.ToInt64()} " +
                $"text={LogSanitizer.DescribeText(text)} elapsedMs={stopwatch.ElapsedMilliseconds}");
            return false;
        }

        // Ocultar primero: el foco debe volver a la aplicación de origen antes de pegar.
        hideTranslatorWindow?.Invoke();
        _foreground.SetForegroundWindow(hwnd);

        var focused = await WaitForFocusAsync(hwnd, cancellationToken);
        if (!focused)
        {
            _logger.Warn(
                $"replace aborted reason=foreground-not-restored hwnd={hwnd.ToInt64()} " +
                $"current={_foreground.GetForegroundWindow().ToInt64()} " +
                $"elapsedMs={stopwatch.ElapsedMilliseconds}");
            _target.Clear();
            if (original is not null)
            {
                await _clipboard.WriteTextAsync(original, cancellationToken);
            }

            return false;
        }

        _keyboard.SendPaste();
        await _scheduler.DelayAsync(PasteRestoreDelay, cancellationToken);

        var restored = false;
        if (_settings.Current.Hotkeys.RestoreClipboard && original is not null)
        {
            restored = await _clipboard.WriteTextAsync(original, cancellationToken);
        }

        _target.Clear();
        _logger.Info(
            $"replace succeeded hwnd={hwnd.ToInt64()} text={LogSanitizer.DescribeText(text)} " +
            $"original={LogSanitizer.DescribeText(original)} clipboardRestored={restored} " +
            $"pasteDelayMs={PasteRestoreDelay.TotalMilliseconds:0} " +
            $"elapsedMs={stopwatch.ElapsedMilliseconds}");
        return true;
    }

    private async Task<bool> WaitForModifiersReleasedAsync(CancellationToken cancellationToken)
    {
        var start = _scheduler.ElapsedMilliseconds;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var held = Enum.GetValues<CaptureModifier>()
                .Where(_keyboard.IsHeld)
                .ToArray();
            if (held.Length == 0)
            {
                return true;
            }

            if (_scheduler.ElapsedMilliseconds - start >= ModifierTimeout.TotalMilliseconds)
            {
                return false;
            }

            await _scheduler.DelayAsync(TimeSpan.FromMilliseconds(ModifierPollMs), cancellationToken);
        }
    }

    private async Task<bool> WaitForFocusAsync(IntPtr hwnd, CancellationToken cancellationToken)
    {
        var start = _scheduler.ElapsedMilliseconds;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_foreground.GetForegroundWindow() == hwnd)
            {
                return true;
            }

            if (_scheduler.ElapsedMilliseconds - start >= FocusTimeout.TotalMilliseconds)
            {
                return false;
            }

            await _scheduler.DelayAsync(TimeSpan.FromMilliseconds(FocusPollMs), cancellationToken);
        }

    }
}
