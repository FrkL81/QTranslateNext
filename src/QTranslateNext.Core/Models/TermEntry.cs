namespace QTranslateNext.Core.Models;

/// <summary>
/// Entrada de la memoria terminológica. La lógica de coincidencia vive en TerminologyService.
/// </summary>
public record TermEntry(
    string SourceTerm,
    string TargetTerm,
    string SourceLang,
    string TargetLang,
    string[] Tags,
    bool UserDefined,
    DateTime CreatedAt,
    DateTime? ModifiedAt);
