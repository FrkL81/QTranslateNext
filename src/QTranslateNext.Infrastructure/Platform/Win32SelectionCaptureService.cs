using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using QTranslateNext.Core.Abstractions;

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
    private const uint KeyEventKeyUp = 0x0002;

    private static readonly TimeSpan MaxWait = TimeSpan.FromMilliseconds(300);

    private readonly IClipboardService _clipboard;
    private readonly ISettingsService _settings;

    public Win32SelectionCaptureService(IClipboardService clipboard, ISettingsService settings)
    {
        _clipboard = clipboard;
        _settings = settings;
    }

    public async Task<string?> CaptureAsync(
        TriggerKind kind,
        CancellationToken cancellationToken = default)
    {
        if (kind == TriggerKind.DoubleCopy)
        {
            return await _clipboard.ReadTextAsync(cancellationToken);
        }

        if (kind == TriggerKind.ToggleWindow)
        {
            return null;
        }

        var preferences = _settings.Current.Hotkeys;
        var original = await _clipboard.ReadTextAsync(cancellationToken);
        var before = _clipboard.GetChangeCounter();

        SimulateCopy();

        var deadline = DateTime.UtcNow + MaxWait;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, cancellationToken);
            if (_clipboard.GetChangeCounter() == before)
            {
                continue;
            }

            var captured = await _clipboard.ReadTextAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(captured))
            {
                if (preferences.RestoreClipboard && original is not null)
                {
                    await _clipboard.WriteTextAsync(original, cancellationToken);
                }

                return captured;
            }

            break;
        }

        return preferences.UseClipboardFallback ? original : null;
    }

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
