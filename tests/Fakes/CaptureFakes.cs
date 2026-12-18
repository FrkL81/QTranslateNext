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

    public string? Text => _text;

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

    public int PasteCalls { get; private set; }

    public Action? OnPaste { get; set; }

    public void SendPaste()
    {
        PasteCalls++;
        OnPaste?.Invoke();
    }
}

/// <summary>Ventana de origen simulada para las pruebas de reemplazo.</summary>
public sealed class FakeForegroundWindow(IntPtr initial = default) : IForegroundWindowService
{
    public IntPtr Foreground { get; set; } = initial;

    public HashSet<IntPtr> ValidWindows { get; } = [];

    public Dictionary<IntPtr, uint> ProcessIds { get; } = [];

    public List<IntPtr> FocusRequests { get; } = [];

    public Func<IntPtr, bool>? OnSetForeground { get; set; }

    public uint CurrentProcessId { get; set; } = 4242;

    public int GetForegroundCalls { get; private set; }

    public IntPtr GetForegroundWindow()
    {
        GetForegroundCalls++;
        return Foreground;
    }

    public bool IsWindowValid(IntPtr hwnd) => hwnd != IntPtr.Zero && ValidWindows.Contains(hwnd);

    public bool SetForegroundWindow(IntPtr hwnd)
    {
        FocusRequests.Add(hwnd);
        if (OnSetForeground?.Invoke(hwnd) ?? true)
        {
            Foreground = hwnd;
            return true;
        }

        return false;
    }

    public uint GetWindowProcessId(IntPtr hwnd)
        => hwnd != IntPtr.Zero && ProcessIds.TryGetValue(hwnd, out var pid) ? pid : 0;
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
