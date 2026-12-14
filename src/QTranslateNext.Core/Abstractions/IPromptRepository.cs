namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Carga el prompt de un perfil: primero la sobrescritura del usuario en %AppData%,
/// y si no existe, el prompt embebido por defecto.
/// </summary>
public interface IPromptRepository
{
    string Load(string promptFile);
}
