namespace QTranslateNext.Core.Models;

/// <summary>Resultado de generar un diccionario de interfaz con el modelo.</summary>
public record UiTranslationReport(
    string LanguageCode,
    string FilePath,
    int TranslatedKeys,
    int TotalKeys);
