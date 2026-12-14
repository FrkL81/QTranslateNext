using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.App.Services;

/// <summary>Conmuta al proveedor simulado sin modificar settings.json.</summary>
internal sealed class MockSettingsService : ISettingsService
{
    private readonly ISettingsService _inner;

    public MockSettingsService(ISettingsService inner) => _inner = inner;

    public AppSettings Current => WithMock(_inner.Current);

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        => _inner.SaveAsync(WithMock(settings), cancellationToken);

    public event EventHandler<AppSettings>? Changed
    {
        add => _inner.Changed += value;
        remove => _inner.Changed -= value;
    }

    private static AppSettings WithMock(AppSettings settings) => settings with
    {
        Provider = new ProviderSettings("Mock", "mock-model", settings.Provider.Endpoint)
    };
}
