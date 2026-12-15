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

    [Fact]
    public void RestoreDefaultHotkeys_ResetsAllShortcutFields()
    {
        var settings = new FakeSettingsService(Defaults.CreateAppSettings() with
        {
            Hotkeys = new HotkeySettings("Ctrl+F9", "Ctrl+F10", false, 900, false, true)
        });
        var paths = new UserDataPaths(Path.Combine(
            Path.GetTempPath(), "qtn-hotkeys-" + Guid.NewGuid().ToString("N")));
        var viewModel = new SettingsViewModel(
            settings,
            new FakeSecretStore(),
            new MockProviderRegistry(new MockProvider()),
            paths);

        viewModel.RestoreDefaultHotkeysCommand.Execute(null);

        Assert.Equal("Ctrl+Alt+Q", viewModel.TranslateSelectionHotkey);
        Assert.Equal("Ctrl+Alt+W", viewModel.ToggleWindowHotkey);
        Assert.True(viewModel.DoubleCopyEnabled);
        Assert.Equal(500, viewModel.DoubleCopyIntervalMs);
        Assert.True(viewModel.RestoreClipboard);
        Assert.False(viewModel.UseClipboardFallback);
        Assert.Contains("Pulsa Guardar", viewModel.ConnectionMessage, StringComparison.Ordinal);
    }
}
