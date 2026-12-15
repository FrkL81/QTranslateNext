using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;

namespace QTranslateNext.Tests.App;

public class HotkeyDefaultsTests
{
    [Fact]
    public void NewSettings_UseCtrlAltWToToggleWindow()
    {
        Assert.Equal("Ctrl+Alt+W", Defaults.CreateAppSettings().Hotkeys.ToggleWindow);
    }

    [Fact]
    public void SettingsViewModel_InitialToggleHotkeyIsCtrlAltW()
    {
        var paths = new UserDataPaths(Path.Combine(
            Path.GetTempPath(), "qtn-hotkeys-" + Guid.NewGuid().ToString("N")));
        var viewModel = new SettingsViewModel(
            new FakeSettingsService(),
            new FakeSecretStore(),
            new MockProviderRegistry(new MockProvider()),
            paths);

        Assert.Equal("Ctrl+Alt+W", viewModel.ToggleWindowHotkey);
    }
}
