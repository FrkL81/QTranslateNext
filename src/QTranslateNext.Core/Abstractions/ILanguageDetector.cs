using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>Detector local de idioma: sin red y sin LLM; analiza una muestra del inicio.</summary>
public interface ILanguageDetector
{
    LanguageDetection Detect(string text);
}
