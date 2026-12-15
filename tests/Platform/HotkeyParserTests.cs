using System.Runtime.Versioning;
using QTranslateNext.Infrastructure.Platform;

namespace QTranslateNext.Tests.Platform;

[SupportedOSPlatform("windows")]
public class HotkeyParserTests
{
    [Theory]
    [InlineData("F10", 0x79)]
    [InlineData("F11", 0x7A)]
    [InlineData("F12", 0x7B)]
    public void TryParseKey_AcceptsFunctionKeysTenToTwelve(string key, uint expected)
    {
        Assert.True(Win32HotkeyService.TryParseKey(key, out var virtualKey));
        Assert.Equal((uint)expected, virtualKey);
    }

    [Theory]
    [InlineData("Ctrl+F10")]
    [InlineData("Ctrl+Alt+F11")]
    [InlineData("Ctrl+Shift+F12")]
    public void TryParseGesture_AcceptsFunctionKeys(string gesture)
    {
        Assert.True(Win32HotkeyService.TryParseGesture(gesture, out var modifiers, out var key));
        Assert.NotEqual(0u, modifiers);
        Assert.InRange(key, 0x79u, 0x7Bu);
    }
}
