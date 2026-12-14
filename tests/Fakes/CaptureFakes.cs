using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Diagnostics;
using QTranslateNext.Infrastructure.Platform;

namespace QTranslateNext.Tests.Fakes;

public sealed class FakeClipboard : IClipboardService
{
    private string? _text;

    public FakeClipboard(string? initialText = null)
    {
        _text = initialText;
    }

    public long Counter { get; private set; } = 100;

    public List<string> Calls { get; } = [];

    public Task<string?> ReadTextAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("read");
        return Task.FromResult(_text);
    }

    public Task<bool> WriteTextAsync(string text, CancellationToken cancellationToken = default)
    {
        Calls.Add("write");
        _text = text;
        Counter++;
        return Task.FromResult(true);
    }

    public long GetChangeCounter()
    {
        Calls.Add("counter");
        return Counter;
    }

    public void SetTextFromSource(string text)
    {
        _text = text;
        Counter++;
    }
}

public sealed class FakeKeyboard : IKeyboardSimulator
{
    private CaptureModifier[] _held = [];

    public List<CopyShortcut> Calls { get; } = [];

    public Action<CopyShortcut>? OnShortcut { get; set; }

    public void SetHeld(params CaptureModifier[] modifiers) => _held = modifiers;

    public bool IsHeld(CaptureModifier modifier) => _held.Contains(modifier);

    public void SendShortcut(CopyShortcut shortcut)
    {
        Calls.Add(shortcut);
        OnShortcut?.Invoke(shortcut);
    }
}

public sealed class FakeScheduler : ICaptureScheduler
{
    public long ElapsedMilliseconds { get; private set; }

    public Action? OnDelay { get; set; }

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        ElapsedMilliseconds += (long)delay.TotalMilliseconds;
        OnDelay?.Invoke();
        return Task.CompletedTask;
    }
}

public sealed class RecordingLogger : IAppLogger
{
    public RecordingLogger(string directory = "C:\\tmp\\qtn-test-logs")
    {
        LogDirectory = directory;
    }

    public string LogDirectory { get; }

    public List<string> Lines { get; } = [];

    public void Info(string message) => Lines.Add("INFO " + message);

    public void Warn(string message) => Lines.Add("WARN " + message);

    public void Error(string message, Exception? exception = null)
        => Lines.Add("ERROR " + message + (exception is null ? string.Empty : " " + exception.GetType().Name));
}
