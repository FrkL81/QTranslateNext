using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Claves API cifradas con DPAPI en el ámbito del usuario de Windows (spec §16.2).
/// Nunca se guardan en settings.json.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore : ISecretStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("QTranslateNext.v1");

    private readonly string _path;

    public DpapiSecretStore(UserDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "DPAPI solo está disponible en Windows; el MVP tiene como objetivo Windows 10/11.");
        }

        _path = Path.Combine(paths.Root, "secrets.dat");
    }

    public string Location => _path;

    public string? Get(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var secrets = Load();
        if (!secrets.TryGetValue(name, out var encoded))
        {
            return null;
        }

        var bytes = ProtectedData.Unprotect(
            Convert.FromBase64String(encoded), Entropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }

    public void Set(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);

        var secrets = Load();
        var bytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser);
        secrets[name] = Convert.ToBase64String(bytes);
        Save(secrets);
    }

    public void Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var secrets = Load();
        if (secrets.Remove(name))
        {
            Save(secrets);
        }
    }

    private Dictionary<string, string> Load()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        var json = File.ReadAllText(_path);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
    }

    private void Save(Dictionary<string, string> secrets)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_path, JsonSerializer.Serialize(secrets));
    }
}
