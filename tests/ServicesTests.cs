using System.Text.Json;
using QTranslateNext.Core.Models;
using QTranslateNext.Core.Services;
using QTranslateNext.Infrastructure.Language;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests;

public class ServicesTests
{
    [Fact]
    public void LanguageResolver_AutoDetectsPrimaryAndUsesSecondary()
    {
        var settings = new FakeSettingsService();
        var resolver = new LanguageResolver(new FakeLanguageDetector("es"), settings);

        var pair = resolver.Resolve("Hola", "auto", null);

        Assert.Equal("es", pair.Source);
        Assert.Equal("en", pair.Target);
        Assert.Equal(0.99, pair.DetectionConfidence, 2);
    }

    [Fact]
    public void LanguageResolver_AutoDetectsNonPrimaryAndUsesPrimary()
    {
        var resolver = new LanguageResolver(new FakeLanguageDetector("fr"), new FakeSettingsService());

        var pair = resolver.Resolve("Bonjour", "auto", null);

        Assert.Equal("fr", pair.Source);
        Assert.Equal("es", pair.Target);
    }

    [Fact]
    public void LanguageResolver_ExplicitSourceAndTargetAreRespected()
    {
        var resolver = new LanguageResolver(new FakeLanguageDetector("es"), new FakeSettingsService());

        var pair = resolver.Resolve("Text", "en", "de");

        Assert.Equal("en", pair.Source);
        Assert.Equal("de", pair.Target);
        Assert.Equal(1.0, pair.DetectionConfidence);
    }

    [Fact]
    public void LanguageResolver_AutoAsTargetIsTreatedAsUnset()
    {
        var resolver = new LanguageResolver(new FakeLanguageDetector("es"), new FakeSettingsService());

        var pair = resolver.Resolve("Hola", "auto", "auto");

        Assert.Equal("en", pair.Target);
    }

    [Fact]
    public void LanguageResolver_NullOrEmptySourceIsTreatedAsAuto()
    {
        var resolver = new LanguageResolver(new FakeLanguageDetector("es"), new FakeSettingsService());

        var fromNull = resolver.Resolve("Hola", null!, null);
        var fromEmpty = resolver.Resolve("Hola", "   ", string.Empty);

        Assert.Equal("es", fromNull.Source);
        Assert.Equal("en", fromNull.Target);
        Assert.Equal("es", fromEmpty.Source);
        Assert.Equal("en", fromEmpty.Target);
    }

    [Fact]
    public void LinguaDetector_UsesConfiguredLanguagesBeyondDefaultSix()
    {
        var detector = new LinguaLanguageDetector(["pt-BR", "de", "ja", "ru"]);

        var german = detector.Detect(
            "Der Hund läuft schnell durch den Park und liest eine alte Zeitung.");
        var russian = detector.Detect(
            "Это предложение написано на русском языке и содержит несколько слов.");

        Assert.Equal("de", german.Language);
        Assert.Equal("ru", russian.Language);
        Assert.True(german.Confidence > 0);
        Assert.True(russian.Confidence > 0);
    }

    [Fact]
    public void LinguaModels_AreEmbeddedForSingleFilePublish()
    {
        var resources = typeof(LinguaLanguageDetector).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("LinguaModels.", StringComparison.Ordinal))
            .ToArray();

