using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Platform;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.Platform;

public sealed class SelectionCaptureCoordinatorTests
{
    [Fact]
    public async Task Waits_For_Modifiers_Then_Copies_And_Restores_Clipboard()
    {
        var clipboard = new FakeClipboard("portapapeles original");
        var keyboard = new FakeKeyboard();
        var scheduler = new FakeScheduler();
        var logger = new RecordingLogger();
        keyboard.SetHeld(CaptureModifier.Control, CaptureModifier.Alt);

        var delays = 0;
        scheduler.OnDelay = () =>
        {
            delays++;
            if (delays >= 2)
            {
                keyboard.SetHeld();
            }
        };
        keyboard.OnShortcut = shortcut =>
        {
            if (shortcut == CopyShortcut.CtrlC)
            {
                clipboard.SetTextFromSource("texto seleccionado");
            }
        };

        var coordinator = new SelectionCaptureCoordinator(
            clipboard, keyboard, scheduler, new FakeSettingsService(), logger)
        {
            ModifierTimeout = TimeSpan.FromMilliseconds(100),
            FirstCopyTimeout = TimeSpan.FromMilliseconds(100)
        };

        var result = await coordinator.CaptureAsync(TriggerKind.TranslateSelection);

        Assert.Equal("texto seleccionado", result);
        Assert.Contains(CopyShortcut.CtrlC, keyboard.Calls);
        Assert.DoesNotContain(CopyShortcut.CtrlInsert, keyboard.Calls);
        Assert.Contains("write", clipboard.Calls);
        Assert.Contains(logger.Lines, line => line.Contains("modifiers released=True", StringComparison.Ordinal));
        Assert.Contains(logger.Lines, line => line.Contains("counterChanged=True", StringComparison.Ordinal));
        Assert.Contains(logger.Lines, line => line.Contains("clipboard restored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Falls_Back_To_CtrlInsert_When_First_Copy_Does_Not_Change_Counter()
    {
        var clipboard = new FakeClipboard("original");
        var keyboard = new FakeKeyboard();
        var scheduler = new FakeScheduler();
        var logger = new RecordingLogger();

        keyboard.OnShortcut = shortcut =>
        {
            if (shortcut == CopyShortcut.CtrlInsert)
            {
                clipboard.SetTextFromSource("copiado con insert");
            }
        };

        var coordinator = new SelectionCaptureCoordinator(
            clipboard, keyboard, scheduler, new FakeSettingsService(), logger)
        {
            FirstCopyTimeout = TimeSpan.FromMilliseconds(40),
            SecondCopyTimeout = TimeSpan.FromMilliseconds(80)
        };

        var result = await coordinator.CaptureAsync(TriggerKind.TranslateSelection);

        Assert.Equal("copiado con insert", result);
        Assert.Equal(
            [CopyShortcut.CtrlC, CopyShortcut.CtrlInsert],
            keyboard.Calls);
        Assert.Contains(logger.Lines, line => line.Contains("first copy failed", StringComparison.Ordinal));
        Assert.Contains(logger.Lines, line => line.Contains("method=Ctrl+Insert", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DoubleCopy_Accepts_Content_Already_Changed_Since_First_Copy()
    {
        var clipboard = new FakeClipboard("texto anterior");
        clipboard.SetTextFromSource("texto copiado por segunda vez");
        var logger = new RecordingLogger();
        var state = new DoubleCopyState();
        state.MarkTrigger(firstCounter: 100, triggerCounter: 101);

        var coordinator = new SelectionCaptureCoordinator(
            clipboard, new FakeKeyboard(), new FakeScheduler(),
            new FakeSettingsService(), logger, state);

        var result = await coordinator.CaptureAsync(TriggerKind.DoubleCopy);

        Assert.Equal("texto copiado por segunda vez", result);
        Assert.Contains(logger.Lines, line => line.Contains("changed=True", StringComparison.Ordinal));
        Assert.False(state.TryGetTrigger(out _, out _));
    }

    [Fact]
    public async Task DoubleCopy_Waits_For_The_New_Clipboard_Content()
    {
        var clipboard = new FakeClipboard("contenido anterior");
        var scheduler = new FakeScheduler();
        var logger = new RecordingLogger();
        var state = new DoubleCopyState();
        state.MarkTrigger(firstCounter: 100, triggerCounter: 100);
        scheduler.OnDelay = () => clipboard.SetTextFromSource("contenido nuevo");

        var coordinator = new SelectionCaptureCoordinator(
            clipboard, new FakeKeyboard(), scheduler,
            new FakeSettingsService(), logger, state)
        {
            DoubleCopyTimeout = TimeSpan.FromMilliseconds(80)
        };

        var result = await coordinator.CaptureAsync(TriggerKind.DoubleCopy);

        Assert.Equal("contenido nuevo", result);
        Assert.DoesNotContain("contenido anterior", result, StringComparison.Ordinal);
        Assert.Contains(logger.Lines, line => line.Contains("baseline=100", StringComparison.Ordinal));
        Assert.Contains(logger.Lines, line => line.Contains("changed=True", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Returns_Null_Without_Text_Unless_Fallback_Is_Enabled()
    {
        var clipboard = new FakeClipboard(" texto antiguo ");
        var keyboard = new FakeKeyboard();
        var scheduler = new FakeScheduler();
        var settings = new FakeSettingsService();
        var coordinator = new SelectionCaptureCoordinator(
            clipboard, keyboard, scheduler, settings, new RecordingLogger())
        {
            FirstCopyTimeout = TimeSpan.Zero,
            SecondCopyTimeout = TimeSpan.Zero
        };

        Assert.Null(await coordinator.CaptureAsync(TriggerKind.TranslateSelection));

        var current = settings.Current;
        settings.Set(current with
        {
            Hotkeys = current.Hotkeys with { UseClipboardFallback = true }
        });

        Assert.Equal(" texto antiguo ", await coordinator.CaptureAsync(TriggerKind.TranslateSelection));
    }
}
