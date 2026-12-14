using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>Construye el prompt final a partir del perfil, los idiomas y los términos.</summary>
public interface IPromptBuilder
{
    TranslationPrompt Build(
        string text,
        LanguagePair languages,
        TranslationProfile profile,
        IReadOnlyList<TermEntry> terms);
}
