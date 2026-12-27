using Avalonia;
using Avalonia.Data;
using QTranslateNext.App.Services;
using QTranslateNext.Infrastructure.Localization;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.Tests.App;

/// <summary>Verifica que el enlace XAML {Binding Loc[Clave]} y el refresco Item[] funcionan en Avalonia 11.</summary>
public class LocBindingTests
{
    [Fact]
    public void LocIndexerBinding_ResolvesAndUpdatesOnLanguageChange()
    {
        var root = Path.Combine(Path.GetTempPath(), "qtn-binding-" + Guid.NewGuid().ToString("N"));
        try
        {
            var localization = new JsonLocalizationService(new UserDataPaths(root));
            localization.SetLanguage("es");
            var loc = new Loc(localization);
            var notifications = 0;
            loc.PropertyChanged += (_, _) => notifications++;
            var holder = new Holder { Loc = loc };
            var target = new ProbeObject();
            target.Bind(ProbeObject.TextProperty, new Binding("Loc[Main.Translate]") { Source = holder });

            Assert.Equal("Traducir", target.GetValue(ProbeObject.TextProperty));

            localization.SetLanguage("en");

            Assert.True(notifications > 0, "Loc debe notificar el cambio de idioma.");
            Assert.Equal("Translate", target.GetValue(ProbeObject.TextProperty));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class Holder { public Loc Loc { get; set; } = null!; }

    private sealed class ProbeObject : AvaloniaObject
    {
        public static readonly StyledProperty<string> TextProperty =
            AvaloniaProperty.Register<ProbeObject, string>("Text", string.Empty);

        public string Text
        {
            get => GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }
    }
}
