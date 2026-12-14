using System.Reflection;
using System.Text.Json;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Storage;

/// <summary>
/// Crea en la primera ejecución settings.json, profiles.json, terminology.json vacío
/// y los cinco prompts por defecto (spec §11 y regla 9 de la orden).
/// </summary>
public static class UserDataInitializer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static async Task EnsureInitializedAsync(
        UserDataPaths paths,
        CancellationToken cancellationToken = default)
    {
        paths.EnsureCreated();

        var profiles = Defaults.CreateProfiles();

        await WriteIfMissingAsync(
            paths.SettingsPath,
            JsonSerializer.Serialize(Defaults.CreateAppSettings(), JsonOptions),
            cancellationToken);

        await WriteIfMissingAsync(
            paths.ProfilesPath,
            JsonSerializer.Serialize(new ProfilesDocument { Profiles = [.. profiles] }, JsonOptions),
            cancellationToken);

        await WriteIfMissingAsync(
            paths.TerminologyPath,
            JsonSerializer.Serialize(new TerminologyDocument { Entries = [] }, JsonOptions),
            cancellationToken);

        foreach (var profile in profiles)
        {
            var destination = Path.Combine(paths.PromptsDirectory, profile.PromptFile);
            await WriteIfMissingAsync(destination, ReadEmbeddedPrompt(profile.PromptFile), cancellationToken);
        }
    }

    /// <summary>Lee un prompt embebido. Lo usa también PromptRepository como respaldo.</summary>
    internal static string ReadEmbeddedPrompt(string promptFile)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var suffix = ".Prompts." + promptFile;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException(
                $"No existe el prompt embebido '{promptFile}'.", promptFile);

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"No se pudo leer '{resourceName}'.", resourceName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static async Task WriteIfMissingAsync(
        string path,
        string content,
        CancellationToken cancellationToken)
    {
        if (File.Exists(path))
        {
            return;
        }

        await File.WriteAllTextAsync(path, content, cancellationToken);
    }
}
