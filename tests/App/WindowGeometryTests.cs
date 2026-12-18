using Avalonia;
using QTranslateNext.App.Services;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;
using CoreWindowState = QTranslateNext.Core.Models.WindowState;

namespace QTranslateNext.Tests.App;

public class WindowGeometryTests
{
    private static UiSettings Ui(bool remember, bool startMinimized = false, CoreWindowState? window = null)
        => Defaults.CreateAppSettings().Ui with
        {
            RememberWindowSize = remember,
            StartMinimized = startMinimized,
            Window = window ?? new CoreWindowState(1200, 800, 40, 60, true)
        };

    [Fact]
    public void RememberDisabled_AlwaysStartsCompactNormalAndCentered()
    {
        var plan = WindowGeometryPolicy.For(Ui(remember: false), Ui(remember: false).Window);

        Assert.Equal(640, plan.Width);
        Assert.Equal(360, plan.Height);
        Assert.True(plan.CenterScreen);
        Assert.False(plan.RestorePosition);
        Assert.False(plan.RestoreMaximized);
    }

    [Fact]
    public void RememberEnabled_RestoresSizePositionAndMaximizedState()
    {
        var ui = Ui(remember: true);

        var plan = WindowGeometryPolicy.For(ui, ui.Window);

        Assert.Equal(1200, plan.Width);
        Assert.Equal(800, plan.Height);
        Assert.False(plan.CenterScreen);
        Assert.True(plan.RestorePosition);
        Assert.True(plan.RestoreMaximized);
    }

    [Fact]
    public void RememberEnabled_WithStartMinimized_DoesNotImposeMaximizedState()
    {
        var ui = Ui(remember: true, startMinimized: true);

        var plan = WindowGeometryPolicy.For(ui, ui.Window);

        Assert.Equal(1200, plan.Width);
        Assert.Equal(800, plan.Height);
        Assert.True(plan.RestorePosition);
        Assert.False(plan.RestoreMaximized);
    }

    [Fact]
    public void OnlyRememberedGeometryIsPersisted()
    {
        var state = new CoreWindowState(900, 500, 12, 34, false);

        Assert.Null(WindowGeometryPolicy.StateToPersist(rememberWindowSize: false, state));
        Assert.Equal(state, WindowGeometryPolicy.StateToPersist(rememberWindowSize: true, state));
    }

    [Fact]
    public void LastPositionUsesSessionWhenNotRememberingAndPersistedWhenRemembering()
    {
        var persisted = new CoreWindowState(1200, 800, 40, 60, false);
        var session = new ScreenPoint(7, 9);

        Assert.Equal(session, WindowGeometryPolicy.ResolveLastPosition(false, persisted, session));
        Assert.Equal(new ScreenPoint(40, 60), WindowGeometryPolicy.ResolveLastPosition(true, persisted, session));
        Assert.Null(WindowGeometryPolicy.ResolveLastPosition(true, persisted with { X = null, Y = null }, session));
    }

    [Fact]
    public async Task SettingsViewModel_PersistsRememberWindowSize()
    {
        var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
        {
            Ui = Ui(remember: true)
        });
        var paths = new UserDataPaths(Path.Combine(
            Path.GetTempPath(), "qtn-geometry-" + Guid.NewGuid().ToString("N")));
        var viewModel = new SettingsViewModel(
            settings,
            new FakeSecretStore(),
            new MockProviderRegistry(new MockProvider()),
            paths);

        Assert.True(viewModel.RememberWindowSize);

        viewModel.RememberWindowSize = false;
        await viewModel.SaveAndCloseCommand.ExecuteAsync(null);

        Assert.False(settings.Current.Ui.RememberWindowSize);
    }
}
