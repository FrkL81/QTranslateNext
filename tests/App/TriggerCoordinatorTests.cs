using QTranslateNext.App.Services;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.App;

public sealed class TriggerCoordinatorTests
{
    [Fact]
    public async Task Captures_Before_Showing_Or_Activating_The_Window()
    {
        var window = new FakeTriggerWindow();
        var capture = new FakeSelectionCaptureService(window, "texto capturado");
        var coordinator = new TriggerCoordinator(capture, new RecordingLogger());

        var result = await coordinator.HandleAsync(TriggerKind.TranslateSelection, window);

        Assert.True(result.HasText);
        Assert.Equal("texto capturado", result.Text);
        Assert.False(capture.WindowWasShownAtCapture);
        Assert.Equal(
            ["capture", "restore", "show", "activate"],
            window.Calls.Where(call => call != "focus").ToArray());
        Assert.DoesNotContain("focus", window.Calls);
    }

    [Fact]
    public async Task Without_Text_Shows_Window_And_Focuses_Source()
    {
        var window = new FakeTriggerWindow();
        var capture = new FakeSelectionCaptureService(window, null);
        var coordinator = new TriggerCoordinator(capture, new RecordingLogger());

        var result = await coordinator.HandleAsync(TriggerKind.DoubleCopy, window);

        Assert.False(result.HasText);
        Assert.Null(result.Text);
        Assert.Equal(
            ["capture", "restore", "show", "activate", "focus"],
            window.Calls);
    }

    private sealed class FakeTriggerWindow : ITriggerWindow
    {
        public List<string> Calls { get; } = [];

        public bool Shown { get; private set; }

        public void RestoreFromMinimized() => Calls.Add("restore");

        public void Show()
        {
            Shown = true;
            Calls.Add("show");
        }

        public void Activate() => Calls.Add("activate");

        public void FocusSource() => Calls.Add("focus");
    }

    private sealed class FakeSelectionCaptureService : ISelectionCaptureService
    {
        private readonly FakeTriggerWindow _window;
        private readonly string? _text;

        public FakeSelectionCaptureService(FakeTriggerWindow window, string? text)
        {
            _window = window;
            _text = text;
        }

        public bool WindowWasShownAtCapture { get; private set; }

        public Task<string?> CaptureAsync(
            TriggerKind kind,
            CancellationToken cancellationToken = default)
        {
            WindowWasShownAtCapture = _window.Shown;
            _window.Calls.Add("capture");
            return Task.FromResult(_text);
        }
    }
}
