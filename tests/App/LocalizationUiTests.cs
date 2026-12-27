using System.Text.Json;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Localization;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.App;

/// <summary>Pruebas del hito I3: UI multilingüe en caliente y controles de Ajustes.</summary>
public class LocalizationUiTests
{
    [Fact]
    public async Task ChangingLanguage_UpdatesViewModelStringsWithoutRestart()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var loc = new JsonLocalizationService(paths, new FakeSettingsService());
            loc.SetLanguage("es");
            var settings = new FakeSettingsService();
            var history = new HistoryViewModel(new InMemoryHistory(), new InMemoryCache(), settings, loc);
            var viewModel = new MainWindowViewModel(
                new StubOrchestrator(), settings, new FakeClipboard(), history,
                localization: loc);

            Assert.Equal("Listo", viewModel.StatusText);
            Assert.Equal("Traducir", viewModel.Loc["Main.Translate"]);
            Assert.Equal("1 entrada(s)", history.Loc.Get("History.EntryCount", 1));

            loc.SetLanguage("en");

            Assert.Equal("Ready", viewModel.StatusText);
            Assert.Equal("Translate", viewModel.Loc["Main.Translate"]);
            Assert.Equal("0 entry/entries", history.StatusText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SettingsViewModel_ExposesLanguageControlsAndPersistsUiLanguage()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var loc = new JsonLocalizationService(paths, new FakeSettingsService());
            loc.SetLanguage("es");
            var settings = new FakeSettingsService();
            var viewModel = new SettingsViewModel(
                settings, new FakeSecretStore(), new MockProviderRegistry(new MockProvider()),
                paths, localization: loc);

            Assert.Contains("es", viewModel.UiLanguages);
            Assert.Contains("en", viewModel.UiLanguages);
            Assert.Contains("fr", viewModel.UiTranslationTargets);
            Assert.Contains("pt-BR", viewModel.UiTranslationTargets);
            Assert.NotNull(viewModel.TranslateUiCommand);
            Assert.NotNull(viewModel.OpenUiJsonCommand);
            Assert.NotNull(viewModel.OpenLocalesFolderCommand);
            Assert.NotNull(viewModel.ResetUiOverrideCommand);
            Assert.Equal(["Oscuro", "Claro", "Suave (intermedio)", "Sistema"],
                viewModel.Themes.Select(theme => theme.Label));
            Assert.Equal(["Cerca del cursor", "Última posición", "Centrada"],
                viewModel.Placements.Select(placement => placement.Label));

            viewModel.UseLlmDetectionFallback = false;
            viewModel.SelectedUiLanguage = "en";
            await viewModel.SaveCommand.ExecuteAsync(null);

            Assert.False(settings.Current.Languages.UseLlmDetectionFallback);
            Assert.Equal("en", settings.Current.Ui.UiLanguage);
            Assert.Equal("en", loc.CurrentLanguage);
            Assert.Equal("Dark", viewModel.Themes[0].Label);
            Assert.Equal("Near cursor", viewModel.Placements[0].Label);
            Assert.Equal("Version 0.9.0", viewModel.AboutVersionText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SettingsViewModel_TranslateUiCommand_GeneratesJsonAndSwitchesLanguage()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var loc = new JsonLocalizationService(paths, new FakeSettingsService());
            loc.SetLanguage("es");
            var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
            {
                Provider = new ProviderSettings("Mock", "mock-model", null)
            });
            var provider = new MockProvider
            {
                ResponseFactory = prompt => BuildTranslationResponse(prompt)
            };
            var translation = new LlmUiTranslationService(
                new MockProviderRegistry(provider), settings, loc, paths, new RecordingLoggerStub());
            var viewModel = new SettingsViewModel(
                settings, new FakeSecretStore(), new MockProviderRegistry(provider),
                paths, localization: loc, uiTranslationService: translation);

            viewModel.UiTranslationTarget = "fr";
            await viewModel.TranslateUiCommand.ExecuteAsync(null);

            Assert.Equal("fr", loc.CurrentLanguage);
            Assert.Equal("fr", viewModel.SelectedUiLanguage);
            // La traducción de UI es solo una previsualización hasta pulsar Guardar.
            Assert.Null(settings.Current.Ui.UiLanguage);
            Assert.True(viewModel.HasUiOverride);
            Assert.Contains("fr", viewModel.UiLanguages);
            Assert.Contains("Interface translated to fr", viewModel.UiTranslationMessage);
            Assert.True(File.Exists(Path.Combine(paths.LocalesDirectory, "fr.json")));

            viewModel.ResetUiOverrideCommand.Execute(null);
            Assert.False(File.Exists(Path.Combine(paths.LocalesDirectory, "fr.json")));
            Assert.False(viewModel.HasUiOverride);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task TranslateUi_ThenCancel_RevertsPreviewWithoutPersistingOrReactivatingOnReopen()
    {
        var root = NewTempDirectory();
        try
        {
            var (paths, loc, settings, provider, _) = CreateUiTranslationFixture(root);
            var viewModel = new SettingsViewModel(
                settings, new FakeSecretStore(), new MockProviderRegistry(provider),
                paths, localization: loc,
                uiTranslationService: new LlmUiTranslationService(
                    new MockProviderRegistry(provider), settings, loc, paths, new RecordingLoggerStub()));

            viewModel.UiTranslationTarget = "fr";
            await viewModel.TranslateUiCommand.ExecuteAsync(null);

            Assert.Equal("fr", loc.CurrentLanguage);
            Assert.Equal("fr", viewModel.SelectedUiLanguage);
            Assert.Null(settings.Current.Ui.UiLanguage);
            var jsonFile = Path.Combine(paths.LocalesDirectory, "fr.json");
            Assert.True(File.Exists(jsonFile));

            viewModel.CancelCommand.Execute(null);

            Assert.Equal("es", loc.CurrentLanguage);
            Assert.Null(settings.Current.Ui.UiLanguage);
            Assert.True(File.Exists(jsonFile), "el JSON generado debe conservarse en disco");

            // Reabrir Ajustes no debe reactivar el idioma cancelado.
            var reopened = new SettingsViewModel(
                settings, new FakeSecretStore(), new MockProviderRegistry(provider),
                paths, localization: loc);
            Assert.Equal("es", loc.CurrentLanguage);
            Assert.Equal("es", reopened.SelectedUiLanguage);
            Assert.Contains("fr", reopened.UiLanguages);
            reopened.CancelCommand.Execute(null);
            Assert.Equal("es", loc.CurrentLanguage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task TranslateUi_ThenRevertIfNotSaved_RevertsPreviewLikeClosingWithX()
    {
        var root = NewTempDirectory();
        try
        {
            var (paths, loc, settings, provider, _) = CreateUiTranslationFixture(root);
            var viewModel = new SettingsViewModel(
                settings, new FakeSecretStore(), new MockProviderRegistry(provider),
                paths, localization: loc,
                uiTranslationService: new LlmUiTranslationService(
                    new MockProviderRegistry(provider), settings, loc, paths, new RecordingLoggerStub()));

            viewModel.UiTranslationTarget = "fr";
            await viewModel.TranslateUiCommand.ExecuteAsync(null);

            Assert.Equal("fr", loc.CurrentLanguage);
            Assert.Null(settings.Current.Ui.UiLanguage);

            viewModel.RevertIfNotSaved();

            Assert.Equal("es", loc.CurrentLanguage);
            Assert.Null(settings.Current.Ui.UiLanguage);
            Assert.True(File.Exists(Path.Combine(paths.LocalesDirectory, "fr.json")));
            // Revertir dos veces (Cancel + Closing) es idempotente.
            viewModel.RevertIfNotSaved();
            Assert.Equal("es", loc.CurrentLanguage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task TranslateUi_ThenSaveAndClose_PersistsUiLanguageAndKeepsItOnReopen()
    {
        var root = NewTempDirectory();
        try
        {
            var (paths, loc, settings, provider, _) = CreateUiTranslationFixture(root);
            var viewModel = new SettingsViewModel(
                settings, new FakeSecretStore(), new MockProviderRegistry(provider),
                paths, localization: loc,
                uiTranslationService: new LlmUiTranslationService(
                    new MockProviderRegistry(provider), settings, loc, paths, new RecordingLoggerStub()));

            viewModel.UiTranslationTarget = "fr";
            await viewModel.TranslateUiCommand.ExecuteAsync(null);
            Assert.Null(settings.Current.Ui.UiLanguage);

            await viewModel.SaveAndCloseCommand.ExecuteAsync(null);

            Assert.Equal("fr", loc.CurrentLanguage);
            Assert.Equal("fr", settings.Current.Ui.UiLanguage);
            Assert.True(File.Exists(Path.Combine(paths.LocalesDirectory, "fr.json")));

            var reopened = new SettingsViewModel(
                settings, new FakeSecretStore(), new MockProviderRegistry(provider),
                paths, localization: loc);
            Assert.Equal("fr", reopened.SelectedUiLanguage);
            reopened.RevertIfNotSaved();
            Assert.Equal("fr", loc.CurrentLanguage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SettingsWindow_Closing_RevertsUnsavedUiPreview()
    {
        var code = File.ReadAllText(Path.Combine(
            FindRoot(), "src", "QTranslateNext.App", "SettingsWindow.axaml.cs"));
        Assert.Contains("Closing += (_, _) => viewModel.RevertIfNotSaved();", code);
    }

    [Fact]
    public void Xaml_UsesLocalizationBindingsForVisibleStrings()
    {
        var main = ReadView("MainWindow.axaml");
        var settings = ReadView("SettingsWindow.axaml");

        Assert.Contains("Loc[Main.Translate]", main);
        Assert.Contains("Loc[Main.Replace]", main);
        Assert.Contains("Loc[History.FavoritesOnly]", main);
        Assert.Contains("Loc[Main.SourceWatermark]", main);
        Assert.Contains("Loc[Settings.UseLlmDetectionFallback]", settings);
        Assert.Contains("Loc[Settings.UiLanguage]", settings);
        Assert.Contains("Loc[Settings.TranslateUi]", settings);
        Assert.Contains("Loc[Settings.OpenJson]", settings);
        Assert.Contains("Loc[Settings.OpenLocalesFolder]", settings);
        Assert.Contains("Loc[Settings.ResetOverride]", settings);
        Assert.Contains("IsEditable=\"True\"", settings);
        Assert.Contains("TranslateUiCommand", settings);
        Assert.Contains("OpenUiJsonCommand", settings);
        Assert.Contains("OpenLocalesFolderCommand", settings);
        Assert.Contains("ResetUiOverrideCommand", settings);

        Assert.DoesNotContain("Content=\"Traducir\"", main);
        Assert.DoesNotContain("Header=\"Acerca de\"", settings);
        Assert.DoesNotContain("Content=\"Guardar\"", settings);
        Assert.DoesNotContain("#", main);
        Assert.DoesNotContain("#", settings);
    }

    private static (
        UserDataPaths Paths,
        JsonLocalizationService Localization,
        FakeSettingsService Settings,
        MockProvider Provider,
        RecordingLoggerStub Logger) CreateUiTranslationFixture(string root)
    {
        var paths = new UserDataPaths(root);
        var loc = new JsonLocalizationService(paths, new FakeSettingsService());
        loc.SetLanguage("es");
        var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
        {
            Provider = new ProviderSettings("Mock", "mock-model", null)
        });
        var provider = new MockProvider
        {
            ResponseFactory = prompt => BuildTranslationResponse(prompt)
        };
        return (paths, loc, settings, provider, new RecordingLoggerStub());
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "QTranslateNext.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"No se encontró la raíz desde {AppContext.BaseDirectory}.");
    }

    private static IEnumerable<string> BuildTranslationResponse(TranslationPrompt prompt)
    {
        if (prompt.SystemPrompt.Contains("language code resolver", StringComparison.Ordinal))
        {
            yield return "fr";
            yield break;
        }

        using var batch = JsonDocument.Parse(prompt.UserText);
        var translated = new Dictionary<string, string>();
        foreach (var property in batch.RootElement.EnumerateObject())
        {
            translated[property.Name] = "[FR] " + property.Value.GetString();
        }

        yield return "```json\n" + System.Text.Json.JsonSerializer.Serialize(translated) + "\n```";
    }

    private static string ReadView(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "QTranslateNext.App", name);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(name);
    }

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "qtn-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class StubOrchestrator : ITranslationOrchestrator
    {
        public Task<TranslationResult> TranslateAsync(
            TranslationRequest request,
            IProgress<string>? partial = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new TranslationResult(
                "Hello", request.Text, "es", "en", request.ProfileName,
                "Mock", "mock-model", new string('a', 64), DateTime.UtcNow, false));
    }

    private sealed class RecordingLoggerStub : Infrastructure.Diagnostics.IAppLogger
    {
        public string LogDirectory => Path.GetTempPath();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? exception = null) { }
    }
}
