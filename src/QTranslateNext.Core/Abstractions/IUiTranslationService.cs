using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>Genera un archivo JSON de interfaz traducido por el modelo configurado.</summary>
public interface IUiTranslationService
{
    Task<UiTranslationReport> GenerateTranslationAsync(
        string targetLanguageInput,
        CancellationToken cancellationToken = default,
        IProgress<string>? progress = null);
}
