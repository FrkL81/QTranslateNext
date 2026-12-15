using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Infrastructure.Storage;

/// <summary>
/// Una sola tabla Translations para historial y caché (ADR-003, spec §11.2).
/// ITranslationCache busca por CacheKey; IHistoryRepository ordena por LastUsedAt.
/// </summary>
public sealed class SqliteTranslationStore : ITranslationCache, IHistoryRepository
{
    private const string SelectColumns =
        "TranslatedText, OriginalText, SourceLanguage, TargetLanguage, ProfileName, " +
        "Provider, Model, CacheKey, CreatedAt";

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS Translations (
            Id             INTEGER PRIMARY KEY AUTOINCREMENT,
            CacheKey       TEXT NOT NULL UNIQUE,
            OriginalText   TEXT NOT NULL,
            TranslatedText TEXT NOT NULL,
            SourceLanguage TEXT NOT NULL,
            TargetLanguage TEXT NOT NULL,
            ProfileName    TEXT NOT NULL,
            Provider       TEXT NOT NULL,
            Model          TEXT NOT NULL,
            CreatedAt      DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            LastUsedAt     DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            UseCount       INTEGER  NOT NULL DEFAULT 1,
            IsFavorite     INTEGER  NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS idx_translations_lastused ON Translations(LastUsedAt);
        CREATE INDEX IF NOT EXISTS idx_translations_favorite ON Translations(IsFavorite);
        """;

    private readonly string _connectionString;

    public SqliteTranslationStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();
    }

    public async Task<TranslationResult?> TryGetAsync(
        string cacheKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Translations WHERE CacheKey = $key";
        command.Parameters.AddWithValue("$key", cacheKey);

        TranslationResult? result;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            result = await reader.ReadAsync(cancellationToken) ? Map(reader) : null;
        }

        if (result is null)
        {
            return null;
        }

        await using var update = connection.CreateCommand();
        update.CommandText =
            "UPDATE Translations SET LastUsedAt = $now, UseCount = UseCount + 1 WHERE CacheKey = $key";
        update.Parameters.AddWithValue("$now", FormatTimestamp(DateTime.UtcNow));
        update.Parameters.AddWithValue("$key", cacheKey);
        await update.ExecuteNonQueryAsync(cancellationToken);

        return result with { FromCache = true };
    }

    public async Task StoreAsync(TranslationResult result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        var now = FormatTimestamp(result.Timestamp == default ? DateTime.UtcNow : result.Timestamp);

        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Translations
                (CacheKey, OriginalText, TranslatedText, SourceLanguage, TargetLanguage,
                 ProfileName, Provider, Model, CreatedAt, LastUsedAt, UseCount)
            VALUES
                ($key, $original, $translated, $source, $target,
                 $profile, $provider, $model, $now, $now, 1)
            ON CONFLICT(CacheKey) DO UPDATE SET
                OriginalText   = excluded.OriginalText,
                TranslatedText = excluded.TranslatedText,
                SourceLanguage = excluded.SourceLanguage,
                TargetLanguage = excluded.TargetLanguage,
                ProfileName    = excluded.ProfileName,
                Provider       = excluded.Provider,
                Model          = excluded.Model,
                LastUsedAt     = excluded.LastUsedAt,
                UseCount       = Translations.UseCount + 1;
            """;
        AddResultParameters(command, result, now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task PurgeAsync(int maxEntries, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM Translations WHERE CacheKey IN (
                SELECT CacheKey FROM Translations
                WHERE IsFavorite = 0
                ORDER BY LastUsedAt DESC, UseCount DESC, Id DESC
                LIMIT -1 OFFSET $max
            );
            """;
        command.Parameters.AddWithValue("$max", Math.Max(0, maxEntries));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> GetCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Translations";
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<TranslationResult>> QueryAsync(
        HistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Take <= 0)
        {
            return [];
        }

        var sql = new StringBuilder($"SELECT {SelectColumns} FROM Translations WHERE 1 = 1");

        if (query.FavoritesOnly)
        {
            sql.Append(" AND IsFavorite = 1");
        }

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            sql.Append(" AND (OriginalText LIKE $text OR TranslatedText LIKE $text)");
        }

        if (!string.IsNullOrWhiteSpace(query.Language))
        {
            sql.Append(" AND (SourceLanguage = $lang OR TargetLanguage = $lang)");
        }

        sql.Append(" ORDER BY LastUsedAt DESC, Id DESC LIMIT $take OFFSET $skip");

        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql.ToString();

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            command.Parameters.AddWithValue("$text", $"%{query.Text}%");
        }

        if (!string.IsNullOrWhiteSpace(query.Language))
        {
            command.Parameters.AddWithValue("$lang", query.Language);
        }

        command.Parameters.AddWithValue("$take", query.Take);
        command.Parameters.AddWithValue("$skip", Math.Max(0, query.Skip));

        var results = new List<TranslationResult>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(Map(reader));
        }

        return results;
    }

    public async Task SetFavoriteAsync(
        string cacheKey,
        bool isFavorite,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Translations SET IsFavorite = $favorite WHERE CacheKey = $key";
        command.Parameters.AddWithValue("$favorite", isFavorite ? 1 : 0);
        command.Parameters.AddWithValue("$key", cacheKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(string cacheKey, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Translations WHERE CacheKey = $key";
        command.Parameters.AddWithValue("$key", cacheKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task ClearAsync(bool keepFavorites = true, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = keepFavorites
            ? "DELETE FROM Translations WHERE IsFavorite = 0"
            : "DELETE FROM Translations";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static TranslationResult Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetString(5),
        reader.GetString(6),
        reader.GetString(7),
        reader.GetDateTime(8),
        false);

    private static void AddResultParameters(
        SqliteCommand command,
        TranslationResult result,
        string now)
    {
        command.Parameters.AddWithValue("$key", result.CacheKey);
        command.Parameters.AddWithValue("$original", result.OriginalText);
        command.Parameters.AddWithValue("$translated", result.TranslatedText);
        command.Parameters.AddWithValue("$source", result.SourceLanguage);
        command.Parameters.AddWithValue("$target", result.TargetLanguage);
        command.Parameters.AddWithValue("$profile", result.ProfileName);
        command.Parameters.AddWithValue("$provider", result.Provider);
        command.Parameters.AddWithValue("$model", result.Model);
        command.Parameters.AddWithValue("$now", now);
    }

    private static string FormatTimestamp(DateTime timestamp)
        => timestamp.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
}
