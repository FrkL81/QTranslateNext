using System.Reflection;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;
using AvaloniaApp = QTranslateNext.App.App;
using CoreRequest = QTranslateNext.Core.Models.TranslationRequest;

namespace QTranslateNext.Tests.App;

public class VersionTests
{
    [Fact]
    public void AppAndCoreAssemblies_AreVersion080()
    {
        var app = typeof(AvaloniaApp).Assembly;
        var core = typeof(CoreRequest).Assembly;

        Assert.Equal(new Version(0, 8, 0, 0), app.GetName().Version);
        Assert.Equal(new Version(0, 8, 0, 0), core.GetName().Version);
        Assert.Equal("0.8.0.0", app.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version);
        Assert.StartsWith(
            "0.8.0",
            app.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    }

    [Fact]
    public void SettingsViewModel_ExposesAboutMetadata()
    {
        var paths = new UserDataPaths(Path.Combine(
            Path.GetTempPath(), "qtn-about-" + Guid.NewGuid().ToString("N")));
        var viewModel = new SettingsViewModel(
            new FakeSettingsService(),
            new FakeSecretStore(),
            new MockProviderRegistry(new MockProvider()),
            paths);

        Assert.Equal("0.8.0", viewModel.AppVersion);
        Assert.Equal("FrkL81", viewModel.AuthorHandle);
        Assert.Equal("https://github.com/FrkL81", viewModel.GitHubUrl);
        Assert.Equal("avares://QTranslateNext.App/Assets/logo.png", viewModel.LogoUri);
    }
}
