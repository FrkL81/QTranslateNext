namespace QTranslateNext.Infrastructure.Diagnostics;

/// <summary>Niveles del log local; no hay telemetría ni envío externo.</summary>
public enum AppLogLevel
{
    Info,
    Warn,
    Error
}

/// <summary>
/// Escritor de log local de QTranslateNext. Las implementaciones deben ser seguras
/// para varios hilos y no incluir contenido de traducciones (spec §4.6).
/// </summary>
public interface IAppLogger
{
    /// <summary>Carpeta donde se escriben los archivos de log diarios.</summary>
    string LogDirectory { get; }

    void Info(string message);

    void Warn(string message);

    void Error(string message, Exception? exception = null);
}
