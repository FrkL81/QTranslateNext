using QTranslateNext.Core;

namespace QTranslateNext.Tests;

public class CacheKeysTests
{
    private const string Text = "Hola mundo";
    private const string Source = "es";
    private const string Target = "en";
    private const string Provider = "OpenAICompatible";
    private const string Model = "gpt-4o-mini";
    private const string Prompt = "Traduce solo el texto.";

    private static string Key(
        string? text = Text,
        string? source = Source,
        string? target = Target,
        string? provider = Provider,
        string? model = Model,
        string? prompt = Prompt)
        => CacheKeys.Compute(text!, source!, target!, provider!, model!, prompt!);

    [Fact]
    public void Compute_IsDeterministic()
        => Assert.Equal(Key(), Key());

    [Fact]
    public void Compute_ReturnsLowercaseSha256Hex()
    {
        var key = Key();
        Assert.Equal(64, key.Length);
        Assert.Matches("^[0-9a-f]{64}$", key);
    }

    [Fact]
    public void Compute_ChangesWithText()
        => Assert.NotEqual(Key(), Key(text: "Hola mundo!"));

    [Fact]
    public void Compute_IsCaseSensitiveOnText()
        => Assert.NotEqual(Key(), Key(text: "hola mundo"));

    [Fact]
    public void Compute_ChangesWithSourceAndTarget()
    {
        Assert.NotEqual(Key(), Key(source: "en"));
        Assert.NotEqual(Key(), Key(target: "fr"));
    }

    [Fact]
    public void Compute_ChangesWithProviderModelAndPrompt()
    {
        Assert.NotEqual(Key(), Key(provider: "Ollama"));
        Assert.NotEqual(Key(), Key(model: "otro-modelo"));
        Assert.NotEqual(Key(), Key(prompt: "Otra instrucción."));
    }

    [Fact]
    public void Compute_NormalizesCrLfToLf()
        => Assert.Equal(Key(text: "Una\r\ndos\n"), Key(text: "Una\ndos\n"));

    [Fact]
    public void Compute_DoesNotTrimInternalOrOuterWhitespace()
    {
        Assert.NotEqual(Key(), Key(text: " Hola mundo"));
        Assert.NotEqual(Key(text: "a b"), Key(text: "ab"));
    }

    [Fact]
    public void Compute_ThrowsOnNullArgument()
        => Assert.Throws<ArgumentNullException>(() => CacheKeys.Compute(
            null!, Source, Target, Provider, Model, Prompt));
}
