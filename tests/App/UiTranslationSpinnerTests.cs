using System.Collections.Concurrent;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Localization;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.App;

/// <summary>Pruebas de la animación TUI junto al progreso de traducción de interfaz (hito S1).</summary>
public class UiTranslationSpinnerTests
{
    private const string SweepRegex = @"^[▓░]{8}$";

    [Fact]
    public async Task TranslateUiProgress_ShowsSweepBarNextToBatchAndCleansOnCompletion()
    {
        var (viewModel, service, _, _) = Create();
        var messages = new ConcurrentQueue<string>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.UiTranslationMessage))
            {
                messages.Enqueue(viewModel.UiTranslationMessage);
            }
        };

        var running = viewModel.TranslateUiCommand.ExecuteAsync(null);
        await service.Started;

        Assert.True(viewModel.IsTranslatingUi);
        AssertSweepMessage(viewModel.UiTranslationMessage, "Traduciendo interfaz…");

        service.ReportBatch("Lote 1 de 4 (it)…");
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!viewModel.UiTranslationMessage.StartsWith("Lote 1 de 4 (it)… ", StringComparison.Ordinal) &&
               DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(viewModel.IsTranslatingUi);
        AssertSweepMessage(viewModel.UiTranslationMessage, "Lote 1 de 4 (it)…");

        await Task.Delay(400);
        var sweeps = messages
            .Select(message => message[(message.LastIndexOf(' ') + 1)..])
            .Where(sweep => System.Text.RegularExpressions.Regex.IsMatch(sweep, SweepRegex))
            .Distinct()
            .ToArray();
        Assert.True(sweeps.Length >= 2, $"el barrido debe avanzar entre cuadros: {string.Join(", ", sweeps)}");
        Assert.Contains("▓▓░░░░░░", sweeps);
        Assert.Contains("░▓▓░░░░░", sweeps);

        service.Release();
        await running;

        Assert.False(viewModel.IsTranslatingUi);
        Assert.Contains("Interfaz traducida a fr", viewModel.UiTranslationMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("▓", viewModel.UiTranslationMessage);
        Assert.DoesNotContain("░", viewModel.UiTranslationMessage);

        var count = messages.Count;
        await Task.Delay(250);
        Assert.Equal(count, messages.Count);
    }

    [Fact]
    public async Task CancelWhileTranslatingUi_StopsTimerAndCancelsRequestWithoutResidualCallbacks()
    {
        var (viewModel, service, localization, settings) = Create();
        var messages = new ConcurrentQueue<string>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.UiTranslationMessage))
            {
                messages.Enqueue(viewModel.UiTranslationMessage);
            }
        };

        var running = viewModel.TranslateUiCommand.ExecuteAsync(null);
        await service.Started;
        service.ReportBatch("Lote 1 de 4 (it)…");
        await Task.Delay(150);
        AssertSweepMessage(viewModel.UiTranslationMessage, "Lote 1 de 4 (it)…");

        viewModel.CancelCommand.Execute(null);
        await running;

        Assert.True(service.CancellationRequested);
        Assert.False(viewModel.IsTranslatingUi);
        Assert.DoesNotContain("▓", viewModel.UiTranslationMessage);
        Assert.DoesNotContain("░", viewModel.UiTranslationMessage);
        Assert.Equal("es", localization.CurrentLanguage);
        Assert.Null(settings.Current.Ui.UiLanguage);

        var count = messages.Count;
        await Task.Delay(250);
        Assert.Equal(count, messages.Count);
    }

    [Fact]
    public async Task ClosingWhileTranslatingUi_RevertIfNotSaved_StopsTimerAndCancelsRequest()
    {
        var (viewModel, service, localization, settings) = Create();
        var messages = new ConcurrentQueue<string>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.UiTranslationMessage))
            {
                messages.Enqueue(viewModel.UiTranslationMessage);
            }
        };

        var running = viewModel.TranslateUiCommand.ExecuteAsync(null);
        await service.Started;
        service.ReportBatch("Lote 1 de 4 (it)…");
        await Task.Delay(150);

        // Equivale a cerrar SettingsWindow con X o Esc (evento Closing).
        viewModel.RevertIfNotSaved();
        await running;

        Assert.True(service.CancellationRequested);
        Assert.False(viewModel.IsTranslatingUi);
        Assert.DoesNotContain("▓", viewModel.UiTranslationMessage);
        Assert.DoesNotContain("░", viewModel.UiTranslationMessage);
        Assert.Equal("es", localization.CurrentLanguage);
        Assert.Null(settings.Current.Ui.UiLanguage);

        var count = messages.Count;
        await Task.Delay(250);
        Assert.Equal(count, messages.Count);
    }

    [Fact]
    public void SettingsWindow_UiTranslationMessage_HasLegibleBlockFontFallback()
    {
        var root = FindRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "QTranslateNext.App", "SettingsWindow.axaml"));
        Assert.Contains(
            "Text=\"{Binding UiTranslationMessage}\" TextWrapping=\"Wrap\" FontSize=\"11\"\n" +
            "                             FontFamily=\"Segoe UI, Segoe UI Symbol\"",
            xaml);
    }

    private static void AssertSweepMessage(string message, string expectedBase)
    {
        Assert.StartsWith(expectedBase + " ", message, StringComparison.Ordinal);
        var sweep = message[(expectedBase.Length + 1)..];
        Assert.Matches(SweepRegex, sweep);
        Assert.Equal(2, sweep.Count(ch => ch == '▓'));
        Assert.Equal(6, sweep.Count(ch => ch == '░'));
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
        SettingsViewModel ViewModel,
        GatedUiTranslationService Service,
        JsonLocalizationService Localization,
        FakeSettingsService Settings) Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "qtn-ui-spinner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var paths = new UserDataPaths(root);
        var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
        {
            Provider = new ProviderSettings("Mock", "mock-model", null)
        });
        var localization = new JsonLocalizationService(paths, settings);
        localization.SetLanguage("es");
        var service = new GatedUiTranslationService(paths);
        var viewModel = new SettingsViewModel(
            settings, new FakeSecretStore(), new MockProviderRegistry(new MockProvider()),
            paths, localization: localization, uiTranslationService: service);
        return (viewModel, service, localization, settings);
    }

    private sealed class GatedUiTranslationService(UserDataPaths paths) : IUiTranslationService
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private IProgress<string>? _progress;

        public Task Started => _started.Task;

        public bool CancellationRequested { get; private set; }

        public void ReportBatch(string message) => _progress?.Report(message);

        public void Release() => _release.TrySetResult();

        public async Task<UiTranslationReport> GenerateTranslationAsync(
            string targetLanguageInput,
            CancellationToken cancellationToken = default,
            IProgress<string>? progress = null)
        {
            _progress = progress;
            _started.TrySetResult();
            try
            {
                await _release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                CancellationRequested = true;
                throw;
            }

            Directory.CreateDirectory(paths.LocalesDirectory);
            var filePath = Path.Combine(paths.LocalesDirectory, "fr.json");
            await File.WriteAllTextAsync(filePath, """{"Main.Translate": "[FR] Traducir"}""", cancellationToken);
            return new UiTranslationReport("fr", filePath, 161, 161);
        }
    }
}
