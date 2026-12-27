using System.ComponentModel;
using QTranslateNext.Core.Abstractions;

namespace QTranslateNext.App.Services;

/// <summary>
/// Adaptador enlazable desde XAML ({Binding Loc[Main.Translate]}) conectado a
/// ILocalizationService. Avalonia 11*ReflectionIndexerNode* escucha
/// PropertyChanged con el nombre del indexador ("Item"), por eso se emite ese
/// aviso por el dispatcher de UI al cambiar el idioma, refrescando toda la UI
/// en caliente sin reiniciar.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    private readonly ILocalizationService _service;

    public Loc(ILocalizationService service)
    {
        _service = service;
        _service.LanguageChanged += (_, _) => UiThread.Post(() =>
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        });
    }

    public string this[string key] => _service.Get(key);

    public string Get(string key, params object[] args) => _service.Get(key, args);

    public string CurrentLanguage => _service.CurrentLanguage;

    public IReadOnlyList<string> AvailableLanguages => _service.AvailableLanguages;

    public event PropertyChangedEventHandler? PropertyChanged;
}
