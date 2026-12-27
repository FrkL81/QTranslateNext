using System.Collections.Concurrent;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Localization;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.App;

/// <summary>Pruebas del indicador de espera animado estilo TUI (hito T1).</summary>
public class TuiSpinnerTests
{
    private const string Frames = "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏";

    [Fact]
    public async Task SlowTranslation_AnimatesSpinnerInStatusOnly_AndStopsOnCompletion()
    {
        var (viewModel, orchestrator, _, statuses) = Create();
        var observed = new ConcurrentQueue<string>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.StatusText))
            {
                observed.Enqueue(viewModel.StatusText);
            }
        };

        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(350);

        Assert.True(viewModel.IsBusy);
        var busyStatuses = observed.ToArray();
        Assert.True(busyStatuses.Length >= 3, $"se esperaban varios cuadros del spinner, se vieron {busyStatuses.Length}");
        var frames = busyStatuses
            .Select(text => text.Length > 0 ? text[0] : '\0')
            .Where(ch => Frames.Contains(ch))
            .Distinct()
            .ToArray();
        Assert.True(frames.Length >= 2, "el spinner debe avanzar entre cuadros Braille");
        Assert.All(busyStatuses, text =>
        {
            Assert.True(Frames.Contains(text[0]), $"estado sin spinner: {text}");
            Assert.Contains("Traduciendo…", text, StringComparison.Ordinal);
        });
        Assert.True(string.IsNullOrEmpty(viewModel.TranslatedText) || viewModel.TranslatedText == "Hello");
        Assert.DoesNotContain(viewModel.TranslatedText, ch => Frames.Contains(ch));

        orchestrator.Release();
        await running;

        Assert.False(viewModel.IsBusy);
        Assert.Contains("Completado", viewModel.StatusText, StringComparison.Ordinal);
        Assert.False(Frames.Contains(viewModel.StatusText[0]));
        Assert.Equal("Traducción", viewModel.TranslatedText);

        var countAfterCompletion = observed.Count;
        await Task.Delay(250);
        Assert.Equal(countAfterCompletion, observed.Count);
    }

    [Fact]
    public async Task Cancellation_StopsSpinnerAndShowsCancelledStatus()
    {
        var (viewModel, orchestrator, _, statuses) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(200);

        Assert.True(Frames.Contains(viewModel.StatusText[0]));
        viewModel.CancelCommand.Execute(null);
        await running;

        Assert.False(viewModel.IsBusy);
        Assert.Equal("Cancelado", viewModel.StatusText);
        Assert.False(Frames.Contains(viewModel.StatusText[0]));

        var count = statuses.Count;
        await Task.Delay(250);
        Assert.Equal(count, statuses.Count);
    }

    [Fact]
    public async Task ClearAsync_StopsSpinnerAndRestoresReady()
    {
        var (viewModel, orchestrator, _, statuses) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(200);

        await viewModel.ClearCommand.ExecuteAsync(null);
        await running;

        Assert.Equal("Listo", viewModel.StatusText);
        Assert.False(Frames.Contains(viewModel.StatusText[0]));
        var count = statuses.Count;
        await Task.Delay(250);
        Assert.Equal(count, statuses.Count);
    }

    [Fact]
    public async Task SlowTranslation_ShowsElapsedSecondsAfterTwoSeconds()
    {
        var (viewModel, orchestrator, _, _) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(2300);

        Assert.True(viewModel.IsBusy);
        Assert.True(Frames.Contains(viewModel.StatusText[0]), $"estado: {viewModel.StatusText}");
        Assert.Matches(@"^\S Traduciendo… \([2-9]\d*s\)$", viewModel.StatusText);

        orchestrator.Release();
        await running;
        Assert.Contains("Completado", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LanguageChange_DuringSpinner_RefreshesLocalizedSpinnerAndKeepsAnimating()
    {
        var (viewModel, orchestrator, localization, _) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(150);
        Assert.Contains("Traduciendo…", viewModel.StatusText, StringComparison.Ordinal);

        localization.SetLanguage("en");

        Assert.True(Frames.Contains(viewModel.StatusText[0]));
        Assert.Contains("Translating", viewModel.StatusText, StringComparison.Ordinal);
        await Task.Delay(250);
        Assert.Contains("Translating", viewModel.StatusText, StringComparison.Ordinal);

        orchestrator.Release();
        await running;
        Assert.Contains("Completed", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_StatusText_HasLegibleBrailleFontFallbackAndEllipsis()
    {
        var main = File.ReadAllText(Path.Combine(FindRoot(), "src", "QTranslateNext.App", "MainWindow.axaml"));
        Assert.Contains("FontFamily=\"Segoe UI Symbol, Segoe UI\"", main);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", main);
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

    private static (
        MainWindowViewModel ViewModel,
        GatedOrchestrator Orchestrator,
        JsonLocalizationService Localization,
        ConcurrentQueue<string> Statuses) Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "qtn-spinner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var paths = new UserDataPaths(root);
        var settings = new FakeSettingsService();
        var localization = new JsonLocalizationService(paths, settings);
        localization.SetLanguage("es");
        var orchestrator = new GatedOrchestrator();
        var history = new HistoryViewModel(new InMemoryHistory(), new InMemoryCache(), settings, localization);
        var viewModel = new MainWindowViewModel(
            orchestrator, settings, new FakeClipboard(), history,
            new FakeLanguageDetector("en"), new RecordingLogger(), localization: localization);
        var statuses = new ConcurrentQueue<string>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.StatusText))
            {
                statuses.Enqueue(viewModel.StatusText);
            }
        };
        return (viewModel, orchestrator, localization, statuses);
    }

    private sealed class GatedOrchestrator : ITranslationOrchestrator
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public void Release() => _release.TrySetResult();

        public async Task<TranslationResult> TranslateAsync(
            TranslationRequest request,
            IProgress<string>? partial = null,
            CancellationToken cancellationToken = default)
        {
            partial?.Report("Hello");
            _started.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
            return new TranslationResult(
                "Traducción", request.Text, "en", "es", request.ProfileName,
                "Mock", "mock-model", new string('a', 64), DateTime.UtcNow, false);
        }
    }
}