        Assert.True(resources.Length > 300, $"Solo {resources.Length} modelos incrustados.");
        Assert.Contains(resources, name => name.Contains("bigrams", StringComparison.Ordinal));
        Assert.Contains(resources, name => name.Contains("unigrams", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Terminology_FindMatchesUsesWholeWordsAndLongestFirst()
    {
        var repository = new InMemoryTerminologyRepository
        {
            Entries =
            [
                Term("repository", "repositorio", "en", "es"),
                Term("pull request", "solicitud de cambios", "en", "es"),
                Term("repo", "repositorio corto", "en", "es")
            ]
        };
        var service = new TerminologyService(repository);
        await service.ReloadAsync();

        var matches = service.FindMatches("Un pull request y repository", "en", "es");

        Assert.Equal(["pull request", "repository"], matches.Select(m => m.SourceTerm));
    }

    [Fact]
    public async Task Terminology_FindMatchesRespectsMaxTerms()
    {
        var repository = new InMemoryTerminologyRepository
        {
            Entries =
            [
                Term("repository", "repositorio", "en", "es"),
                Term("commit", "confirmación", "en", "es")
            ]
        };
        var service = new TerminologyService(repository);
        await service.ReloadAsync();

        var matches = service.FindMatches("repository and commit", "en", "es", maxTerms: 1);

        Assert.Single(matches);
        Assert.Equal("repository", matches[0].SourceTerm);
    }

    [Fact]
    public async Task Terminology_DoesNotMatchInsideLongerWords()
    {
        var repository = new InMemoryTerminologyRepository
        {
            Entries = [Term("repository", "repositorio", "en", "es")]
        };
        var service = new TerminologyService(repository);
        await service.ReloadAsync();

        Assert.Empty(service.FindMatches("repositories", "en", "es"));
        Assert.Single(service.FindMatches("REPOSITORY", "en", "es"));
    }

    [Fact]
    public async Task Terminology_FiltersByLanguagePair()
    {
        var repository = new InMemoryTerminologyRepository
        {
            Entries = [Term("repository", "repositorio", "en", "es")]
        };
        var service = new TerminologyService(repository);
        await service.ReloadAsync();

        Assert.Empty(service.FindMatches("repository", "es", "en"));
    }

    [Fact]
    public async Task Terminology_ImportAcceptsArrayAndWrappedDocument()
    {
        var path = Path.Combine(Path.GetTempPath(), "qtn-terms-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var repository = new InMemoryTerminologyRepository();
            var service = new TerminologyService(repository);

            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(
                new[] { Term("repository", "repositorio", "en", "es") }));
            await service.ImportAsync(path);
            Assert.Single(service.Search("repository"));

            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new
            {
                entries = new[] { Term("commit", "confirmación", "en", "es") }
            }));
            await service.ImportAsync(path);

            Assert.Empty(service.Search("repository"));
            Assert.Single(service.Search("commit"));
            Assert.Single(repository.Entries);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void PromptBuilder_IncludesLanguagesTermsAndOnlyTranslationRule()
    {
        var builder = new PromptBuilder(new FakePromptRepository());
        var profile = Defaults.CreateProfiles()[0];
        var terms = new[] { Term("repository", "repositorio", "en", "es") };

        var prompt = builder.Build("Use repository", new LanguagePair("en", "es", 0.9), profile, terms);

        Assert.Contains("Idioma de origen: en", prompt.SystemPrompt, StringComparison.Ordinal);
        Assert.Contains("Idioma de destino: es", prompt.SystemPrompt, StringComparison.Ordinal);
        Assert.Contains("repository → repositorio", prompt.SystemPrompt, StringComparison.Ordinal);
        Assert.Contains("Conserva exactamente el formato", prompt.SystemPrompt, StringComparison.Ordinal);
        Assert.Contains("Devuelve solo la traducción", prompt.SystemPrompt, StringComparison.Ordinal);
        Assert.Equal("Use repository", prompt.UserText);
    }

    [Fact]
    public void PromptBuilder_PreserveFormattingIsOptional()
    {
        var builder = new PromptBuilder(new FakePromptRepository());
        var informal = Defaults.CreateProfiles().Single(p => p.Name == "Informal");

        var prompt = builder.Build("Hola", new LanguagePair("es", "en", 1), informal, []);

        Assert.DoesNotContain("Conserva exactamente el formato", prompt.SystemPrompt, StringComparison.Ordinal);
    }

    private static TermEntry Term(string source, string target, string sourceLang, string targetLang) =>
        new(source, target, sourceLang, targetLang, [], true, DateTime.UtcNow, null);
}
