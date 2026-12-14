using QTranslateNext.Infrastructure.Diagnostics;

namespace QTranslateNext.Tests.Diagnostics;

public sealed class FileAppLoggerTests
{
    [Fact]
    public void Logger_Writes_Level_Thread_And_Exception_And_Purges_Old_Logs()
    {
        var root = Path.Combine(Path.GetTempPath(), "qtn-log-test-" + Guid.NewGuid().ToString("N"));
        var logs = Path.Combine(root, "logs");
        Directory.CreateDirectory(logs);
        var oldLog = Path.Combine(logs, "app-20200101.log");
        File.WriteAllText(oldLog, "old");

        try
        {
            var logger = new FileAppLogger(logs);

            logger.Info("arranque version=test apartment=STA");
            logger.Warn("captura sin texto");
            logger.Error("fallo deliberado", new InvalidOperationException("mensaje de prueba"));

            var content = File.ReadAllText(logger.CurrentFilePath);
            Assert.Contains("[INFO]", content, StringComparison.Ordinal);
            Assert.Contains("[WARN]", content, StringComparison.Ordinal);
            Assert.Contains("[ERROR]", content, StringComparison.Ordinal);
            Assert.Contains("thread=", content, StringComparison.Ordinal);
            Assert.Contains("apartment=", content, StringComparison.Ordinal);
            Assert.Contains("InvalidOperationException", content, StringComparison.Ordinal);
            Assert.False(File.Exists(oldLog));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DescribeText_Does_Not_Expose_Translated_Content()
    {
        const string translated = "Este texto no debe aparecer en el log";

        var described = LogSanitizer.DescribeText(translated);

        Assert.DoesNotContain(translated, described, StringComparison.Ordinal);
        Assert.Contains($"len={translated.Length}", described, StringComparison.Ordinal);
        Assert.Contains("sha256=", described, StringComparison.Ordinal);
        Assert.Equal(described, LogSanitizer.DescribeText(translated));
        Assert.Equal("len=0 sha256=empty", LogSanitizer.DescribeText(null));
    }

    [Fact]
    public void SafeUrl_Removes_Query_And_Fragment()
    {
        Assert.Equal(
            "http://localhost:31415/v1/models",
            LogSanitizer.SafeUrl("http://localhost:31415/v1/models?key=secreto#tabla"));
    }
}
