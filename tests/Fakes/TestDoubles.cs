using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Tests.Fakes;

public sealed class FakeSettingsService : ISettingsService
{
    public FakeSettingsService(AppSettings? settings = null) => Current = settings ?? Defaults.CreateAppSettings();

    public AppSettings Current { get; private set; }

    public void Set(AppSettings settings)
    {
        Current = settings;
        Changed?.Invoke(this, settings);
    }

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        Set(settings);
        return Task.CompletedTask;
    }

    public event EventHandler<AppSettings>? Changed;

    public AppSettings WithProvider(string model, string? endpoint = null, string? name = null) =>
        Current with
        {
            Provider = new ProviderSettings(name ?? Current.Provider.Name, model, endpoint ?? Current.Provider.Endpoint)
        };
}

public sealed class FakeTextReplacementService : ITextReplacementService
{
    public bool CanReplace { get; set; }

    public bool Result { get; set; } = true;

    public int ClearCalls { get; private set; }

    public List<string> ReplacedTexts { get; } = [];

    public Action? LastHideCallback { get; private set; }

    public void ClearTarget()
    {
        ClearCalls++;
        CanReplace = false;
    }

    public Task<bool> ReplaceAsync(
        string text,
        Action? hideTranslatorWindow = null,
        CancellationToken cancellationToken = default)
    {
        ReplacedTexts.Add(text);
        LastHideCallback = hideTranslatorWindow;
        return Task.FromResult(Result);
    }
}

public sealed class InMemoryTerminologyRepository : ITerminologyRepository
{
    public List<TermEntry> Entries { get; set; } = [];

    public Task<IReadOnlyList<TermEntry>> LoadAllAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<TermEntry>>(Entries.ToArray());

    public Task SaveAllAsync(IReadOnlyList<TermEntry> entries, CancellationToken cancellationToken = default)
    {
        Entries = entries.ToList();
        return Task.CompletedTask;
    }
}

public sealed class FakePromptRepository : IPromptRepository
{
    public string Load(string promptFile)
        => "Eres un traductor profesional. Traduce el texto del usuario.";
}

public sealed class InMemoryProfileRepository : IProfileRepository
{
    public Task<IReadOnlyList<TranslationProfile>> LoadAllAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<TranslationProfile>>(Defaults.CreateProfiles());
}

public sealed class FakeLanguageDetector : ILanguageDetector
{
    private readonly string _language;

    public FakeLanguageDetector(string language) => _language = language;

    public LanguageDetection Detect(string text) => new(_language, 0.99);
}

public sealed class InMemoryCache : ITranslationCache
{
    private readonly Dictionary<string, TranslationResult> _items = new();
    private readonly HashSet<string> _favorites = new();

    public int StoreCount { get; private set; }

    public Task<TranslationResult?> TryGetAsync(string cacheKey, CancellationToken cancellationToken = default)
        => Task.FromResult(_items.TryGetValue(cacheKey, out var result)
            ? result with { FromCache = true }
            : null);

    public Task StoreAsync(TranslationResult result, CancellationToken cancellationToken = default)
    {
        _items[result.CacheKey] = result;
        StoreCount++;
        return Task.CompletedTask;
    }

    public Task PurgeAsync(int maxEntries, CancellationToken cancellationToken = default)
    {
        var toRemove = _items.Keys
            .Where(key => !_favorites.Contains(key))
            .Take(Math.Max(0, _items.Count - maxEntries))
            .ToArray();

        foreach (var key in toRemove)
        {
            _items.Remove(key);
        }

        return Task.CompletedTask;
    }

    public void MarkFavorite(string cacheKey) => _favorites.Add(cacheKey);

    public Task<int> GetCountAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(_items.Count);
}

public sealed class InMemoryHistory : IHistoryRepository
{
    public Task<IReadOnlyList<TranslationResult>> QueryAsync(
        HistoryQuery query, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<TranslationResult>>([]);

    public Task SetFavoriteAsync(string cacheKey, bool isFavorite, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task DeleteAsync(string cacheKey, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task ClearAsync(bool keepFavorites = true, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
