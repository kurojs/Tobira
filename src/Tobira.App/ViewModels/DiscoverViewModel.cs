using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Tobira.Core.Catalog;

namespace Tobira.ViewModels;

/// <summary>
/// Drives the Search page: debounced search with suggestions.
/// </summary>
public sealed partial class DiscoverViewModel : ObservableObject
{
    public static readonly IReadOnlyList<string> SeedQueries = new[]
    {
        "JLPT N1",
        L.T("SuggestRadio"),
        L.T("SuggestNews"),
        L.T("SuggestHistory"),
        L.T("SuggestLanguage"),
    };

    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(350);

    private readonly ICatalogClient _catalog;
    private CancellationTokenSource? _pendingSearch;

    public DiscoverViewModel(ICatalogClient catalog)
    {
        _catalog = catalog;
        SearchText = string.Empty;
        ErrorMessage = string.Empty;
    }

    public ObservableCollection<ShowItem> Results { get; } = new();

    [ObservableProperty]
    public partial string SearchText { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool HasResults { get; set; }

    /// <summary>Suggestions matching what the user typed, always seeded with study queries.</summary>
    public IReadOnlyList<string> GetSuggestions(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return SeedQueries;
        }

        var matches = SeedQueries
            .Where(seed => seed.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matches.Count == 0)
        {
            matches.Add(query.Trim());
        }

        return matches;
    }

    /// <summary>Debounced entry point used by the search box.</summary>
    public void QueueSearch(string term)
    {
        _pendingSearch?.Cancel();
        _pendingSearch?.Dispose();
        _pendingSearch = new CancellationTokenSource();

        _ = RunDebouncedSearchAsync(term, _pendingSearch.Token);
    }

    public async Task SearchAsync(string term, CancellationToken cancellationToken = default)
    {
        var trimmed = term?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            Results.Clear();
            HasResults = false;
            return;
        }

        IsBusy = true;
        ClearError();

        try
        {
            var shows = await _catalog.SearchShowsAsync(trimmed, 50, cancellationToken);

            Results.Clear();
            foreach (var show in shows)
            {
                Results.Add(new ShowItem(show));
            }

            HasResults = Results.Count > 0;
            if (!HasResults)
            {
                SetError(L.F("NoResults", trimmed));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is CatalogException or HttpRequestException)
        {
            SetError(L.T("SearchFailed"));
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsBusy = false;
            }
        }
    }

    private async Task RunDebouncedSearchAsync(string term, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(DebounceDelay, cancellationToken);
            await SearchAsync(term, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void SetError(string message)
    {
        ErrorMessage = message;
        HasError = true;
    }

    private void ClearError()
    {
        ErrorMessage = string.Empty;
        HasError = false;
    }
}
