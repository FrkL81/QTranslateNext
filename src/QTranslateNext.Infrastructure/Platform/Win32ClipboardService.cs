using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>Portapapeles Win32 con contador de cambios (para detectar una copia completada).</summary>
[SupportedOSPlatform("windows")]
public sealed class Win32ClipboardService : IClipboardService
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    public Task<string?> ReadTextAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(RunSta(() =>
        {
            if (!NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                return null;
            }

            try
            {
                var handle = NativeMethods.GetClipboardData(CfUnicodeText);
                if (handle == IntPtr.Zero)
                {
                    return null;
                }

                var pointer = NativeMethods.GlobalLock(handle);
                if (pointer == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    return Marshal.PtrToStringUni(pointer);
                }
                finally
                {
                    NativeMethods.GlobalUnlock(handle);
                }
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }));

    public Task<bool> WriteTextAsync(string text, CancellationToken cancellationToken = default)
        => Task.FromResult(RunSta(() =>
        {
            ArgumentNullException.ThrowIfNull(text);
            var characters = text.ToCharArray();
            var handle = NativeMethods.GlobalAlloc(GmemMoveable, (nuint)((characters.Length + 1) * 2));
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            var pointer = NativeMethods.GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                NativeMethods.GlobalFree(handle);
                return false;
            }

            Marshal.Copy(characters, 0, pointer, characters.Length);
            Marshal.WriteInt16(pointer, characters.Length * 2, 0);
            NativeMethods.GlobalUnlock(handle);

            if (!NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                NativeMethods.GlobalFree(handle);
                return false;
            }

            try
            {
                NativeMethods.EmptyClipboard();
                if (NativeMethods.SetClipboardData(CfUnicodeText, handle) != IntPtr.Zero)
                {
                    handle = IntPtr.Zero; // El sistema toma posesión del buffer.
                    return true;
                }

                return false;
            }
            finally
            {
                NativeMethods.CloseClipboard();
                if (handle != IntPtr.Zero)
                {
                    NativeMethods.GlobalFree(handle);
                }
            }
        }));

    public long GetChangeCounter() => (long)NativeMethods.GetClipboardSequenceNumber();

    private static T RunSta<T>(Func<T> action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            AppLog.Current.Info($"clipboard op on UI STA thread {ThreadInfo.Current()}");
            return action();
        }

        AppLog.Current.Info($"clipboard op on dedicated STA thread {ThreadInfo.Current()}");
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw failure;
        }

        return result;
    }
}
