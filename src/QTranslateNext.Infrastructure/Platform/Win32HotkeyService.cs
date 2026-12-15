using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Atajos globales con RegisterHotKey en una ventana mensajera oculta, más un hook
/// WH_KEYBOARD_LL pasivo para la doble copia (nunca bloquea las teclas).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Win32HotkeyService : IHotkeyService
{
    private const uint WmHotkey = 0x0312;
    private const uint WmKeyDown = 0x0100;
    private const uint WmAppQuit = 0x8001;
    private const int WhKeyboardLl = 13;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const int VkControl = 0x11;
    private const int VkC = 0x43;
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly object _sync = new();
    private readonly IAppLogger _logger;
    private readonly IClipboardService _clipboard;
    private readonly DoubleCopyState _doubleCopyState;
    private NativeMethods.WindowProc? _windowProc;
    private NativeMethods.KeyboardHookProc? _hookProc;
    private Thread? _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly List<string> _errors = [];
    private IntPtr _hwnd;
    private IntPtr _hook;
    private string? _className;
    private HotkeySettings? _settings;
    private DateTime _lastCtrlC = DateTime.MinValue;
    private volatile bool _paused;

    public Win32HotkeyService(
        IClipboardService clipboard,
        DoubleCopyState doubleCopyState,
        IAppLogger? logger = null)
    {
        _clipboard = clipboard;
        _doubleCopyState = doubleCopyState;
        _logger = logger ?? AppLog.Current;
    }

    public IReadOnlyList<string> RegistrationErrors
    {
        get
        {
            lock (_sync)
            {
                return _errors.ToArray();
            }
        }
    }

    public event EventHandler<TriggerKind>? Triggered;

    public bool Start(HotkeySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _logger.Info(
            $"hotkeys start translate={settings.TranslateSelection} toggle={settings.ToggleWindow} " +
            $"doubleCopy={settings.DoubleCopyEnabled} {ThreadInfo.Current()}");
        Stop();

        lock (_sync)
        {
            _settings = settings;
            _errors.Clear();
            _lastCtrlC = DateTime.MinValue;
            _doubleCopyState.ClearTrigger();
            _paused = false;
        }

        _ready.Reset();
        _thread = new Thread(() => RunHotkeyLoop(settings))
        {
            IsBackground = true,
            Name = "QTranslateNext.Hotkeys"
        };
        _thread.Start();

        if (!_ready.Wait(TimeSpan.FromSeconds(3)))
        {
            AddError("Los atajos no se inicializaron a tiempo.");
        }

        var success = RegistrationErrors.Count == 0;
        _logger.Info($"hotkeys start result success={success} errors={string.Join(" | ", RegistrationErrors)}");
        return success;
    }

    public void Stop()
    {
        IntPtr handle;
        lock (_sync)
        {
            handle = _hwnd;
        }

        if (handle != IntPtr.Zero)
        {
            NativeMethods.PostMessage(handle, WmAppQuit, IntPtr.Zero, IntPtr.Zero);
        }

        _thread?.Join(TimeSpan.FromSeconds(1));
        _thread = null;

        lock (_sync)
        {
            _hwnd = IntPtr.Zero;
            _hook = IntPtr.Zero;
        }
    }

    public void SetPaused(bool paused) => _paused = paused;

    private void RunHotkeyLoop(HotkeySettings settings)
    {
        try
        {
            RunHotkeyLoopCore(settings);
        }
        catch (Exception exception)
        {
            _logger.Error($"hotkey thread failure {ThreadInfo.Current()}", exception);
            AddError("El hilo de atajos se detuvo: " + exception.Message);
        }
        finally
        {
            _ready.Set();
        }
    }

    private void RunHotkeyLoopCore(HotkeySettings settings)
    {
        var instance = NativeMethods.GetModuleHandle(null);
        _className = "QTNHotkeys_" + Guid.NewGuid().ToString("N");

        _windowProc = WindowProcedure;
        var windowClass = new NativeMethods.WindowClassEx
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.WindowClassEx>(),
            WindowProc = Marshal.GetFunctionPointerForDelegate(_windowProc),
            Instance = instance,
            ClassName = _className
        };

        if (NativeMethods.RegisterClassEx(ref windowClass) == 0)
        {
            AddError("No se pudo registrar la clase de ventana de atajos.");
            _ready.Set();
            return;
        }

        var handle = NativeMethods.CreateWindowEx(
            0, _className, string.Empty, 0, 0, 0, 0, 0,
            HwndMessage, IntPtr.Zero, instance, IntPtr.Zero);

        if (handle == IntPtr.Zero)
        {
            AddError("No se pudo crear la ventana oculta de atajos.");
            _ready.Set();
            return;
        }

        lock (_sync)
        {
            _hwnd = handle;
        }

        Register(settings.TranslateSelection, 1, "traducir selección");
        Register(settings.ToggleWindow, 2, "mostrar/ocultar ventana");

        if (settings.DoubleCopyEnabled)
        {
            _hookProc = KeyboardHookProcedure;
            var hook = NativeMethods.SetWindowsHookEx(
                WhKeyboardLl, _hookProc, instance, 0);
            if (hook == IntPtr.Zero)
            {
                AddError("No se pudo activar la detección de doble copia.");
            }
            else
            {
                lock (_sync)
                {
                    _hook = hook;
                }
            }
        }

        _ready.Set();

        while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessage(ref message);
        }

        NativeMethods.UnregisterHotKey(handle, 1);
        NativeMethods.UnregisterHotKey(handle, 2);
        IntPtr hookToRemove;
        lock (_sync)
        {
            hookToRemove = _hook;
            _hook = IntPtr.Zero;
        }

        if (hookToRemove != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(hookToRemove);
        }

        NativeMethods.DestroyWindow(handle);
        NativeMethods.UnregisterClass(_className, instance);
    }

    private void Register(string gesture, int id, string description)
    {
        if (!TryParseGesture(gesture, out var modifiers, out var key))
        {
            AddError($"Atajo '{gesture}' ({description}) no es válido.");
            _logger.Warn($"hotkey invalid gesture={gesture} description={description}");
            return;
        }

        IntPtr handle;
        lock (_sync)
        {
            handle = _hwnd;
        }

        if (!NativeMethods.RegisterHotKey(handle, id, modifiers, key))
        {
            AddError($"El atajo '{gesture}' ({description}) está ocupado por otra aplicación.");
            _logger.Warn($"hotkey registration failed gesture={gesture} description={description}");
            return;
        }

        _logger.Info($"hotkey registered id={id} gesture={gesture} description={description}");
    }

    private IntPtr WindowProcedure(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmHotkey)
        {
            var kind = wParam.ToInt32() == 1
                ? TriggerKind.TranslateSelection
                : TriggerKind.ToggleWindow;
            if (!_paused)
            {
                Triggered?.Invoke(this, kind);
            }

            return IntPtr.Zero;
        }

        if (message == WmAppQuit)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hWnd, message, wParam, lParam);
    }

    private IntPtr KeyboardHookProcedure(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            ObserveKeyboardHook(nCode, wParam, lParam);
        }
        catch (Exception exception)
        {
            // Un hook jamás debe lanzar excepciones hacia el sistema; el registro
            // ocurre fuera del camino normal del teclado.
            _logger.Error("keyboard hook failure", exception);
        }

        // Hook pasivo: la tecla siempre continúa hacia la aplicación destino.
        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>Solo anota la pulsación y la publica en el pool de hilos.</summary>
    private void ObserveKeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || wParam != (IntPtr)WmKeyDown)
        {
            return;
        }

        var keyboard = Marshal.PtrToStructure<NativeMethods.KeyboardHookStruct>(lParam);
        var preferences = _settings;
        if (keyboard.VirtualKeyCode != VkC ||
            (NativeMethods.GetAsyncKeyState(VkControl) & 0x8000) == 0 ||
            preferences is not { DoubleCopyEnabled: true } ||
            _paused)
        {
            return;
        }

        var observedAt = DateTime.UtcNow;
        ThreadPool.QueueUserWorkItem(_ => OnCtrlCObserved(observedAt));
    }

    /// <summary>Trabajo real fuera del hook: contadores, temporización y evento.</summary>
    private void OnCtrlCObserved(DateTime observedAt)
    {
        var settings = _settings;
        if (settings is not { DoubleCopyEnabled: true } || _paused)
        {
            return;
        }

        var counter = _clipboard.GetChangeCounter();
        bool isDouble;
        long firstCounter;

        lock (_sync)
        {
            isDouble = _lastCtrlC != DateTime.MinValue &&
                (observedAt - _lastCtrlC).TotalMilliseconds <= settings.DoubleCopyIntervalMs;
            firstCounter = _doubleCopyState.HasFirst
                ? _doubleCopyState.FirstCounter
                : counter;

            if (isDouble)
            {
                _doubleCopyState.MarkTrigger(firstCounter, counter);
                _lastCtrlC = DateTime.MinValue;
            }
            else
            {
                _doubleCopyState.MarkFirst(counter);
                _lastCtrlC = observedAt;
            }
        }

        if (!isDouble)
        {
            return;
        }

        _logger.Info(
            $"double copy detected at {observedAt:O} firstCounter={firstCounter} " +
            $"triggerCounter={counter} {ThreadInfo.Current()}");
        try
        {
            Triggered?.Invoke(this, TriggerKind.DoubleCopy);
        }
        catch (Exception exception)
        {
            _logger.Error("double copy event handler failed", exception);
        }
    }

    private void AddError(string message)
    {
        lock (_sync)
        {
            _errors.Add(message);
        }
    }

    public static bool TryParseGesture(string gesture, out uint modifiers, out uint key)
    {
        modifiers = 0;
        key = 0;
        if (string.IsNullOrWhiteSpace(gesture))
        {
            return false;
        }

        foreach (var part in gesture.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= ModControl;
                    break;
                case "alt":
                    modifiers |= ModAlt;
                    break;
                case "shift":
                    modifiers |= ModShift;
                    break;
                case "win":
                    modifiers |= ModWin;
                    break;
                default:
                    if (!TryParseKey(part, out key))
                    {
                        return false;
                    }

                    break;
            }
        }

        return key != 0;
    }

    public static bool TryParseKey(string key, out uint virtualKey)
    {
        virtualKey = 0;
        if (key.Length == 1 && char.IsLetterOrDigit(key[0]))
        {
            virtualKey = char.ToUpperInvariant(key[0]);
            return true;
        }

        switch (key.ToLowerInvariant())
        {
            case "space": virtualKey = 0x20; return true;
            case "enter": virtualKey = 0x0D; return true;
            case "esc":
            case "escape": virtualKey = 0x1B; return true;
            case "tab": virtualKey = 0x09; return true;
            case "backspace": virtualKey = 0x08; return true;
        }

        if (key.Length is >= 2 and <= 3 && key[0] is 'f' or 'F' &&
            int.TryParse(key[1..], out var functionKey) && functionKey is >= 1 and <= 12)
        {
            virtualKey = (uint)(0x70 + functionKey - 1);
            return true;
        }

        return false;
    }
}
