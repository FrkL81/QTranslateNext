using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Localization;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.App;

/// <summary>Regresiones de la auditoría de v0.9.0 (hito T2).</summary>
public class AuditFixTests
{
    [Fact]
    public async Task SelectedPlacement_InitializesFromPlacement_UpdatesAndPersists()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var loc = new JsonLocalizationService(paths, new FakeSettingsService());
            loc.SetLanguage("es");
            var defaults = Defaults.CreateAppSettings();
            var settings = new FakeSettingsService(defaults with
            {
                Ui = defaults.Ui with { Placement = WindowPlacement.Center }
            });
            var viewModel = new SettingsViewModel(
                settings, new FakeSecretStore(), new MockProviderRegistry(new MockProvider()),
                paths, localization: loc);

            Assert.Equal(WindowPlacement.Center, viewModel.Placement);
            Assert.NotNull(viewModel.SelectedPlacement);
            Assert.Equal(WindowPlacement.Center, viewModel.SelectedPlacement!.Value);
            Assert.Equal("Centrada", viewModel.SelectedPlacement.Label);

            viewModel.SelectedPlacement = viewModel.Placements
                .First(choice => choice.Value == WindowPlacement.NearCursor);
            Assert.Equal(WindowPlacement.NearCursor, viewModel.Placement);
            await viewModel.SaveCommand.ExecuteAsync(null);
            Assert.Equal(WindowPlacement.NearCursor, settings.Current.Ui.Placement);

            viewModel.Placement = WindowPlacement.LastPosition;
            Assert.NotNull(viewModel.SelectedPlacement);
            Assert.Equal(WindowPlacement.LastPosition, viewModel.SelectedPlacement!.Value);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Cancel_RestoresOriginalUiLanguageAfterPreview()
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
            var closed = 0;
            viewModel.Closed += (_, _) => closed++;

            viewModel.SelectedUiLanguage = "en";
            Assert.Equal("en", loc.CurrentLanguage);

            viewModel.CancelCommand.Execute(null);

            Assert.Equal("es", loc.CurrentLanguage);
            Assert.Equal(1, closed);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAndClose_DoesNotRestoreOriginalUiLanguage()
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
            var closed = 0;
            viewModel.Closed += (_, _) => closed++;

            viewModel.SelectedUiLanguage = "en";
            await viewModel.SaveAndCloseCommand.ExecuteAsync(null);

            Assert.Equal("en", loc.CurrentLanguage);
            Assert.Equal("en", settings.Current.Ui.UiLanguage);
            Assert.Equal(1, closed);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainWindowViewModel_StartsWithStatusInActiveLanguage()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var settings = new FakeSettingsService();
            var loc = new JsonLocalizationService(paths, settings);
            loc.SetLanguage("en");
            var history = new HistoryViewModel(new InMemoryHistory(), new InMemoryCache(), settings, loc);
            var viewModel = new MainWindowViewModel(
                new StubOrchestrator(), settings, new FakeClipboard(), history,
                localization: loc);

            Assert.Equal("Ready", viewModel.StatusText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SettingsWindow_AndTrayMenu_UseSelectedPlacementAndFullHotRefresh()
    {
        var root = FindRoot();
        var settingsXaml = File.ReadAllText(Path.Combine(root, "src", "QTranslateNext.App", "SettingsWindow.axaml"));
        var appCode = File.ReadAllText(Path.Combine(root, "src", "QTranslateNext.App", "App.axaml.cs"));

        Assert.Contains("ItemsSource=\"{Binding Placements}\" SelectedItem=\"{Binding SelectedPlacement}\"", settingsXaml);
        Assert.Contains("translateClipboardItem.Header = _loc.Get(\"Tray.TranslateClipboard\");", appCode);
        Assert.Contains("OnPropertyChanged(nameof(SelectedPlacement));",
            File.ReadAllText(Path.Combine(root, "src", "QTranslateNext.App", "ViewModels", "SettingsViewModel.cs")));
    }

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "qtn-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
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
}
