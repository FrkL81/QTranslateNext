using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Platform;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.Platform;

public class TextReplacementCoordinatorTests
{
    private static (FakeForegroundWindow Foreground, IntPtr Hwnd) ExternalForeground()
    {
        var hwnd = new IntPtr(1234);
        var foreground = new FakeForegroundWindow(hwnd);
        foreground.ValidWindows.Add(hwnd);
        foreground.ProcessIds[hwnd] = 9999;
        return (foreground, hwnd);
    }

    private static TextReplacementCoordinator Coordinator(
        FakeClipboard clipboard,
        FakeKeyboard keyboard,
        FakeScheduler scheduler,
        FakeForegroundWindow foreground,
        TargetWindowState target,
        RecordingLogger logger,
        FakeSettingsService? settings = null)
        => new(
            clipboard,
            keyboard,
            scheduler,
            settings ?? new FakeSettingsService(),
            foreground,
            target,
            logger);

    [Fact]
    public async Task HappyPath_WaitsModifiers_HidesBeforePaste_RestoresClipboard()
    {
        var clipboard = new FakeClipboard("portapapeles original");
        var keyboard = new FakeKeyboard();
        var scheduler = new FakeScheduler();
        var logger = new RecordingLogger();
        var (foreground, hwnd) = ExternalForeground();
        var target = new TargetWindowState();
        target.Set(hwnd);
        keyboard.SetHeld(CaptureModifier.Control, CaptureModifier.Shift);

        var events = new List<string>();
        var delays = 0;
        scheduler.OnDelay = () =>
        {
            delays++;
            if (delays >= 2)
            {
                keyboard.SetHeld();
            }
        };
        keyboard.OnPaste = () => events.Add("paste");

        var coordinator = Coordinator(
            clipboard, keyboard, scheduler, foreground, target, logger);
        coordinator.ModifierTimeout = TimeSpan.FromMilliseconds(100);

        var replaced = await coordinator.ReplaceAsync(
            "traducción de prueba",
            () => events.Add("hide"));

        Assert.True(replaced);
        Assert.Equal(["hide", "paste"], events);
        Assert.Equal("portapapeles original", clipboard.Text);
        Assert.Equal(IntPtr.Zero, target.Current);
        Assert.Single(foreground.FocusRequests);
        Assert.Equal(hwnd, foreground.FocusRequests[0]);
        Assert.True(scheduler.ElapsedMilliseconds >= 220);
        Assert.Contains(logger.Lines, line => line.Contains("clipboardRestored=True", StringComparison.Ordinal));
        Assert.Contains(logger.Lines, line => line.Contains("replace succeeded", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Lines, line => line.Contains("traducción de prueba", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClosedOrInvalidTarget_IsRejectedWithoutHidingOrPasting()
    {
        var clipboard = new FakeClipboard("portapapeles original");
        var keyboard = new FakeKeyboard();
        var (foreground, _) = ExternalForeground();
        var target = new TargetWindowState();
        target.Set(new IntPtr(9999));
        var logger = new RecordingLogger();
        var hidden = false;

        var coordinator = Coordinator(
            clipboard, keyboard, new FakeScheduler(), foreground, target, logger);

        Assert.False(coordinator.CanReplace);
        Assert.False(await coordinator.ReplaceAsync("traducción", () => hidden = true));

        Assert.False(hidden);
        Assert.Equal(0, keyboard.PasteCalls);
        Assert.Equal("portapapeles original", clipboard.Text);
        Assert.Contains(logger.Lines, line => line.Contains("replace rejected", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ForegroundNeverReturnsToTarget_DoesNotPasteAndRestoresClipboard()
    {
        var clipboard = new FakeClipboard("portapapeles original");
        var keyboard = new FakeKeyboard();
        var (foreground, hwnd) = ExternalForeground();
        foreground.Foreground = IntPtr.Zero;
        foreground.OnSetForeground = _ => false;
        var target = new TargetWindowState();
        target.Set(hwnd);
        var logger = new RecordingLogger();
        var hidden = false;

        var coordinator = Coordinator(
            clipboard, keyboard, new FakeScheduler(), foreground, target, logger);
        coordinator.FocusTimeout = TimeSpan.FromMilliseconds(60);

        var replaced = await coordinator.ReplaceAsync("traducción", () => hidden = true);

        Assert.False(replaced);
        Assert.True(hidden);
        Assert.Equal(0, keyboard.PasteCalls);
        Assert.Equal("portapapeles original", clipboard.Text);
        Assert.Equal(IntPtr.Zero, target.Current);
        Assert.Contains(logger.Lines, line =>
            line.Contains("foreground-not-restored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RestoreClipboardFalse_LeavesTranslationOnClipboard()
    {
        var clipboard = new FakeClipboard("portapapeles original");
        var keyboard = new FakeKeyboard();
        var (foreground, hwnd) = ExternalForeground();
        var target = new TargetWindowState();
        target.Set(hwnd);
        var logger = new RecordingLogger();
        var current = Defaults.CreateAppSettings();
        var settings = new FakeSettingsService(current with
        {
            Hotkeys = current.Hotkeys with { RestoreClipboard = false }
        });

        var coordinator = Coordinator(
            clipboard, keyboard, new FakeScheduler(), foreground, target, logger, settings);

        Assert.True(await coordinator.ReplaceAsync("traducción", () => { }));
        Assert.Equal("traducción", clipboard.Text);
        Assert.DoesNotContain(logger.Lines, line =>
            line.Contains("clipboardRestored=True", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmptyText_IsRejectedWithoutTouchingClipboard()
    {
        var clipboard = new FakeClipboard("portapapeles original");
        var keyboard = new FakeKeyboard();
        var (foreground, hwnd) = ExternalForeground();
        var target = new TargetWindowState();
        target.Set(hwnd);
        var coordinator = Coordinator(
            clipboard, keyboard, new FakeScheduler(), foreground, target, new RecordingLogger());

        Assert.False(await coordinator.ReplaceAsync(string.Empty, () => { }));
        Assert.Equal(0, keyboard.PasteCalls);
        Assert.Equal("portapapeles original", clipboard.Text);
    }

    [Fact]
    public void ClearTarget_RemovesTheCapturedWindow()
    {
        var (foreground, hwnd) = ExternalForeground();
        var target = new TargetWindowState();
        target.Set(hwnd);
        var coordinator = Coordinator(
            new FakeClipboard(), new FakeKeyboard(), new FakeScheduler(),
            foreground, target, new RecordingLogger());

        Assert.True(coordinator.CanReplace);
        coordinator.ClearTarget();

        Assert.False(coordinator.CanReplace);
    }
}
