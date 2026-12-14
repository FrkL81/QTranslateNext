using System.Runtime.Versioning;
using Microsoft.Win32;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>Opción opcional "iniciar con Windows" (Registro del usuario actual).</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsStartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApplicationName = "QTranslateNext";

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

        if (key is null)
        {
            return;
        }

        if (enabled)
        {
            var executable = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executable))
            {
                key.SetValue(ApplicationName, $"\"{executable}\"");
            }
        }
        else
        {
            key.DeleteValue(ApplicationName, throwOnMissingValue: false);
        }
    }
}
