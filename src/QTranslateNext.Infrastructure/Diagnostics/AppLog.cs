namespace QTranslateNext.Infrastructure.Diagnostics;

/// <summary>
/// Punto de acceso global al log antes de que exista el contenedor de DI.
/// Se inicializa en Program.Main y luego se registra la misma instancia en DI.
/// </summary>
public static class AppLog
{
    private static readonly IAppLogger Null = new NullAppLogger();
    private static IAppLogger? _current;

    public static IAppLogger Current => Volatile.Read(ref _current) ?? Null;

    public static void Use(IAppLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        Volatile.Write(ref _current, logger);
    }

    /// <summary>Solo para pruebas: restaura el logger nulo.</summary>
    public static void ResetForTests() => Volatile.Write(ref _current, null);

    private sealed class NullAppLogger : IAppLogger
    {
        public string LogDirectory => string.Empty;

        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }

        public void Error(string message, Exception? exception = null)
        {
        }
    }
}
