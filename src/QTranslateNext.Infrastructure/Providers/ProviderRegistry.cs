using QTranslateNext.Core.Abstractions;

namespace QTranslateNext.Infrastructure.Providers;

/// <summary>Registro de proveedores disponibles, alimentado por el composition root.</summary>
public sealed class ProviderRegistry : IProviderRegistry
{
    private readonly Dictionary<string, ITranslationProvider> _providers =
        new(StringComparer.OrdinalIgnoreCase);

    public ProviderRegistry(IEnumerable<ITranslationProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        foreach (var provider in providers)
        {
            _providers[provider.Name] = provider;
        }
    }

    public ITranslationProvider Get(string name)
        => _providers.TryGetValue(name, out var provider)
            ? provider
            : throw new KeyNotFoundException($"No hay un proveedor registrado con el nombre '{name}'.");

    public IReadOnlyList<string> Names => _providers.Keys.ToArray();
}
