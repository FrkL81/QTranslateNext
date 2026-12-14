using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Decide el par origen/destino: con "auto" detecta localmente;
/// si el idioma detectado es el principal, traduce al secundario; en otro caso, al principal.
/// </summary>
public interface ILanguageResolver
{
    LanguagePair Resolve(string text, string source, string? target);
}
