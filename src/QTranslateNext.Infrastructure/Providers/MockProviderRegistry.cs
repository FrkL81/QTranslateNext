using QTranslateNext.Core.Abstractions;

namespace QTranslateNext.Infrastructure.Providers;

/// <summary>Registro en memoria para pruebas y para el modo QTN_MOCK=1.</summary>
public sealed class MockProviderRegistry : IProviderRegistry
{
    private readonly Dictionary<string, ITranslationProvider> _providers =
        new(StringComparer.OrdinalIgnoreCase);

    public MockProviderRegistry(params ITranslationProvider[] providers)
    {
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
