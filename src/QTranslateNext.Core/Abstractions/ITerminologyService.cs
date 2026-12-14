using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Memoria terminológica local. Coincidencia por palabra completa, sin distinguir mayúsculas,
/// términos largos primero y con límites obligatorios (contracts §6.5).
/// </summary>
public interface ITerminologyService
{
    /// <summary>
    /// Carga (o recarga) el diccionario en memoria antes de usar FindMatches.
    /// Añadido respecto a contracts §3.2: FindMatches es síncrono y necesita una instantánea ya cargada.
    /// </summary>
    Task ReloadAsync(CancellationToken cancellationToken = default);

    IReadOnlyList<TermEntry> FindMatches(
        string text,
        string sourceLang,
        string targetLang,
        int maxTerms = 200);

    void AddTerm(TermEntry entry);

    void RemoveTerm(string sourceTerm, string sourceLang, string targetLang);

    IReadOnlyList<TermEntry> Search(string query, string? lang = null, int limit = 100);

    Task SaveAsync(CancellationToken cancellationToken = default);

    Task ImportAsync(string path, CancellationToken cancellationToken = default);

    Task ExportAsync(string path, CancellationToken cancellationToken = default);
}
