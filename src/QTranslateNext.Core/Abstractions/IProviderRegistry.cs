namespace QTranslateNext.Core.Abstractions;

/// <summary>Obtiene proveedores por nombre (incluido el alternativo opcional).</summary>
public interface IProviderRegistry
{
    ITranslationProvider Get(string name);

    IReadOnlyList<string> Names { get; }
}
