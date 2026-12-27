using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QTranslateNext.App.Services;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.App.ViewModels;

public sealed record HistoryEntryViewModel(
    string CacheKey,
    string OriginalText,
    string TranslatedText,
    string SourceLanguage,
    string TargetLanguage,
    bool IsFavorite);

/// <summary>Panel lateral de historial: búsqueda, idioma, favoritos, paginación y reutilización.</summary>
public partial class HistoryViewModel : ObservableObject
{
    private readonly IHistoryRepository _history;
    private readonly ITranslationCache _cache;
    private readonly ILocalizationService _localization;
    private int _lastCount;

    public HistoryViewModel(
        IHistoryRepository history,
        ITranslationCache cache,
        ISettingsService settings,
        ILocalizationService? localization = null)
    {
        _history = history;
        _cache = cache;
        _localization = localization ?? FallbackLocalizationService.Instance;
        Loc = new Loc(_localization);
        _localization.LanguageChanged += (_, _) => UiThread.Post(RefreshStatus);
        RefreshLanguageOptions(settings.Current.Languages);

        settings.Changed += (_, updated) => UiThread.Post(
            () => RefreshLanguageOptions(updated.Languages));
    }

    public Loc Loc { get; }

    public ObservableCollection<HistoryEntryViewModel> Items { get; } = [];

    public ObservableCollection<string> LanguageOptions { get; } = [];

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string? languageFilter;
    [ObservableProperty] private bool favoritesOnly;
    [ObservableProperty] private HistoryEntryViewModel? selectedEntry;
    [ObservableProperty] private int page;
    [ObservableProperty] private int pageSize = 15;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private bool canGoBack;
    [ObservableProperty] private bool canGoForward;

    /// <summary>El ViewModel principal muestra la entrada sin llamar al proveedor.</summary>
    public event EventHandler<TranslationResult>? EntrySelected;

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        var query = new HistoryQuery(
            string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
            string.IsNullOrWhiteSpace(LanguageFilter) ? null : LanguageFilter,
            FavoritesOnly,
            Page * PageSize,
            PageSize);

        var results = await _history.QueryAsync(query, cancellationToken);
        var favorites = await _history.QueryAsync(
            new HistoryQuery(null, null, true, 0, 10000), cancellationToken);
        var favoriteKeys = favorites.Select(item => item.CacheKey).ToHashSet(StringComparer.Ordinal);

        Items.Clear();
        foreach (var result in results)
        {
            Items.Add(new HistoryEntryViewModel(
                result.CacheKey, result.OriginalText, result.TranslatedText,
                result.SourceLanguage, result.TargetLanguage,
                favoriteKeys.Contains(result.CacheKey)));
        }

        CanGoBack = Page > 0;
        CanGoForward = results.Count == PageSize;
        _lastCount = Items.Count;
        RefreshStatus();
    }

    private void RefreshStatus() => StatusText = Loc.Get("History.EntryCount", _lastCount);

    [RelayCommand]
    private async Task UseSelectedAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedEntry is null)
        {
            return;
        }

        // Un acierto de caché actualiza LastUsedAt/UseCount y evita cualquier llamada al proveedor.
        var cached = await _cache.TryGetAsync(SelectedEntry.CacheKey, cancellationToken);
        if (cached is not null)
        {
            EntrySelected?.Invoke(this, cached with { FromCache = true });
        }
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedEntry is null)
        {
            return;
        }

        await _history.SetFavoriteAsync(
            SelectedEntry.CacheKey, !SelectedEntry.IsFavorite, cancellationToken);
        await RefreshAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedEntry is null)
        {
            return;
        }

        await _history.DeleteAsync(SelectedEntry.CacheKey, cancellationToken);
        await RefreshAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _history.ClearAsync(keepFavorites: true, cancellationToken);
        Page = 0;
        await RefreshAsync(cancellationToken);
    }

    [RelayCommand]
    private void NextPage()
    {
        if (CanGoForward)
        {
            Page++;
            _ = RefreshAsync();
        }
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (CanGoBack)
        {
            Page--;
            _ = RefreshAsync();
        }
    }

    /// <summary>El filtro se mantiene aunque la lista configurada cambie de referencia.</summary>
    private void RefreshLanguageOptions(LanguageSettings languages)
    {
        var previous = LanguageFilter;

        var options = new List<string> { string.Empty };
        foreach (var language in languages.GetAvailableLanguages())
        {
            if (!options.Any(existing => string.Equals(existing, language, StringComparison.OrdinalIgnoreCase)))
            {
                options.Add(language);
            }
        }

        if (!string.IsNullOrWhiteSpace(previous) &&
            !options.Any(existing => string.Equals(existing, previous, StringComparison.OrdinalIgnoreCase)))
        {
            options.Add(previous);
        }

        LanguageOptions.Clear();
        foreach (var option in options)
        {
            LanguageOptions.Add(option);
        }

        LanguageFilter = previous ?? string.Empty;
    }
}
