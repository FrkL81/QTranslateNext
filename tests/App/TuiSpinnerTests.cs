using System.Collections.Concurrent;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Localization;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.App;

/// <summary>Pruebas de la animación TUI en la barra de estado y el cuadro de traducción (T1, A1, M1).</summary>
public class TuiSpinnerTests
{
    private const string SweepRegex = @"^\[[▓░]{8}\] Traduciendo…( \([2-9]\d*s\))?$";
    private static readonly string[] DotFrames = ["●○○", "○●○", "○○●"];

    [Fact]
    public async Task SlowTranslation_AnimatesSweepBarInStatusAndStopsOnCompletion()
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
        Assert.True(busyStatuses.Length >= 3, $"se esperaban varios cuadros del barrido, se vieron {busyStatuses.Length}");
        var bars = busyStatuses
            .Select(text => text.Split(' ')[0])
            .Where(bar => bar.StartsWith('[') && bar.EndsWith(']'))
            .Distinct()
            .ToArray();
        Assert.True(bars.Length >= 2, "la barra de barrido debe avanzar entre cuadros");
        Assert.All(busyStatuses, text => Assert.Matches(SweepRegex, text));
        Assert.Equal(string.Empty, viewModel.TranslatedText);

        orchestrator.Release();
        await running;

        Assert.False(viewModel.IsBusy);
        Assert.Contains("Completado", viewModel.StatusText, StringComparison.Ordinal);
        Assert.DoesNotMatch(SweepRegex, viewModel.StatusText);
        Assert.Equal("Traducción", viewModel.TranslatedText);

