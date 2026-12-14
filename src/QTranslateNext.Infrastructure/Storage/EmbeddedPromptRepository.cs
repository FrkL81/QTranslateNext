using QTranslateNext.Core.Abstractions;

namespace QTranslateNext.Infrastructure.Storage;

/// <summary>
/// Carga primero la sobrescritura del usuario en %AppData%\QTranslateNext\prompts\,
/// y si no existe usa el prompt embebido del ensamblado.
/// </summary>
public sealed class EmbeddedPromptRepository : IPromptRepository
{
    private readonly UserDataPaths _paths;

    public EmbeddedPromptRepository(UserDataPaths paths) => _paths = paths;

    public string Load(string promptFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(promptFile);

        var userPath = Path.Combine(_paths.PromptsDirectory, promptFile);
        if (File.Exists(userPath))
        {
            return File.ReadAllText(userPath);
        }

        return UserDataInitializer.ReadEmbeddedPrompt(promptFile);
    }
}
