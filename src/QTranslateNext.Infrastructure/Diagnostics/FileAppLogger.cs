using System.Globalization;
using System.Text;

namespace QTranslateNext.Infrastructure.Diagnostics;

/// <summary>
/// Log de texto plano en %AppData%\QTranslateNext\logs\app-AAAAMMDD.log.
/// Rotación diaria por nombre de archivo y retención de 7 días, sin paquetes externos.
/// </summary>
public sealed class FileAppLogger : IAppLogger
{
    private const string FilePrefix = "app-";
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly object _sync = new();
    private DateTime _lastCleanupDay = DateTime.MinValue;

    public FileAppLogger(string logDirectory)
    {
        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            throw new ArgumentException("La carpeta de logs no puede estar vacía.", nameof(logDirectory));
        }

        LogDirectory = Path.GetFullPath(logDirectory);
        Directory.CreateDirectory(LogDirectory);
        CleanupLocked(DateTime.Now);
    }

    public string LogDirectory { get; }

    public string CurrentFilePath => Path.Combine(
        LogDirectory, $"{FilePrefix}{DateTime.Now:yyyyMMdd}.log");

    public void Info(string message) => Write(AppLogLevel.Info, message, null);

    public void Warn(string message) => Write(AppLogLevel.Warn, message, null);

    public void Error(string message, Exception? exception = null)
        => Write(AppLogLevel.Error, message, exception);

    private void Write(AppLogLevel level, string message, Exception? exception)
    {
        var now = DateTime.Now;
        var line = BuildLine(now, level, message, exception);

        lock (_sync)
        {
            CleanupLocked(now);
            File.AppendAllText(CurrentFilePathFor(now), line, Utf8NoBom);
        }
    }

    private static string BuildLine(
        DateTime now,
        AppLogLevel level,
        string message,
        Exception? exception)
    {
        var builder = new StringBuilder(256);
        builder.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
        builder.Append(" [").Append(level.ToString().ToUpperInvariant()).Append(']');
        builder.Append(" thread=").Append(Environment.CurrentManagedThreadId);
        builder.Append(" apartment=").Append(ThreadInfo.Apartment());
        builder.Append(" ").Append(LogSanitizer.SingleLine(message));

        if (exception is not null)
        {
            builder.Append(" exception=").Append(exception.GetType().FullName);
            builder.Append(" message=")
                .Append(LogSanitizer.SingleLine(exception.Message));
            if (!string.IsNullOrWhiteSpace(exception.StackTrace))
            {
                builder.Append(" stack=")
                    .Append(LogSanitizer.SingleLine(exception.StackTrace));
            }
        }

        builder.Append(Environment.NewLine);
        return builder.ToString();
    }

    private string CurrentFilePathFor(DateTime date)
        => Path.Combine(LogDirectory, $"{FilePrefix}{date:yyyyMMdd}.log");

    private void CleanupLocked(DateTime now)
    {
        if (_lastCleanupDay.Date == now.Date)
        {
            return;
        }

        _lastCleanupDay = now.Date;
        var cutoff = now.Date.AddDays(-7);

        foreach (var file in Directory.EnumerateFiles(LogDirectory, $"{FilePrefix}*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (name.Length <= FilePrefix.Length ||
                !name.StartsWith(FilePrefix, StringComparison.Ordinal) ||
                !DateTime.TryParseExact(
                    name[FilePrefix.Length..],
                    "yyyyMMdd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var fileDate) ||
                fileDate.Date >= cutoff)
            {
                continue;
            }

            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Un log antiguo en uso no impide escribir el actual.
            }
            catch (UnauthorizedAccessException)
            {
                // Igual que arriba: la limpieza es best-effort.
            }
        }
    }
}
