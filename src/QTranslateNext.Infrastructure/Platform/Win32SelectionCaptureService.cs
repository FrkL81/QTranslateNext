using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Captura la selección de la aplicación activa: guarda el portapapeles, simula Ctrl+C,
/// espera el cambio (máx. ~300 ms), lee y restaura el texto original si está configurado.
/// Sin selección devuelve null (spec §3.3).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Win32SelectionCaptureService : ISelectionCaptureService
{
    private const int VkControl = 0x11;
    private const int VkC = 0x43;
    private const int VkShift = 0x10;
    private const int VkMenu = 0x12;
    private const int VkWin = 0x5B;
    private const uint KeyEventKeyUp = 0x0002;

    private static readonly TimeSpan MaxWait = TimeSpan.FromMilliseconds(300);

    private readonly IClipboardService _clipboard;
    private readonly ISettingsService _settings;
    private readonly IAppLogger _logger;

    public Win32SelectionCaptureService(
        IClipboardService clipboard,
        ISettingsService settings,
        IAppLogger? logger = null)
    {
        _clipboard = clipboard;
        _settings = settings;
        _logger = logger ?? AppLog.Current;
    }

    public async Task<string?> CaptureAsync(
        TriggerKind kind,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        _logger.Info($"capture requested kind={kind} {ThreadInfo.Current()}");

        if (kind == TriggerKind.DoubleCopy)
        {
            var counter = _clipboard.GetChangeCounter();
            var captured = await _clipboard.ReadTextAsync(cancellationToken);
            _logger.Info(
                $"capture DoubleCopy synchronous read counter={counter} " +
                $"result={LogSanitizer.DescribeText(captured)} elapsedMs={stopwatch.ElapsedMilliseconds}");
            return captured;
        }

        if (kind == TriggerKind.ToggleWindow)
        {
            return null;
        }

        var preferences = _settings.Current.Hotkeys;
        var original = await _clipboard.ReadTextAsync(cancellationToken);
        var before = _clipboard.GetChangeCounter();
        _logger.Info(
            $"capture modifiers ctrl={Held(VkControl)} alt={Held(VkMenu)} shift={Held(VkShift)} " +
            $"win={Held(VkWin)} counterBefore={before} original={LogSanitizer.DescribeText(original)} " +
            $"elapsedMs={stopwatch.ElapsedMilliseconds}");

        SimulateCopy();
        _logger.Info($"capture simulated method=Ctrl+C scanCodes=false elapsedMs={stopwatch.ElapsedMilliseconds}");

        var deadline = DateTime.UtcNow + MaxWait;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, cancellationToken);
            if (_clipboard.GetChangeCounter() == before)
            {
                continue;
            }

            var captured = await _clipboard.ReadTextAsync(cancellationToken);
            _logger.Info(
                $"capture counterChanged counterAfter={_clipboard.GetChangeCounter()} " +
                $"result={LogSanitizer.DescribeText(captured)} elapsedMs={stopwatch.ElapsedMilliseconds}");
            if (!string.IsNullOrWhiteSpace(captured))
            {
                if (preferences.RestoreClipboard && original is not null)
                {
                    await _clipboard.WriteTextAsync(original, cancellationToken);
                    _logger.Info($"capture clipboard restored elapsedMs={stopwatch.ElapsedMilliseconds}");
                }

                return captured;
            }

            break;
        }

        _logger.Warn(
            $"capture no text counterAfter={_clipboard.GetChangeCounter()} " +
            $"fallback={preferences.UseClipboardFallback} elapsedMs={stopwatch.ElapsedMilliseconds}");
        return preferences.UseClipboardFallback ? original : null;
    }

    private static bool Held(int virtualKey)
        => (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private static void SimulateCopy()
    {
        var inputs = new[]
        {
            KeyInput(VkControl, false),
            KeyInput(VkC, false),
            KeyInput(VkC, true),
            KeyInput(VkControl, true)
        };

        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.Input>());
    }

    private static NativeMethods.Input KeyInput(int virtualKey, bool keyUp) => new()
    {
        Type = 1,
        Data = new NativeMethods.InputUnion
        {
            Keyboard = new NativeMethods.KeyboardInput
            {
                VirtualKey = (ushort)virtualKey,
                Flags = keyUp ? KeyEventKeyUp : 0
            }
        }
    };
}
