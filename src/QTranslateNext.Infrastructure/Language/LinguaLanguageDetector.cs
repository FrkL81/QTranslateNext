using Lingua;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Language;

/// <summary>
/// Detector local con Lingua (NuGet SearchPioneer.Lingua), modo de baja precisión,
/// idiomas restringidos (es, en, pt, fr, de, it por defecto) y muestra de 2000 caracteres.
/// Sin red y sin LLM.
/// </summary>
public sealed class LinguaLanguageDetector : ILanguageDetector
{
    private const int SampleCharacters = 2000;

    private readonly global::Lingua.LanguageDetector _detector;

    public LinguaLanguageDetector(IEnumerable<string>? languageCodes = null)
    {
        var codes = (languageCodes ?? new[] { "es", "en", "pt", "fr", "de", "it" })
            .Select(NormalizeCode)
            .Where(code => code is not null)
            .Select(code => code!.Value)
            .Distinct()
            .ToArray();

        if (codes.Length == 0)
        {
            codes = [global::Lingua.Language.Spanish, global::Lingua.Language.English];
        }

        _detector = global::Lingua.LanguageDetectorBuilder
            .FromLanguages(codes)
            .WithLowAccuracyMode()
            .Build();
    }

    public LanguageDetection Detect(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new LanguageDetection("unknown", 0.0);
        }

        var sample = text.Length <= SampleCharacters ? text : text[..SampleCharacters];
        var detected = _detector.DetectLanguageOf(sample);
        var code = ToCode(detected) ?? "unknown";

        double confidence = 0.0;
        if (detected != global::Lingua.Language.Unknown)
        {
            var confidences = _detector.ComputeLanguageConfidenceValues(sample);
            if (confidences.TryGetValue(detected, out var value))
            {
                confidence = value;
            }
        }

        return new LanguageDetection(code, confidence);
    }

    private static global::Lingua.Language? NormalizeCode(string code)
    {
        var primary = code.Split('-')[0].ToLowerInvariant();
        return primary switch
        {
            "es" => global::Lingua.Language.Spanish,
            "en" => global::Lingua.Language.English,
            "pt" => global::Lingua.Language.Portuguese,
            "fr" => global::Lingua.Language.French,
            "de" => global::Lingua.Language.German,
            "it" => global::Lingua.Language.Italian,
            _ => null
        };
    }

    private static string? ToCode(global::Lingua.Language language) => language switch
    {
        global::Lingua.Language.Spanish => "es",
        global::Lingua.Language.English => "en",
        global::Lingua.Language.Portuguese => "pt",
        global::Lingua.Language.French => "fr",
        global::Lingua.Language.German => "de",
        global::Lingua.Language.Italian => "it",
        _ => null
    };
}
