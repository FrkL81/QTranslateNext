using Avalonia.Controls;
using Avalonia.Input.Platform;
using QTranslateNext.Core.Abstractions;

namespace QTranslateNext.App.Platform;

/// <summary>Portapapeles de la ventana Avalonia. La implementación Win32 de captura llega en H7.</summary>
internal sealed class AvaloniaClipboardService : IClipboardService
{
    private Window? _window;

    public void Bind(Window window) => _window = window;

    private IClipboard? Clipboard => _window is null ? null : TopLevel.GetTopLevel(_window)?.Clipboard;

    public async Task<string?> ReadTextAsync(CancellationToken cancellationToken = default)
    {
        var clipboard = Clipboard;
        return clipboard is null ? null : await ClipboardExtensions.TryGetTextAsync(clipboard);
    }

    public async Task<bool> WriteTextAsync(string text, CancellationToken cancellationToken = default)
    {
        var clipboard = Clipboard;
        if (clipboard is null)
        {
            return false;
        }

        await clipboard.SetTextAsync(text);
        return true;
    }

    /// <summary>La captura por selección usará el contador Win32 en H7.</summary>
    public long GetChangeCounter() => 0;
}
