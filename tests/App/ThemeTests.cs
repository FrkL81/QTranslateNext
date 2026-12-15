using System.Runtime.Versioning;
using System.Text.Json;
using Avalonia.Styling;
using QTranslateNext.App.ViewModels;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Providers;
using QTranslateNext.Infrastructure.Storage;
using QTranslateNext.Tests.Fakes;
using QTranslateNextApp = QTranslateNext.App.App;

namespace QTranslateNext.Tests.App;

[SupportedOSPlatform("windows")]
public class ThemeTests
{
    [Theory]
    [InlineData("\"dark\"", ThemeMode.Dark)]
    [InlineData("\"light\"", ThemeMode.Light)]
    [InlineData("\"system\"", ThemeMode.System)]
    [InlineData("\"soft\"", ThemeMode.Soft)]
    [InlineData("2", ThemeMode.System)]
    public void ThemeMode_DeserializesPreviousAndNewValues(string json, ThemeMode expected)
    {
        Assert.Equal(expected, JsonSerializer.Deserialize<ThemeMode>(json));
    }

    [Fact]
    public void SoftThemeVariant_InheritsDarkAndCanBeApplied()
    {
        Assert.Equal(ThemeVariant.Dark, QTranslateNextApp.SoftThemeVariant.InheritVariant);

        var app = new QTranslateNextApp();
        app.ApplyTheme(ThemeMode.Dark);
        Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);
        app.ApplyTheme(ThemeMode.Light);
        Assert.Equal(ThemeVariant.Light, app.RequestedThemeVariant);
        app.ApplyTheme(ThemeMode.Soft);
        Assert.Equal(QTranslateNextApp.SoftThemeVariant, app.RequestedThemeVariant);
        app.ApplyTheme(ThemeMode.System);
        Assert.Equal(ThemeVariant.Default, app.RequestedThemeVariant);
    }

    [Fact]
    public void DarkPalette_IsDeepBlackAndDistinctFromSoftSlate()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        string text;
        while (true)
        {
            var candidate = Path.Combine(directory.FullName, "src", "QTranslateNext.App", "App.axaml");
            if (File.Exists(candidate))
            {
                text = File.ReadAllText(candidate);
                break;
            }

            directory = directory.Parent ?? throw new FileNotFoundException("App.axaml no encontrado.");
        }

        var darkStart = text.IndexOf("<ResourceDictionary x:Key=\"Dark\">", StringComparison.Ordinal);
        var dark = text[darkStart..text.IndexOf("</ResourceDictionary>", darkStart, StringComparison.Ordinal)];
        var softStart = text.IndexOf("x:Key=\"{x:Static local:App.SoftThemeVariant}\"", StringComparison.Ordinal);
        var soft = text[softStart..text.IndexOf("</ResourceDictionary>", softStart, StringComparison.Ordinal)];

        Assert.Contains("#FF08090C", dark);
        Assert.Contains("#FF101318", dark);
        Assert.Contains("#FF0B0D11", dark);
        Assert.Contains("#FF232833", dark);
        Assert.Contains("#FF9AA5B5", dark);
        Assert.Contains("RegionColor=\"#FF08090C\"", text);
        Assert.DoesNotContain("#FF252A34", dark);
        Assert.Contains("#FF252A34", soft);
        Assert.Contains("#FF2F3643", soft);
        Assert.Contains("#FF282E39", soft);
    }

    [Fact]
    public void SettingsViewModel_ShowsReadableThemeNames()
    {
        var paths = new UserDataPaths(Path.Combine(
            Path.GetTempPath(), "qtn-themes-" + Guid.NewGuid().ToString("N")));
        var viewModel = new SettingsViewModel(
            new FakeSettingsService(),
            new FakeSecretStore(),
            new MockProviderRegistry(new MockProvider()),
            paths);

        Assert.Equal(
            ["Oscuro", "Claro", "Suave (intermedio)", "Sistema"],
            viewModel.Themes.Select(theme => theme.Label));
        Assert.Equal(ThemeMode.Dark, viewModel.SelectedTheme!.Value);

        viewModel.SelectedTheme = viewModel.Themes.Single(theme => theme.Value == ThemeMode.Soft);
        Assert.Equal(ThemeMode.Soft, viewModel.Theme);
    }
}
