namespace QTranslateNext.Infrastructure.Diagnostics;

/// <summary>Datos del hilo que se incluyen en el log de diagnóstico.</summary>
public static class ThreadInfo
{
    /// <summary>Describe el hilo actual con su apartment state para diagnosticar OLE/portapapeles.</summary>
    public static string Current()
        => $"thread={Environment.CurrentManagedThreadId} apartment={Apartment()}";

    public static string Apartment()
    {
        try
        {
            return Thread.CurrentThread.GetApartmentState().ToString();
        }
        catch (PlatformNotSupportedException)
        {
            return "Unknown";
        }
    }
}
