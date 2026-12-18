using System.Runtime.Versioning;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Adaptador Windows de <see cref="ISelectionCaptureService"/>. La lógica está en
/// <see cref="SelectionCaptureCoordinator"/> para poder probarla sin P/Invoke.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Win32SelectionCaptureService : ISelectionCaptureService
{
    private readonly SelectionCaptureCoordinator _coordinator;

    public Win32SelectionCaptureService(
        IClipboardService clipboard,
        ISettingsService settings,
        DoubleCopyState doubleCopyState,
        IForegroundWindowService foreground,
        TargetWindowState targetWindow,
        IAppLogger? logger = null)
        : this(new SelectionCaptureCoordinator(
            clipboard,
            new Win32KeyboardSimulator(),
            new TaskCaptureScheduler(),
            settings,
            logger,
            doubleCopyState,
            foreground,
            targetWindow))
    {
    }

    internal Win32SelectionCaptureService(SelectionCaptureCoordinator coordinator)
    {
        _coordinator = coordinator;
    }

    public Task<string?> CaptureAsync(
        TriggerKind kind,
        CancellationToken cancellationToken = default)
        => _coordinator.CaptureAsync(kind, cancellationToken);
}
