using System.Text.Json;
using System.Text.RegularExpressions;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Services;

/// <summary>
/// Memoria terminológica: coincide por palabra completa, sin distinguir mayúsculas,
/// da prioridad a los términos más largos y respeta los límites (spec §14, contracts §6.5).
/// </summary>
public sealed class TerminologyService : ITerminologyService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly ITerminologyRepository _repository;
    private IReadOnlyList<TermEntry> _entries = [];

    public TerminologyService(ITerminologyRepository repository) => _repository = repository;

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
        => _entries = await _repository.LoadAllAsync(cancellationToken) ?? [];

    public IReadOnlyList<TermEntry> FindMatches(
        string text,
        string sourceLang,
        string targetLang,
        int maxTerms = 200)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (maxTerms <= 0 || _entries.Count == 0 || text.Length == 0)
        {
            return [];
        }

        var candidates = _entries.Where(entry =>
            !string.IsNullOrWhiteSpace(entry.SourceTerm) &&
            SameLanguage(entry.SourceLang, sourceLang) &&
            SameLanguage(entry.TargetLang, targetLang));

        var found = new List<(TermEntry Entry, int Index, int Length)>();

        foreach (var entry in candidates)
        {
            var pattern = @"(?<![\p{L}\p{N}])" +
                Regex.Escape(entry.SourceTerm) + @"(?![\p{L}\p{N}])";
            var regex = new Regex(pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            foreach (Match match in regex.Matches(text))
            {
                found.Add((entry, match.Index, match.Length));
            }
        }

        // Términos largos primero; entre igual longitud, orden de aparición.
        found.Sort((a, b) =>
        {
            var byLength = b.Length.CompareTo(a.Length);
            return byLength != 0 ? byLength : a.Index.CompareTo(b.Index);
        });

        var accepted = new List<TermEntry>();
        var occupied = new List<(int Start, int End)>();

        foreach (var match in found)
        {
            if (accepted.Count >= maxTerms)
            {
                break;
            }

            var start = match.Index;
            var end = start + match.Length;
            if (occupied.Any(range => start < range.End && end > range.Start))
            {
                continue;
            }

            occupied.Add((start, end));
            accepted.Add(match.Entry);
        }

        return accepted;
    }

    public void AddTerm(TermEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        RemoveTerm(entry.SourceTerm, entry.SourceLang, entry.TargetLang);
        _entries = [.. _entries, entry];
    }

    public void RemoveTerm(string sourceTerm, string sourceLang, string targetLang)
        => _entries = _entries.Where(entry =>
            !(string.Equals(entry.SourceTerm, sourceTerm, StringComparison.OrdinalIgnoreCase) &&
              SameLanguage(entry.SourceLang, sourceLang) &&
              SameLanguage(entry.TargetLang, targetLang)))
            .ToArray();

    public IReadOnlyList<TermEntry> Search(string query, string? lang = null, int limit = 100)
    {
        if (limit <= 0)
        {
            return [];
        }

        var filtered = _entries.Where(entry =>
            (lang is null || SameLanguage(entry.SourceLang, lang) || SameLanguage(entry.TargetLang, lang)) &&
            (string.IsNullOrWhiteSpace(query) ||
             entry.SourceTerm.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             entry.TargetTerm.Contains(query, StringComparison.OrdinalIgnoreCase)));

        return filtered.Take(limit).ToArray();
    }

    public Task SaveAsync(CancellationToken cancellationToken = default)
        => _repository.SaveAllAsync(_entries, cancellationToken);

    public async Task ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var json = await File.ReadAllTextAsync(path, cancellationToken);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        List<TermEntry> entries;
        if (root.ValueKind == JsonValueKind.Array)
        {
            entries = root.Deserialize<List<TermEntry>>(JsonOptions) ?? [];
        }
        else if (root.ValueKind == JsonValueKind.Object &&
                 root.EnumerateObject().FirstOrDefault(property =>
                     string.Equals(property.Name, "entries", StringComparison.OrdinalIgnoreCase))
                     .Value is { ValueKind: JsonValueKind.Array } array)
        {
            entries = array.Deserialize<List<TermEntry>>(JsonOptions) ?? [];
        }
        else
        {
            throw new JsonException(
                "El archivo debe ser un array de términos o un documento con la propiedad 'entries'.");
        }

        _entries = entries;
        await _repository.SaveAllAsync(_entries, cancellationToken);
    }

    public async Task ExportAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var json = JsonSerializer.Serialize(_entries, JsonOptions);
        await File.WriteAllTextAsync(path, json, cancellationToken);
    }

    private static bool SameLanguage(string a, string b)
        => string.Equals(a.Split('-')[0], b.Split('-')[0], StringComparison.OrdinalIgnoreCase);
}
