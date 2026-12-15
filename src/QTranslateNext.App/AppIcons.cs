using Avalonia.Controls;
using Avalonia.Platform;

namespace QTranslateNext.App;

/// <summary>Icono oficial compartido por ventanas y bandeja.</summary>
public static class AppIcons
{
    public const string IcoUri = "avares://QTranslateNext.App/Assets/logo.ico";
    public const string PngUri = "avares://QTranslateNext.App/Assets/logo.png";

    public static WindowIcon CreateWindowIcon()
    {
        using var stream = AssetLoader.Open(new Uri(IcoUri));
        return new WindowIcon(stream);
    }
}
