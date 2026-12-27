using System.Globalization;
using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Localization;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests;

/// <summary>Pruebas del hito I2: paridad es/en, JsonLocalizationService y traductor de UI con IA.</summary>
public class LocalizationTests
{
    [Fact]
    public void NativeDictionaries_HaveExactKeyAndPlaceholderParity()
    {
        var es = EmbeddedLocaleCatalog.Load("es");
        var en = EmbeddedLocaleCatalog.Load("en");

        Assert.NotEmpty(es);
        Assert.Equal(es.Count, en.Count);
        Assert.Equal(es.Keys.OrderBy(k => k), en.Keys.OrderBy(k => k));

        var invariantKeys = new[]
        {
            "Main.Title", "Main.Auto", "Main.ProviderWithModel",
            "Settings.EndpointWatermark", "Settings.AvailableLanguagesWatermark",
            "Tray.ToolTip", "Status.CompletedPair"
        };

        foreach (var key in es.Keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(es[key]));
            Assert.False(string.IsNullOrWhiteSpace(en[key]));
            Assert.Equal(Placeholders(es[key]), Placeholders(en[key]));
            if (invariantKeys.Contains(key))
            {
                Assert.Equal(es[key], en[key]);
            }
        }
    }

    [Fact]
    public async Task JsonLocalizationService_FallsBackToEnThenEsThenKey()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var loc = new JsonLocalizationService(paths, new FakeSettingsService());
            loc.SetLanguage("en");

            Assert.Equal("Ready", loc.Get("Status.Ready"));
            Assert.Equal("Missing.Key", loc.Get("Missing.Key"));
            Assert.Equal("Connection successful. Test: hola", loc.Get("Settings.TestConnectionSuccess", "hola"));

            await File.WriteAllTextAsync(
                Path.Combine(paths.LocalesDirectory, "en.json"),
                """{"Status.Ready": "Overridden"}""");
            await File.WriteAllTextAsync(
                Path.Combine(paths.LocalesDirectory, "es.json"),
                """{"Custom.OnlyEs": "Solo español"}""");
            await File.WriteAllTextAsync(
                Path.Combine(paths.LocalesDirectory, "xx.json"),
                """{"Status.Ready": "XX"}""");
            await loc.ReloadAsync();

            Assert.Equal("Overridden", loc.Get("Status.Ready"));
            Assert.Equal("Solo español", loc.Get("Custom.OnlyEs"));
            loc.SetLanguage("xx");
            Assert.Equal("XX", loc.Get("Status.Ready"));
            Assert.Equal("Connection", loc.Get("Settings.TabConnection")); // fallback a en
            Assert.Equal("Solo español", loc.Get("Custom.OnlyEs")); // fallback a es
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task JsonLocalizationService_EnsureEditableFileAndDeleteOverride()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var loc = new JsonLocalizationService(paths, new FakeSettingsService());

            Assert.False(loc.HasCustomOverride("es"));
            var file = await loc.EnsureEditableFileAsync("es");
            Assert.True(loc.HasCustomOverride("es"));
            Assert.Equal(Path.Combine(paths.LocalesDirectory, "es.json"), file);
            Assert.True(File.Exists(file));

            using (var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file)))
            {
                Assert.Equal(EmbeddedLocaleCatalog.Load("es").Count, doc.RootElement.EnumerateObject().Count());
            }

            await File.WriteAllTextAsync(file, """{"Status.Ready": "Personalizado"}""");
            await loc.ReloadAsync();
            loc.SetLanguage("es");
            Assert.Equal("Personalizado", loc.Get("Status.Ready"));

            Assert.True(loc.DeleteOverride("es"));
            Assert.False(loc.HasCustomOverride("es"));
            Assert.Equal("Listo", loc.Get("Status.Ready"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void JsonLocalizationService_UsesSystemCultureWhenUiLanguageIsNull()
    {
        var root = NewTempDirectory();
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var paths = new UserDataPaths(root);
            CultureInfo.CurrentUICulture = new CultureInfo("es-ES");
            var spanish = new JsonLocalizationService(paths, new FakeSettingsService());
            Assert.Equal("es", spanish.CurrentLanguage);

            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            var english = new JsonLocalizationService(paths, new FakeSettingsService());
            Assert.Equal("en", english.CurrentLanguage);

            var explicitLanguage = new JsonLocalizationService(paths, new FakeSettingsService(
                Defaults.CreateAppSettings() with { Ui = Defaults.CreateAppSettings().Ui with { UiLanguage = "es" } }));
            Assert.Equal("es", explicitLanguage.CurrentLanguage);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void JsonLocalizationService_SetLanguage_RaisesLanguageChanged()
    {
        var root = NewTempDirectory();
        try
        {
            var loc = new JsonLocalizationService(new UserDataPaths(root), new FakeSettingsService());
            var changes = 0;
            loc.LanguageChanged += (_, _) => changes++;

            loc.SetLanguage("en");
            loc.SetLanguage("en");
            loc.SetLanguage("es");

            Assert.Equal(2, changes);
            Assert.Equal("es", loc.CurrentLanguage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task LlmUiTranslationService_WithMockProvider_GeneratesValidatedJsonInBatches()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var loc = new JsonLocalizationService(paths, new FakeSettingsService());
            var provider = new MockProvider
            {
                ResponseFactory = prompt => BuildMockResponse(prompt)
            };
            var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
            {
                Provider = new ProviderSettings("Mock", "mock-model", null)
            });
            var service = new LlmUiTranslationService(
                new MockProviderRegistry(provider), settings, loc, paths, new RecordingLoggerStub());
            var progress = new List<string>();

            // "Français" no es BCP 47: primero se resuelve el código con el modelo.
            var report = await service.GenerateTranslationAsync(
                "Français", progress: new SyncProgress(progress));

            Assert.Equal("fr", report.LanguageCode);
            Assert.Equal(Path.Combine(paths.LocalesDirectory, "fr.json"), report.FilePath);
            Assert.Equal(EmbeddedLocaleCatalog.Load("en").Count, report.TotalKeys);
            Assert.Equal(report.TotalKeys - 1, report.TranslatedKeys); // un valor sin placeholder se descarta
            Assert.True(provider.CallCount >= 5); // 1 resolución + 4 lotes
            Assert.Contains("Traduciendo interfaz a fr…", progress);
            Assert.Contains("Lote 1 de 5 (fr)…", progress);
            Assert.Contains("Lote 5 de 5 (fr)…", progress);
            Assert.Equal("Traduciendo interfaz a {0}…", EmbeddedLocaleCatalog.Load("es")["Settings.TranslatingUiTo"]);
            Assert.Equal("Lote {0} de {1} ({2})…", EmbeddedLocaleCatalog.Load("es")["Settings.TranslatingUiBatch"]);
            Assert.Equal("Translating interface to {0}…", EmbeddedLocaleCatalog.Load("en")["Settings.TranslatingUiTo"]);
            Assert.Equal("Batch {0} of {1} ({2})…", EmbeddedLocaleCatalog.Load("en")["Settings.TranslatingUiBatch"]);

            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(report.FilePath));
            var values = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
            Assert.DoesNotContain("Settings.UiTranslationSuccess", values);
            Assert.DoesNotContain("ClaveInventada", values);
            Assert.StartsWith("[FR] ", values["Status.Ready"]);
            Assert.Equal("[FR] {0} model(s) available.", values["Settings.ListModelsCount"]);
            Assert.Contains("fr", loc.AvailableLanguages);

            loc.SetLanguage("fr");
            Assert.Equal("[FR] Ready", loc.Get("Status.Ready"));
            Assert.Equal("[FR] Connection", loc.Get("Settings.TabConnection")); // clave descartada → fallback en
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("```json\n{\"Status.Ready\":\"Ready\"}\n```", "Ready")]
    [InlineData("Here: {\"Status.Ready\":\"Ready\"} thanks", "Ready")]
    [InlineData("not json at all", null)]
    public void ExtractJsonObject_ToleratesMarkdownAndRejectsGarbage(string response, string? expected)
    {
        var parsed = LlmUiTranslationService.ExtractJsonObject(response);
        if (expected is null)
        {
            Assert.Empty(parsed);
        }
        else
        {
            Assert.Equal(expected, parsed["Status.Ready"]);
        }
    }

    [Theory]
    [InlineData("{0} entrada(s)", "[FR] {0} entradas", true)]
    [InlineData("{0} de {1}", "{1} de {0}", true)]
    [InlineData("{0} de {1}", "{0} de", false)]
    [InlineData("Sin marcadores", "Con {0}", false)]
    public void PlaceholdersMatch_ValidatesTokens(string original, string translated, bool expected)
        => Assert.Equal(expected, LlmUiTranslationService.PlaceholdersMatch(original, translated));

    private static IEnumerable<string> BuildMockResponse(TranslationPrompt prompt)
    {
        if (prompt.SystemPrompt.Contains("language code resolver", StringComparison.Ordinal))
        {
            yield return "```\nfr\n```";
            yield break;
        }

        using var batch = JsonDocument.Parse(prompt.UserText);
        var translated = new Dictionary<string, string>();
        foreach (var property in batch.RootElement.EnumerateObject())
        {
            if (property.Name == "Settings.UiTranslationSuccess")
            {
                // Valor inválido: omite el placeholder {0} y debe descartarse.
                translated[property.Name] = "[FR] sin placeholders";
                continue;
            }

            translated[property.Name] = "[FR] " + property.Value.GetString();
        }

        translated["ClaveInventada"] = "No debe guardarse";
        yield return "```json\n" + JsonSerializer.Serialize(translated) + "\n```";
    }

    private static IReadOnlyList<string> Placeholders(string text)
        => System.Text.RegularExpressions.Regex.Matches(text, @"\{\d+\}")
            .Select(match => match.Value)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "qtn-loc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class SyncProgress(List<string> lines) : IProgress<string>
    {
        public void Report(string value) => lines.Add(value);
    }

    private sealed class RecordingLoggerStub : Infrastructure.Diagnostics.IAppLogger
    {
        public string LogDirectory => Path.GetTempPath();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? exception = null) { }
    }
}
