using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Core.Services;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.App;

public class UiLayoutTests
{
    [Fact]
    public void DefaultWindowSize_Is600By360()
    {
        Assert.Equal(600, Defaults.WindowWidth);
        Assert.Equal(360, Defaults.WindowHeight);
    }

    [Fact]
    public void MainWindow_UsesFlexibleColumnsAndThemeResourcesOnly()
    {
        var main = ReadView("MainWindow.axaml");
        var settings = ReadView("SettingsWindow.axaml");

        Assert.Contains("Width=\"600\" Height=\"360\" MinWidth=\"420\" MinHeight=\"260\"", main);
        Assert.Contains("ColumnDefinitions=\"Auto,Auto,Auto,Auto,Auto,*,Auto,Auto\"", main);
        Assert.Contains("MinWidth=\"82\"", main);
        Assert.Contains("HasResolvedLanguagePair", main);
        Assert.Contains("BadgeSurfaceBrush", main);
        Assert.Contains("Width=\"300\"", main);
        Assert.Contains("ColumnDefinitions=\"*,Auto,Auto\"", main);
        Assert.Contains("&lt;", main);
        Assert.Contains("&gt;", main);
        Assert.Contains("Classes=\"accent\"", main);
        Assert.Contains("Classes=\"accent\"", settings);
        Assert.True(main.Split("TextTrimming=\"CharacterEllipsis\"").Length - 1 >= 3,
            "la barra superior, el estado y el historial deben recortar con elipsis.");

        // Ningún color fijo fuera de App.axaml (recursos de tema).
        Assert.DoesNotContain("#", main);
        Assert.DoesNotContain("#", settings);
    }

    [Fact]
    public void TopBar_UsesVectorSwapIconAndQuietToggleStyles()
    {
        var main = ReadView("MainWindow.axaml");
        var settings = ReadView("SettingsWindow.axaml");
        var app = ReadView("App.axaml");

        Assert.Contains("MinWidth=\"34\" Height=\"30\" Padding=\"4,2\"", main);
        Assert.Contains("<PathIcon", main);
        Assert.Contains("Width=\"14\" Height=\"14\"", main);
        Assert.Contains("MinWidth=\"114\"", main);
        Assert.Contains("Margin=\"0,0,6,0\"", main);
        Assert.Contains("ToggleButton.quiet:checked /template/ ContentPresenter", app);
        Assert.Contains("ToggleButton.quiet:pressed /template/ ContentPresenter", app);
        Assert.Contains("ToggleButton.quiet:checked", app);
        Assert.Contains("Restaurar por defecto", settings);
    }

    [Fact]
    public void BottomBar_IncludesReplaceButtonAndKeyboardShortcut()
    {
        var main = ReadView("MainWindow.axaml");

        Assert.Contains(
            "<KeyBinding Gesture=\"Ctrl+Shift+Enter\" Command=\"{Binding ReplaceCommand}\" />",
            main);
        Assert.Contains("Content=\"Reemplazar\"", main);
        Assert.Contains("IsEnabled=\"{Binding CanReplaceNow}\"", main);
        Assert.Contains(
            "ToolTip.Tip=\"Reemplazar la selección en la aplicación de origen (Ctrl+Shift+Enter)\"",
            main);
        // Estado elástico y botones en una sola fila: con 600 px de ancho el texto
        // se recorta con elipsis en lugar de empujar los botones fuera de la barra.
        Assert.Contains("ColumnDefinitions=\"*,Auto\"", main);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", main);
        Assert.Contains("Orientation=\"Horizontal\" Spacing=\"6\"", main);
    }

    [Fact]
    public void AboutTab_IsLastAndUsesOnlyApprovedCredit()
    {
        var settings = ReadView("SettingsWindow.axaml");

        Assert.Contains("<TabItem Header=\"Acerca de\">", settings);
        Assert.True(
            settings.IndexOf("Header=\"Acerca de\"", StringComparison.Ordinal) >
            settings.IndexOf("Header=\"Datos\"", StringComparison.Ordinal),
            "Acerca de debe ser la última pestaña.");
        Assert.Contains("Source=\"{Binding LogoUri}\"", settings);
        Assert.Contains("Width=\"72\" Height=\"72\"", settings);
        Assert.Contains("StringFormat=Versión {0}", settings);
        Assert.Contains("Creado por FrkL81", settings);
        Assert.Contains("https://github.com/FrkL81", settings);
        Assert.Contains("OpenGitHubCommand", settings);
        Assert.Contains("sin telemetría", settings);
        Assert.Equal(1, settings.Split("Creado por", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("Copilot", settings);
        Assert.DoesNotContain("#", settings);
    }

    [Fact]
    public void ResolvedPairBadge_OnlyVisibleWhenThereIsAResolvedPair()
    {
        var settings = new FakeSettingsService();
        var viewModel = new MainWindowViewModel(
            new ResolvingOrchestratorStub(),
            settings,
            new FakeClipboard(),
            new HistoryViewModel(new InMemoryHistory(), new InMemoryCache(), settings),
            new FakeLanguageDetector("en"),
            new RecordingLoggerStub());

        Assert.False(viewModel.HasResolvedLanguagePair);
        viewModel.ResolvedLanguagePair = "en → es";
        Assert.True(viewModel.HasResolvedLanguagePair);
        viewModel.ResolvedLanguagePair = string.Empty;
        Assert.False(viewModel.HasResolvedLanguagePair);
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

        throw new FileNotFoundException($"No se encontró {name} desde {AppContext.BaseDirectory}.");
    }

    private sealed class ResolvingOrchestratorStub : ITranslationOrchestrator
    {
        public Task<TranslationResult> TranslateAsync(
            TranslationRequest request,
            IProgress<string>? partial = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new TranslationResult(
                "Traducción", request.Text, "en", "es", request.ProfileName,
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
