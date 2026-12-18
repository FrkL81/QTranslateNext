using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using QTranslateNext.Core.Models;
using QTranslateNext.Infrastructure.Storage;

namespace QTranslateNext.Tests;

public class StorageTests
{
    [Fact]
    public async Task FirstRun_CreatesDefaultFilesAndPrompts()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);

            await UserDataInitializer.EnsureInitializedAsync(paths);

            Assert.True(File.Exists(paths.SettingsPath));
            Assert.True(File.Exists(paths.ProfilesPath));
            Assert.True(File.Exists(paths.TerminologyPath));

            var settings = JsonSerializer.Deserialize<AppSettings>(
                await File.ReadAllTextAsync(paths.SettingsPath))!;
            Assert.Equal(ThemeMode.Dark, settings.Ui.Theme);
            Assert.Equal("es", settings.Languages.Primary);
            Assert.Equal("en", settings.Languages.Secondary);
            Assert.Null(settings.Provider.Endpoint);
            Assert.Empty(settings.Provider.Model);

            using var profiles = JsonDocument.Parse(await File.ReadAllTextAsync(paths.ProfilesPath));
            Assert.Equal(5, profiles.RootElement.GetProperty("Profiles").GetArrayLength());

            using var terms = JsonDocument.Parse(await File.ReadAllTextAsync(paths.TerminologyPath));
            Assert.Empty(terms.RootElement.GetProperty("Entries").EnumerateArray());

            var repository = new EmbeddedPromptRepository(paths);
            Assert.Contains("Traduce", repository.Load("Standard.md"), StringComparison.OrdinalIgnoreCase);

            foreach (var name in new[] { "Standard", "Technical", "Programming", "Academic", "Informal" })
            {
                Assert.True(File.Exists(Path.Combine(paths.PromptsDirectory, name + ".md")));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PromptRepository_UserOverrideWinsOverEmbedded()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            await UserDataInitializer.EnsureInitializedAsync(paths);
            await File.WriteAllTextAsync(Path.Combine(paths.PromptsDirectory, "Standard.md"), "PROMPT PERSONALIZADO");

            Assert.Equal("PROMPT PERSONALIZADO", new EmbeddedPromptRepository(paths).Load("Standard.md"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SqliteStore_CacheHitUpdatesUsageAndReturnsResult()
    {
        var root = NewTempDirectory();
        try
        {
            var store = new SqliteTranslationStore(Path.Combine(root, "qtranslate.db"));
            var original = MakeResult("k1", "Hola", "Hello");
            await store.StoreAsync(original);

            var cached = await store.TryGetAsync("k1");

            Assert.NotNull(cached);
            Assert.True(cached.FromCache);
            Assert.Equal("Hello", cached.TranslatedText);
            Assert.Equal("Hola", cached.OriginalText);
            Assert.Equal(1, await store.GetCountAsync());
            Assert.Equal(2, await ReadUseCountAsync(Path.Combine(root, "qtranslate.db"), "k1"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SqliteStore_PurgeKeepsFavorites()
    {
        var root = NewTempDirectory();
        try
        {
            var database = Path.Combine(root, "qtranslate.db");
            var store = new SqliteTranslationStore(database);
            await store.StoreAsync(MakeResult("k1", "a", "A"));
            await store.StoreAsync(MakeResult("k2", "b", "B"));
            await store.StoreAsync(MakeResult("k3", "c", "C"));
            await store.SetFavoriteAsync("k3", true);

            await store.PurgeAsync(1);

            // Con un favorito no se puede bajar a 1: los favoritos nunca se purgan.
            Assert.Equal(2, await store.GetCountAsync());
            Assert.NotNull(await store.TryGetAsync("k3"));
            var k1 = await store.TryGetAsync("k1");
            var k2 = await store.TryGetAsync("k2");
            Assert.True((k1 is null) ^ (k2 is null), "Se purga una entrada no favorita.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SqliteStore_PurgeDeletesOldestAndKeepsRecentAndFavorites()
    {
        var root = NewTempDirectory();
        try
        {
            var store = new SqliteTranslationStore(Path.Combine(root, "qtranslate.db"));
            var now = DateTime.UtcNow;
            await store.StoreAsync(MakeResult("k1", "a", "A", timestamp: now.AddMinutes(-3)));
            await store.StoreAsync(MakeResult("k2", "b", "B", timestamp: now.AddMinutes(-2)));
            await store.StoreAsync(MakeResult("k3", "c", "C", timestamp: now));
            await store.StoreAsync(MakeResult("k4", "d", "D", timestamp: now.AddMinutes(-4)));
            await store.SetFavoriteAsync("k4", true);

            await store.PurgeAsync(1);

            Assert.Null(await store.TryGetAsync("k1"));
            Assert.Null(await store.TryGetAsync("k2"));
            Assert.NotNull(await store.TryGetAsync("k3"));
            Assert.NotNull(await store.TryGetAsync("k4"));
            Assert.Equal(2, await store.GetCountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SqliteStore_HistoryQueryFiltersAndPaginates()
    {
        var root = NewTempDirectory();
        try
        {
            var store = new SqliteTranslationStore(Path.Combine(root, "qtranslate.db"));
            await store.StoreAsync(MakeResult("k1", "hola mundo", "hello world", "es", "en"));
            await store.StoreAsync(MakeResult("k2", "bonjour", "hello", "fr", "es"));
            await store.SetFavoriteAsync("k2", true);

            var favorites = await store.QueryAsync(new HistoryQuery(null, null, true, 0, 10));
            Assert.Single(favorites);
            Assert.Equal("k2", favorites[0].CacheKey);

            var byText = await store.QueryAsync(new HistoryQuery("mundo", null, false, 0, 10));
            Assert.Single(byText);
            Assert.Equal("k1", byText[0].CacheKey);

            var byLanguage = await store.QueryAsync(new HistoryQuery(null, "fr", false, 0, 10));
            Assert.Single(byLanguage);

            var page = await store.QueryAsync(new HistoryQuery(null, null, false, 1, 1));
            Assert.Single(page);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SqliteStore_ClearKeepsFavorites()
    {
        var root = NewTempDirectory();
        try
        {
            var store = new SqliteTranslationStore(Path.Combine(root, "qtranslate.db"));
            await store.StoreAsync(MakeResult("k1", "a", "A"));
            await store.StoreAsync(MakeResult("k2", "b", "B"));
            await store.SetFavoriteAsync("k2", true);

            await store.ClearAsync();
            Assert.Single(await store.QueryAsync(new HistoryQuery(null, null, false, 0, 10)));

            await store.ClearAsync(keepFavorites: false);
            Assert.Equal(0, await store.GetCountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LegacySettingsWithoutRememberWindowSize_DefaultToFalse()
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(Defaults.CreateAppSettings()))!.AsObject();
        node["Ui"]!.AsObject().Remove("RememberWindowSize");

        var loaded = JsonSerializer.Deserialize<AppSettings>(node.ToJsonString())!;

        Assert.False(loaded.Ui.RememberWindowSize);
    }

    [Fact]
    public async Task JsonSettingsService_MigratesLegacyToggleHotkeyOnce()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var legacy = Defaults.CreateAppSettings() with
            {
                Hotkeys = new HotkeySettings("Ctrl+Alt+Q", "Ctrl+Alt+Space", true, 500, true, false)
            };
            var node = JsonNode.Parse(JsonSerializer.Serialize(legacy))!.AsObject();
            node.Remove("SchemaVersion");
            await File.WriteAllTextAsync(paths.SettingsPath, node.ToJsonString());

            var service = await JsonSettingsService.CreateAsync(paths);

            Assert.Equal("Ctrl+Alt+W", service.Current.Hotkeys.ToggleWindow);
            Assert.Equal(2, service.Current.SchemaVersion);
            using var persisted = JsonDocument.Parse(await File.ReadAllTextAsync(paths.SettingsPath));
            Assert.Equal(2, persisted.RootElement.GetProperty("SchemaVersion").GetInt32());
            Assert.Equal("Ctrl+Alt+W",
                persisted.RootElement.GetProperty("Hotkeys").GetProperty("ToggleWindow").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task JsonSettingsService_DoesNotOverwriteCustomLegacyHotkey()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var legacy = Defaults.CreateAppSettings() with
            {
                Hotkeys = new HotkeySettings("Ctrl+Alt+Q", "Ctrl+Alt+M", true, 500, true, false)
            };
            var node = JsonNode.Parse(JsonSerializer.Serialize(legacy))!.AsObject();
            node.Remove("SchemaVersion");
            await File.WriteAllTextAsync(paths.SettingsPath, node.ToJsonString());

            var service = await JsonSettingsService.CreateAsync(paths);

            Assert.Equal("Ctrl+Alt+M", service.Current.Hotkeys.ToggleWindow);
            Assert.Equal(2, service.Current.SchemaVersion);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task JsonSettingsService_SchemaVersionTwoRespectsLegacyGestureChosenAgain()
    {
        var root = NewTempDirectory();
        try
        {
            var paths = new UserDataPaths(root);
            var current = Defaults.CreateAppSettings() with
            {
                Hotkeys = new HotkeySettings("Ctrl+Alt+Q", "Ctrl+Alt+Space", true, 500, true, false),
                SchemaVersion = 2
            };
            await File.WriteAllTextAsync(paths.SettingsPath, JsonSerializer.Serialize(current));

            var service = await JsonSettingsService.CreateAsync(paths);

            Assert.Equal("Ctrl+Alt+Space", service.Current.Hotkeys.ToggleWindow);
            Assert.Equal(2, service.Current.SchemaVersion);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "qtn-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static TranslationResult MakeResult(
        string key,
        string original,
        string translated,
        string source = "en",
        string target = "es",
        DateTime? timestamp = null)
        => new(translated, original, source, target, "Standard", "Mock", "mock-model",
            key, timestamp ?? DateTime.UtcNow, false);

    private static async Task<int> ReadUseCountAsync(string database, string key)
    {
        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT UseCount FROM Translations WHERE CacheKey = $key";
        command.Parameters.AddWithValue("$key", key);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