        var countAfterCompletion = observed.Count;
        await Task.Delay(250);
        Assert.Equal(countAfterCompletion, observed.Count);
    }

    [Fact]
    public async Task Cancellation_StopsSweepBarAndShowsCancelledStatus()
    {
        var (viewModel, orchestrator, _, statuses) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(200);

        Assert.Matches(SweepRegex, viewModel.StatusText);
        viewModel.CancelCommand.Execute(null);
        await running;

        Assert.False(viewModel.IsBusy);
        Assert.Equal("Cancelado", viewModel.StatusText);
        Assert.DoesNotMatch(SweepRegex, viewModel.StatusText);
        Assert.Equal(string.Empty, viewModel.DisplayTranslatedText);

        var count = statuses.Count;
        await Task.Delay(250);
        Assert.Equal(count, statuses.Count);
    }

    [Fact]
    public async Task ClearAsync_StopsSweepBarAndRestoresReady()
    {
        var (viewModel, orchestrator, _, statuses) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(200);

        await viewModel.ClearCommand.ExecuteAsync(null);
        await running;

        Assert.Equal("Listo", viewModel.StatusText);
        Assert.Equal(string.Empty, viewModel.DisplayTranslatedText);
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
        Assert.Matches(@"^\[[▓░]{8}\] Traduciendo… \([2-9]\d*s\)$", viewModel.StatusText);
        Assert.Matches(@"^\[[▓░]{8}\] Traduciendo… \([2-9]\d*s\)$", viewModel.DisplayTranslatedText);

        orchestrator.Release();
        await running;
        Assert.Contains("Completado", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LanguageChange_DuringSpinner_RefreshesLocalizedSweepAndKeepsAnimating()
    {
        var (viewModel, orchestrator, localization, _) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(150);
        Assert.Contains("Traduciendo…", viewModel.StatusText, StringComparison.Ordinal);

        localization.SetLanguage("en");

        Assert.Matches(@"^\[[▓░]{8}\] Translating…$", viewModel.StatusText);
        Assert.Matches(@"^\[[▓░]{8}\] Translating…$", viewModel.DisplayTranslatedText);
        await Task.Delay(250);
        Assert.Contains("Translating", viewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("Translating", viewModel.DisplayTranslatedText, StringComparison.Ordinal);

        orchestrator.Release();
        await running;
        Assert.Contains("Completed", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WaitingForFirstFragment_DisplayTranslatedTextShowsPingPongSweepBar()
    {
        var (viewModel, orchestrator, _, _) = Create();
        var displayed = new ConcurrentQueue<string>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.DisplayTranslatedText))
            {
                displayed.Enqueue(viewModel.DisplayTranslatedText);
            }
        };

        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(250);

        Assert.True(viewModel.IsBusy);
        Assert.Equal(string.Empty, viewModel.TranslatedText);
        Assert.Matches(@"^\[[▓░]{8}\] Traduciendo…$", viewModel.DisplayTranslatedText);
        Assert.Contains("▓▓", viewModel.DisplayTranslatedText);
        Assert.Contains("░", viewModel.DisplayTranslatedText);

        await Task.Delay(2100);
        Assert.Matches(@"^\[[▓░]{8}\] Traduciendo… \([2-9]\d*s\)$", viewModel.DisplayTranslatedText);
        Assert.Equal(string.Empty, viewModel.TranslatedText);

        var bars = displayed
            .Select(text => text.Split(' ')[0])
            .Where(bar => bar.StartsWith('[') && bar.EndsWith(']'))
            .ToArray();
        Assert.True(bars.Length >= 10, "DisplayTranslatedText debe notificar cada cuadro del barrido");
        Assert.Contains("[▓▓░░░░░░]", bars);
        Assert.Contains("[░░░░░░▓▓]", bars);
        // Ping-pong: tras llegar al extremo derecho vuelve hacia la izquierda.
        var rightMost = Array.FindIndex(bars, bar => bar == "[░░░░░░▓▓]");
        Assert.True(rightMost >= 0 && rightMost + 1 < bars.Length && bars[rightMost + 1] == "[░░░░░▓▓░]",
            $"la barra debe rebotar después de llegar al extremo derecho; secuencia: {string.Join(" ", bars)}");

        orchestrator.Release();
        await running;
        Assert.Equal("Traducción", viewModel.DisplayTranslatedText);
        Assert.Equal("Traducción", viewModel.TranslatedText);
    }

    [Fact]
    public async Task StreamingFragments_DisplayTranslatedTextAppendsMovingDots_WithoutPollutingTranslatedText()
    {
        var (viewModel, orchestrator, _, _) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(150);

        // Simula la llegada del primer fragmento antes de completar el streaming.
        viewModel.TranslatedText = "Hola ";
        var displayed = new ConcurrentQueue<string>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.DisplayTranslatedText))
            {
                displayed.Enqueue(viewModel.DisplayTranslatedText);
            }
        };

        Assert.StartsWith("Hola ", viewModel.DisplayTranslatedText, StringComparison.Ordinal);
        Assert.Contains(viewModel.DisplayTranslatedText[^3..], DotFrames);
        Assert.Equal(' ', viewModel.DisplayTranslatedText[^4]);
        Assert.DoesNotMatch(@"\([0-9]+s\)", viewModel.DisplayTranslatedText);
        Assert.DoesNotContain(viewModel.TranslatedText, ch => ch is '●' or '○' or '▓' or '░');
        Assert.Contains(viewModel.StatusText.Split(' ')[0], DotFrames);

        await Task.Delay(400);
        var dots = displayed
            .Select(text => text.Length >= 3 ? text[^3..] : string.Empty)
            .Where(DotFrames.Contains)
            .Distinct()
            .ToArray();
        Assert.True(dots.Length >= 2, $"el indicador de puntos debe rotar, se vieron: {string.Join(", ", dots)}");
        Assert.All(displayed, text => Assert.StartsWith("Hola ", text, StringComparison.Ordinal));
        Assert.Equal("Hola ", viewModel.TranslatedText);

        orchestrator.Release();
        await running;
        Assert.Equal("Traducción", viewModel.DisplayTranslatedText);
        Assert.Equal("Traducción", viewModel.TranslatedText);
    }

    [Fact]
    public async Task Cancellation_RemovesTuiIndicatorsFromDisplayTranslatedText()
    {
        var (viewModel, orchestrator, _, _) = Create();
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(150);
        viewModel.TranslatedText = "parcial";
        Assert.Contains(viewModel.DisplayTranslatedText[^3..], DotFrames);

        viewModel.CancelCommand.Execute(null);
        await running;

        Assert.Equal(string.Empty, viewModel.TranslatedText);
        Assert.Equal(string.Empty, viewModel.DisplayTranslatedText);
        Assert.Equal("Cancelado", viewModel.StatusText);
    }

    [Fact]
    public async Task CopyCommand_UsesCleanTranslatedTextEvenWhileTuiIsVisible()
    {
        var clipboard = new FakeClipboard();
        var (viewModel, orchestrator, _, _) = Create(clipboard);
        viewModel.SourceText = "Hello";
        var running = viewModel.TranslateCommand.ExecuteAsync(null);
        await orchestrator.Started;
        await Task.Delay(150);

        viewModel.TranslatedText = "Hola mundo";
        Assert.Contains(viewModel.DisplayTranslatedText[^3..], DotFrames);

        await viewModel.CopyCommand.ExecuteAsync(null);

        Assert.Equal("Hola mundo", clipboard.Text);
        Assert.DoesNotContain(clipboard.Text!, ch => ch is '●' or '○' or '▓' or '░');

        orchestrator.Release();
        await running;
        Assert.Equal("Traducción", viewModel.TranslatedText);
        Assert.Equal("Traducción", viewModel.DisplayTranslatedText);
    }

    [Fact]
    public void MainWindow_TranslationBoxUsesOneWayDisplayBindingAndLegibleFontFallback()
    {
        var main = File.ReadAllText(Path.Combine(FindRoot(), "src", "QTranslateNext.App", "MainWindow.axaml"));
        Assert.Contains("Text=\"{Binding DisplayTranslatedText, Mode=OneWay}\"", main);
        Assert.Contains("IsReadOnly=\"True\" AcceptsReturn=\"True\"", main);
        Assert.Contains("TextWrapping=\"Wrap\"", main);
        Assert.Equal(2, main.Split("FontFamily=\"Segoe UI, Segoe UI Symbol\"", StringSplitOptions.None).Length - 1);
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
        ConcurrentQueue<string> Statuses) Create(FakeClipboard? clipboard = null)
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
            orchestrator, settings, clipboard ?? new FakeClipboard(), history,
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
