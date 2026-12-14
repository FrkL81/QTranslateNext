using System.Text;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Services;

/// <summary>
/// Compone el prompt final: plantilla del perfil + idiomas + terminología aplicable +
/// regla de salida (solo la traducción) y conservación de formato cuando el perfil lo pide.
/// </summary>
public sealed class PromptBuilder : IPromptBuilder
{
    private readonly IPromptRepository _prompts;

    public PromptBuilder(IPromptRepository prompts) => _prompts = prompts;

    public TranslationPrompt Build(
        string text,
        LanguagePair languages,
        TranslationProfile profile,
        IReadOnlyList<TermEntry> terms)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(languages);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(terms);

        var template = _prompts.Load(profile.PromptFile);
        var sb = new StringBuilder();

        sb.Append(template.TrimEnd());
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine($"Idioma de origen: {languages.Source}");
        sb.AppendLine($"Idioma de destino: {languages.Target}");
        sb.AppendLine($"Perfil: {profile.Name}");

        if (profile.PreserveFormatting)
        {
            sb.AppendLine("Conserva exactamente el formato, los saltos de línea y la estructura del texto original.");
        }

        if (terms.Count > 0)
        {
            sb.Append("Usa estas traducciones obligatorias: ");
            sb.AppendLine(string.Join(", ", terms.Select(t => $"{t.SourceTerm} → {t.TargetTerm}")));
        }

        sb.Append("Devuelve solo la traducción, sin comentarios, explicaciones ni texto adicional.");
        sb.AppendLine(" No añadas saludos ni repitas el texto original.");

        return new TranslationPrompt(sb.ToString(), text);
    }
}
