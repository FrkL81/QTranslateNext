namespace QTranslateNext.Core.Abstractions;

/// <summary>Almacén protegido de claves API (DPAPI en Windows, ámbito de usuario).</summary>
public interface ISecretStore
{
    string? Get(string name);

    void Set(string name, string value);

    void Remove(string name);

    /// <summary>Ruta legible donde se guardan los secretos, para mostrar en ajustes.</summary>
    string Location { get; }
}
