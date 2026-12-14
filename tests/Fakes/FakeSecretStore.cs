using QTranslateNext.Core.Abstractions;

namespace QTranslateNext.Tests.Fakes;

public sealed class FakeSecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _secrets = new();

    public string Location => "(en memoria)";

    public string? Get(string name) => _secrets.TryGetValue(name, out var value) ? value : null;

    public void Set(string name, string value) => _secrets[name] = value;

    public void Remove(string name) => _secrets.Remove(name);
}
