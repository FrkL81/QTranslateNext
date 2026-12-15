using System.Text;
using QTranslateNext.App;

namespace QTranslateNext.Tests.App;

public class AppIconTests
{
    [Fact]
    public void OfficialIcons_AreEmbeddedAsAvaloniaResources()
    {
        var assembly = typeof(AppIcons).Assembly;
        var texts = new List<string>();

        foreach (var name in assembly.GetManifestResourceNames())
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null)
            {
                continue;
            }

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var bytes = memory.ToArray();
            texts.Add(Encoding.UTF8.GetString(bytes));
            texts.Add(Encoding.Unicode.GetString(bytes));
        }

        Assert.Contains(texts, text => text.Contains("logo.ico", StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("logo.png", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, text => text.Contains("qtn.ico", StringComparison.Ordinal));
    }
}
