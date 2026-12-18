using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>Simulación real de Ctrl+C / Ctrl+Insert con códigos de escaneo.</summary>
[SupportedOSPlatform("windows")]
public sealed class Win32KeyboardSimulator : IKeyboardSimulator
{
    private const int VkControl = 0x11;
    private const int VkAlt = 0x12;
    private const int VkShift = 0x10;
    private const int VkWin = 0x5B;
    private const int VkC = 0x43;
    private const int VkV = 0x56;
    private const int VkInsert = 0x2D;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventExtended = 0x0001;
    private const uint MapVirtualKeyToScanCode = 0;

    public bool IsHeld(CaptureModifier modifier)
    {
        var virtualKey = modifier switch
        {
            CaptureModifier.Control => VkControl,
            CaptureModifier.Alt => VkAlt,
            CaptureModifier.Shift => VkShift,
            CaptureModifier.Win => VkWin,
            _ => throw new ArgumentOutOfRangeException(nameof(modifier))
        };

        return (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    }

    public void SendShortcut(CopyShortcut shortcut)
    {
        var key = shortcut switch
        {
            CopyShortcut.CtrlC => VkC,
            CopyShortcut.CtrlInsert => VkInsert,
            _ => throw new ArgumentOutOfRangeException(nameof(shortcut))
        };

        SendCtrlKey(key, shortcut == CopyShortcut.CtrlInsert ? KeyEventExtended : 0);
    }

    public void SendPaste() => SendCtrlKey(VkV, extended: 0);

    private static void SendCtrlKey(int key, uint extended)
    {
        var inputs = new[]
        {
            KeyInput(VkControl, keyUp: false, extended: 0),
            KeyInput(key, keyUp: false, extended),
            KeyInput(key, keyUp: true, extended),
            KeyInput(VkControl, keyUp: true, extended: 0)
        };

        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.Input>());
    }

    private static NativeMethods.Input KeyInput(int virtualKey, bool keyUp, uint extended) => new()
    {
        Type = 1,
        Data = new NativeMethods.InputUnion
        {
            Keyboard = new NativeMethods.KeyboardInput
            {
                VirtualKey = (ushort)virtualKey,
                ScanCode = (ushort)NativeMethods.MapVirtualKey((uint)virtualKey, MapVirtualKeyToScanCode),
                Flags = (keyUp ? KeyEventKeyUp : 0) | extended
            }
        }
    };
}
