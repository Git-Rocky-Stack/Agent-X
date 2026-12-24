using System.Collections.ObjectModel;
using System.Diagnostics;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Search;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

// Search view model
//
// Drives the Semantic Search page: accepts user queries, performs vector
// similarity search via ISemanticSearchService, manages results display,
// search history, file-type filtering, saved filters, and latency reporting.

public partial class SearchViewModel : ObservableObject
{
    private readonly ISemanticSearchService _searchService;
    private readonly IHybridSearchOrchestrator _hybridSearchOrchestrator;
    private readonly IDocumentService _documentService;
    private readonly ICollectionService _collectionService;
    private readonly ILogger _logger;
    private readonly ILocalizationService _localization;
    private readonly IWorkflowLaunchService _workflowLaunchService;

    // -- Search Input & State -------------------------------------
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SearchCommand))] private string _queryText = string.Empty;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private bool _showNoResults;
    [ObservableProperty] private int _totalResults;
    [ObservableProperty] private double _searchLatencyMs;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters))] private string? _selectedFileTypeFilter;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private SearchMode _searchMode = SearchMode.Semantic;

    // -- Advanced Filters -----------------------------------------
    [ObservableProperty] private bool _isAdvancedFiltersOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters), nameof(AdvancedLabel))] private double _minScoreFilter = DefaultMinScore;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters), nameof(AdvancedLabel))] private int _topKFilter = DefaultMaxResults;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters), nameof(AdvancedLabel))] private DateTimeOffset? _createdAfterDate;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters), nameof(AdvancedLabel))] private DateTimeOffset? _createdBeforeDate;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters))] private long? _selectedCollectionId;

    private const double DefaultMinScore = 30;
    private const int DefaultMaxResults = 20;

    /// <summary>True when any filter is set, so there is something for Clear Filters to lift.</summary>
    public bool HasFilters =>
        SelectedFileTypeFilter is not null
        || SelectedCollectionId is not null
        || AdvancedFilterCount > 0;

    /// <summary>
    /// The name of the key in front of the finer settings. It counts the ones that are set, so they
    /// are not forgotten while they are out of sight.
    /// </summary>
    public string AdvancedLabel => AdvancedFilters.Label(_localization, AdvancedFilterCount);

    private int AdvancedFilterCount => AdvancedFilters.Count(
        MinScoreFilter != DefaultMinScore,
        TopKFilter != DefaultMaxResults,
        CreatedAfterDate is not null,
        CreatedBeforeDate is not null);

    // -- Sort -----------------------------------------------------
    [ObservableProperty] private int _selectedSortIndex;

    // -- Saved Filters --------------------------------------------
    [ObservableProperty] private bool _hasSavedFilters;

    // -- Observable Collections ------------------------------------
    public ObservableCollection<SearchResultItem> Results { get; } = new();
    public ObservableCollection<SearchHistoryItem> SearchHistory { get; } = new();
    public ObservableCollection<SavedFilterItem> SavedFilters { get; } = new();

    /// <summary>The collections to search in, after the entry that searches everything.</summary>
    public ObservableCollection<FilterOption<long?>> CollectionOptions { get; }

    /// <summary>
    /// The entry <see cref="SelectedCollectionId"/> stands on. Choosing another one searches
    /// again. The drop-down sets null while its entries are being replaced, which is ignored.
    /// </summary>
    public FilterOption<long?>? SelectedCollectionOption
    {
        get => CollectionOptions.FirstOrDefault(option => option.Value == SelectedCollectionId);
        set
        {
            if (value is not null && value.Value != SelectedCollectionId)
            {
                SelectedCollectionId = value.Value;
                _ = SearchAgainAsync();
            }
        }
    }

    // -- Internal history storage ---------------------------------
    private readonly List<SearchHistoryItem> _historyStore = new();

    // Concurrent searches
    // Each search claims the next generation; only the newest may update the results.
    private int _searchGeneration;
    private CancellationTokenSource? _searchCts;
    public NavigateHandler? NavigateRequested { get; set; }

    /// <summary>True when the current search mode is Semantic.</summary>
    public bool IsSemanticMode => SearchMode == SearchMode.Semantic;

    /// <summary>True when the current search mode is Keyword.</summary>
    public bool IsKeywordMode => SearchMode == SearchMode.Keyword;

    /// <summary>True when the current search mode is Hybrid.</summary>
    public bool IsHybridMode => SearchMode == SearchMode.Hybrid;

    public SearchViewModel(
        ISemanticSearchService searchService,
        IHybridSearchOrchestrator hybridSearchOrchestrator,
        IDocumentService documentService,
        ICollectionService collectionService,
        ILogger logger,
        ILocalizationService localization,
        IWorkflowLaunchService workflowLaunchService)
    {
        _searchService = searchService;
        _hybridSearchOrchestrator = hybridSearchOrchestrator;
        _documentService = documentService;
        _collectionService = collectionService;
        _logger = logger;
        _localization = localization;
        CollectionOptions = new(CollectionPicker.List(_localization.GetString("Collections_All"), []));
        _workflowLaunchService = workflowLaunchService;
        StatusMessage = string.Empty;
        _logger.Debug("SearchViewModel created with services");
    }

    /// <summary>
    /// Called by the generated code when SearchMode changes.
    /// Notifies computed property changes for mode-dependent UI bindings.
    /// </summary>
    partial void OnSearchModeChanged(SearchMode value)
    {
        OnPropertyChanged(nameof(IsSemanticMode));
        OnPropertyChanged(nameof(IsKeywordMode));
        OnPropertyChanged(nameof(IsHybridMode));
    }

    // -- Initialization --

    public async Task InitializeAsync()
    {
        _logger.Information("SearchViewModel initializing...");

        try
        {
            await LoadSearchHistoryAsync();
            await LoadCollectionFiltersAsync(); // a saved search is shown with its collection's name
            await LoadSavedFiltersAsync();
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to initialize SearchViewModel");
            StatusMessage = string.Empty;
        }
    }

    private async Task LoadSearchHistoryAsync()
    {
        try
        {
            var entries = await _searchService.GetSearchHistoryAsync(20);
            _historyStore.Clear();

            foreach (var entry in entries)
            {
                _historyStore.Add(new SearchHistoryItem
                {
                    QueryText = entry.QueryText,
                    ResultCount = entry.ResultCount,
                    SearchedAgo = FormatHelper.TimeAgoWithMonths(entry.SearchedAt)
                });
            }

            SyncHistoryToObservable();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to load search history from database");
        }
    }

    // -- Commands --

    /// <summary>
    /// Applies a query handed over by whatever navigated here (the dashboard search box,
    /// the command palette) and runs it, so the user lands on results rather than an
    /// empty search page.
    /// </summary>
    public async Task ApplyNavigationParameterAsync(object? parameter)
    {
        if (parameter is not string query || string.IsNullOrWhiteSpace(query))
        {
            return;
        }

        QueryText = query;
        await SearchAsync();
    }

    private bool HasQuery => !string.IsNullOrWhiteSpace(QueryText);

    /// <summary>
    /// Performs search using the current QueryText and SearchMode,
    /// applies any active file-type filter, updates Results,
    /// and records the search in history.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasQuery))]
    private async Task SearchAsync()
    {
        var query = QueryText?.Trim();
        if (string.IsNullOrWhiteSpace(query))
            return;

        // A newer search supersedes one still running (a history click or a filter change
        // while results load). The older one is cancelled, and the generation check keeps
        // it from writing its results over the newer ones if it finishes anyway.
        var generation = Interlocked.Increment(ref _searchGeneration);
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _searchCts, cts);
        CancelQuietly(previous);

        IsSearching = true;
        ShowNoResults = false;
        HasResults = false;
        StatusMessage = _localization.GetString("Search_Searching");

        try
        {
            // The date pickers yield local calendar days while ImportedAt is stored in UTC;
            // the "before" day is inclusive, so its bound is the end of that day.
            var searchQuery = new SearchQuery
            {
                QueryText = query,
                TopK = TopKFilter,
                MinScore = (float)(MinScoreFilter / 100.0),
                CollectionId = SelectedCollectionId,
                FileTypeFilter = SelectedFileTypeFilter,
                CreatedAfter = CreatedAfterDate.HasValue ? LocalDayRange.StartUtc(CreatedAfterDate.Value.DateTime) : null,
                CreatedBefore = CreatedBeforeDate.HasValue ? LocalDayRange.EndUtc(CreatedBeforeDate.Value.DateTime) : null,
                Mode = SearchMode
            };

            // SQLite reads on the thread that asks, so the whole look-up leaves the UI thread
            var (displayResults, latencyMs) = await Task.Run(
                () => FindAsync(searchQuery, cts.Token), cts.Token);

            if (generation != Volatile.Read(ref _searchGeneration))
            {
                return; // superseded while the results were being prepared
            }

            SearchLatencyMs = latencyMs;

            // Update observable collection, in the sort order the user picked
            Results.Clear();
            foreach (var item in ApplySort(displayResults))
                Results.Add(item);

            TotalResults = Results.Count;
            HasResults = Results.Count > 0;
            ShowNoResults = Results.Count == 0;

            StatusMessage = _localization.GetString("Search_FoundResults", Results.Count, FormatHelper.FormatDuration(SearchLatencyMs));

            // Save to history
            AddToHistory(query, Results.Count);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Superseded by a newer search, which owns the page state now.
        }
        catch (Exception ex)
        {
            if (generation == Volatile.Read(ref _searchGeneration))
            {
                _logger.Error(ex, "{SearchMode} search failed for query: {Query}", SearchMode, query);
                StatusMessage = SearchMode == SearchMode.Keyword
                    ? _localization.GetString("Search_SearchFailed")
                    : _localization.GetString("Search_SearchFailedModel");
            }
        }
        finally
        {
            if (generation == Volatile.Read(ref _searchGeneration))
            {
                IsSearching = false;
            }

            Interlocked.CompareExchange(ref _searchCts, null, cts);
            cts.Dispose();
        }
    }

    /// <summary>Runs the search and names the collections of each document it found.</summary>
    private async Task<(List<SearchResultItem> Items, double LatencyMs)> FindAsync(SearchQuery query, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var rawResults = await _hybridSearchOrchestrator.SearchAsync(query, ct).ConfigureAwait(false);
        stopwatch.Stop();

        var items = new List<SearchResultItem>();
        foreach (var r in rawResults)
        {
            ct.ThrowIfCancellationRequested();

            // Prefer the stored type: connector items (calendar events, email) carry a
            // display name rather than a file name with an extension.
            var fileType = !string.IsNullOrWhiteSpace(r.FileType)
                ? r.FileType.Trim().ToLowerInvariant()
                : ExtractFileType(r.FileName);

            items.Add(new SearchResultItem
            {
                DocumentId = r.DocumentId,
                FileName = r.FileName,
                FilePath = r.FilePath,
                FileType = fileType,
                Excerpt = !string.IsNullOrEmpty(r.Excerpt) ? r.Excerpt : Excerpt.Cut(Excerpt.OnOneLine(r.MatchedText), 300),
                RelevancePercent = r.RelevancePercent,
                PageNumber = r.PageNumber,
                CollectionNames = await CollectionNamesOfAsync(r.DocumentId).ConfigureAwait(false)
            });
        }

        return (items, stopwatch.Elapsed.TotalMilliseconds);
    }

    /// <summary>The collections a document is in; none when they cannot be read, the result still counts.</summary>
    private async Task<List<string>> CollectionNamesOfAsync(long documentId)
    {
        try
        {
            var document = await _documentService.GetDocumentAsync(documentId).ConfigureAwait(false);
            return document?.DocumentCollections?
                .Where(link => link.Collection is not null)
                .Select(link => link.Collection.Name)
                .ToList() ?? [];
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not read the collections of document {DocumentId}", documentId);
            return [];
        }
    }

    private static void CancelQuietly(CancellationTokenSource? cts)
    {
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // That search already finished and released its token source.
        }
    }

    /// <summary>
    /// Clears the current query text and all results, and stops a search that is still running so
    /// that its results do not arrive on the cleared page.
    /// </summary>
    [RelayCommand]
    private void ClearSearch()
    {
        Interlocked.Increment(ref _searchGeneration);
        CancelQuietly(_searchCts);
        IsSearching = false;

        QueryText = string.Empty;
        Results.Clear();
        HasResults = false;
        ShowNoResults = false;
        TotalResults = 0;
        SearchLatencyMs = 0;
        StatusMessage = string.Empty;
    }

    /// <summary>
    /// Fills QueryText with a history item and re-executes the search.
    /// </summary>
    [RelayCommand]
    private async Task SelectHistoryItem(string queryText)
    {
        if (string.IsNullOrWhiteSpace(queryText))
            return;

        QueryText = queryText;
        await SearchAsync();
    }

    /// <summary>
    /// Clears all search history entries.
    /// </summary>
    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        try
        {
            await _searchService.ClearSearchHistoryAsync();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to clear search history from database");
            StatusMessage = _localization.GetString("Search_HistoryNotCleared");
            return;
        }

        _historyStore.Clear();
        SearchHistory.Clear();
    }

    /// <summary>
    /// Sets the active file-type filter and re-executes the search
    /// if a query is present.
    /// </summary>
    [RelayCommand]
    private async Task FilterByFileType(string? fileType)
    {
        SelectedFileTypeFilter = fileType;
        await SearchAgainAsync();
    }

    /// <summary>Lifts every filter, the ones behind Advanced included, and searches again.</summary>
    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        SelectedFileTypeFilter = null;
        SelectedCollectionId = null;
        ClearAdvancedFilters();
        await SearchAgainAsync();
    }

    partial void OnSelectedCollectionIdChanged(long? value) =>
        OnPropertyChanged(nameof(SelectedCollectionOption));

    /// <summary>Repeats the search after a filter changed; without a question there is nothing to do.</summary>
    private Task SearchAgainAsync() =>
        string.IsNullOrWhiteSpace(QueryText) ? Task.CompletedTask : SearchAsync();

    // -- Saved filter commands --

    /// <summary>Saves the question with the mode, every filter and the order it is asked in.</summary>
    [RelayCommand]
    private async Task SaveCurrentFilterAsync()
    {
        var query = QueryText?.Trim();
        if (string.IsNullOrWhiteSpace(query))
            return;

        try
        {
            await _searchService.SaveSearchHistoryAsync(new SearchHistoryEntry
            {
                QueryText = query,
                ResultCount = TotalResults,
                IsSaved = true,
                SearchType = SearchTypeName(SearchMode),
                CollectionId = SelectedCollectionId,
                FileType = SelectedFileTypeFilter,
                MinScore = MinScoreFilter,
                MaxResults = TopKFilter,
                DateAfter = CreatedAfterDate?.DateTime,
                DateBefore = CreatedBeforeDate?.DateTime,
                SortOrder = SelectedSortIndex switch
                {
                    1 => "newest",
                    2 => "oldest",
                    3 => "name",
                    _ => "relevance"
                }
            });

            await LoadSavedFiltersAsync();
            StatusMessage = _localization.GetString("Search_FilterSaved");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to save current filter");
            StatusMessage = _localization.GetString("Search_FilterSaveFailed");
        }
    }

    /// <summary>Deletes a saved search.</summary>
    [RelayCommand]
    private async Task RemoveSavedFilterAsync(long filterId)
    {
        try
        {
            await _searchService.DeleteSavedFilterAsync(filterId);
            await LoadSavedFiltersAsync();
            StatusMessage = _localization.GetString("Search_FilterRemoved");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to remove saved filter {Id}", filterId);
            StatusMessage = _localization.GetString("Search_FilterRemoveFailed");
        }
    }

    /// <summary>Puts everything a saved search was asked with back on the page and asks it again.</summary>
    [RelayCommand]
    private async Task ApplySavedFilterAsync(SavedFilterItem? filter)
    {
        if (filter is null)
            return;

        QueryText = filter.QueryText;
        SearchMode = filter.Mode;
        SelectedFileTypeFilter = filter.FileType;

        // A collection deleted since then can hold nothing; the drop-down then shows that every one is searched
        SelectedCollectionId = CollectionOptions.Any(option => option.Value == filter.CollectionId)
            ? filter.CollectionId
            : null;

        MinScoreFilter = filter.MinScore ?? DefaultMinScore;
        TopKFilter = filter.MaxResults ?? DefaultMaxResults;
        CreatedAfterDate = filter.DateAfter is { } after ? new DateTimeOffset(after) : null;
        CreatedBeforeDate = filter.DateBefore is { } before ? new DateTimeOffset(before) : null;

        SelectedSortIndex = filter.SortOrder?.ToLowerInvariant() switch
        {
            "newest" => 1,
            "oldest" => 2,
            "name" => 3,
            _ => 0 // "relevance" or null
        };

        // The finer settings are out of sight behind the Advanced key; show the ones that came back
        if (AdvancedFilterCount > 0)
        {
            IsAdvancedFiltersOpen = true;
        }

        await SearchAsync();
    }

    // -- Advanced filter commands --

    [RelayCommand]
    private void ToggleAdvancedFilters()
    {
        IsAdvancedFiltersOpen = !IsAdvancedFiltersOpen;
    }

    [RelayCommand]
    private void ClearAdvancedFilters()
    {
        MinScoreFilter = DefaultMinScore;
        TopKFilter = DefaultMaxResults;
        CreatedAfterDate = null;
        CreatedBeforeDate = null;
    }

    // -- Sort --

    partial void OnSelectedSortIndexChanged(int value)
    {
        SortResults();
    }

    private void SortResults()
    {
        if (Results.Count == 0) return;

        var sorted = ApplySort(Results);

        Results.Clear();
        foreach (var item in sorted)
            Results.Add(item);
    }

    /// <summary>
    /// Orders results by the selected sort option. Used both when new results arrive and
    /// when the user changes the sort, so a fresh search honors the current choice.
    /// </summary>
    private List<SearchResultItem> ApplySort(IEnumerable<SearchResultItem> items) => SelectedSortIndex switch
    {
        1 => items.OrderByDescending(r => r.DocumentId).ToList(),
        2 => items.OrderBy(r => r.DocumentId).ToList(),
        3 => items.OrderBy(r => r.FileName).ToList(),
        _ => items.OrderByDescending(r => r.RelevancePercent).ToList(),
    };

    // -- Document actions --

    /// <summary>Shows a result's file in its folder, or says that it is gone.</summary>
    [RelayCommand]
    private void ShowInFolder(string? filePath)
    {
        if (!FileExplorer.Show(filePath))
        {
            StatusMessage = _localization.GetString("OriginalFileMissing");
        }
    }

    [RelayCommand]
    private void LaunchResultIntoWorkflow(SearchResultItem? result)
    {
        if (result is null)
        {
            return;
        }

        // The input lands in the workflow page's input box, so its labels are in the UI language.
        var lines = new List<string>
        {
            _localization.GetString("Search_WorkflowInputSource")
        };

        if (!string.IsNullOrWhiteSpace(QueryText))
        {
            lines.Add(_localization.GetString("Search_WorkflowInputQuery", QueryText.Trim()));
        }

        lines.Add(_localization.GetString("Search_WorkflowInputDocument", result.FileName));
        lines.Add(_localization.GetString("Search_WorkflowInputRelevance", result.RelevancePercent));

        if (result.PageNumber.HasValue)
        {
            lines.Add(_localization.GetString("Search_WorkflowInputPage", result.PageNumber.Value));
        }

        var excerptHeading = _localization.GetString("Search_WorkflowInputExcerpt");
        lines.Add(string.Empty);
        lines.Add(excerptHeading);
        lines.Add(new string('-', excerptHeading.Length));
        lines.Add(string.IsNullOrWhiteSpace(result.Excerpt)
            ? _localization.GetString("Search_WorkflowInputNoExcerpt")
            : result.Excerpt.Trim());

        _workflowLaunchService.StageRequest(new WorkflowLaunchRequest
        {
            InputText = string.Join(Environment.NewLine, lines),
            SourceLabel = _localization.GetString("Search_WorkflowSourceLabel", result.FileName),
            RecommendedWorkflowName = "Research Brief"
        });

        NavigateRequested?.Invoke("Workflows");
    }

    // -- Private helpers --

    /// <summary>
    /// The name stored with history entries and saved filters, which
    /// <see cref="ToSearchMode"/> maps back to a <see cref="SearchMode"/>.
    /// </summary>
    private static string SearchTypeName(SearchMode mode) => mode switch
    {
        SearchMode.Keyword => "keyword",
        SearchMode.Hybrid => "hybrid",
        _ => "semantic"
    };

    /// <summary>The <see cref="SearchMode"/> a stored search type name stands for.</summary>
    private static SearchMode ToSearchMode(string? searchType) => searchType?.ToLowerInvariant() switch
    {
        "keyword" => SearchMode.Keyword,
        "hybrid" => SearchMode.Hybrid,
        _ => SearchMode.Semantic
    };

    /// <summary>The mode's name as a saved filter's row shows it.</summary>
    private string SearchModeLabel(SearchMode mode) => mode switch
    {
        SearchMode.Keyword => _localization.GetString("Search_SavedFilterModeKeyword"),
        SearchMode.Hybrid => _localization.GetString("Search_SavedFilterModeHybrid"),
        _ => _localization.GetString("Search_SavedFilterModeSemantic")
    };

    /// <summary>The word on the file type key a saved search lights; empty when it lights none.</summary>
    private string FileTypeName(string? fileType) => fileType switch
    {
        "pdf" => "PDF",
        "word" => "Word",
        "text" => _localization.GetString("FileTypeKeys_Text/Content"),
        "code" => _localization.GetString("FileTypeKeys_Code/Content"),
        "image" => _localization.GetString("FileTypeKeys_Images/Content"),
        "audio" => _localization.GetString("FileTypeKeys_Audio/Content"),
        "web" => _localization.GetString("FileTypeKeys_WebPages/Content"),
        "CalendarEvent" => _localization.GetString("FileTypeKeys_Calendar/Content"),
        "EmailMessage" => _localization.GetString("FileTypeKeys_Email/Content"),
        _ => string.Empty
    };

    private static string ExtractFileType(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return string.IsNullOrEmpty(ext) ? "unknown" : ext.TrimStart('.').ToLowerInvariant();
    }

    private void AddToHistory(string query, int resultCount)
    {
        var searchType = SearchTypeName(SearchMode);

        // Remove duplicate if exists
        _historyStore.RemoveAll(h =>
            h.QueryText.Equals(query, StringComparison.OrdinalIgnoreCase));

        _historyStore.Insert(0, new SearchHistoryItem
        {
            QueryText = query,
            ResultCount = resultCount,
            SearchedAgo = _localization.GetString("Search_HistoryJustNow")
        });

        // Keep only the most recent 20 entries
        while (_historyStore.Count > 20)
            _historyStore.RemoveAt(_historyStore.Count - 1);

        SyncHistoryToObservable();

        // Persist to database (fire-and-forget)
        _ = Task.Run(async () =>
        {
            try
            {
                await _searchService.SaveSearchHistoryAsync(new SearchHistoryEntry
                {
                    QueryText = query,
                    ResultCount = resultCount,
                    SearchType = searchType
                });
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to persist search history entry");
            }
        });
    }

    private void SyncHistoryToObservable()
    {
        SearchHistory.Clear();
        foreach (var item in _historyStore)
            SearchHistory.Add(item);
    }

    private async Task LoadSavedFiltersAsync()
    {
        try
        {
            var entries = await _searchService.GetSavedFiltersAsync();

            SavedFilters.Clear();
            foreach (var entry in entries)
            {
                var mode = ToSearchMode(entry.SearchType);
                SavedFilters.Add(new SavedFilterItem
                {
                    Id = entry.Id,
                    QueryText = entry.QueryText,
                    Mode = mode,
                    SearchType = SearchModeLabel(mode),
                    CollectionId = entry.CollectionId,
                    CollectionName = entry.CollectionId is { } collectionId
                        ? CollectionOptions.FirstOrDefault(option => option.Value == collectionId)?.Name ?? string.Empty
                        : string.Empty,
                    FileType = entry.FileType,
                    FileTypeName = FileTypeName(entry.FileType),
                    SavedAt = FormatHelper.TimeAgoWithMonths(entry.SearchedAt),
                    MinScore = entry.MinScore,
                    MaxResults = entry.MaxResults,
                    DateAfter = entry.DateAfter,
                    DateBefore = entry.DateBefore,
                    SortOrder = entry.SortOrder
                });
            }

            HasSavedFilters = SavedFilters.Count > 0;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to load saved filters");
        }
    }

    private async Task LoadCollectionFiltersAsync()
    {
        try
        {
            var collections = await _collectionService.GetAllCollectionsAsync();
            var options = CollectionPicker.List(_localization.GetString("Collections_All"), collections, withCounts: true);

            CollectionOptions.Clear();
            foreach (var option in options)
            {
                CollectionOptions.Add(option);
            }

            if (SelectedCollectionOption is null)
            {
                SelectedCollectionId = null;
            }

            OnPropertyChanged(nameof(SelectedCollectionOption));
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to load collection filters");
        }
    }
}

// -- Search result item: Display model for a single search result --

public partial class SearchResultItem : ObservableObject
{
    public long DocumentId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public string FileType { get; init; } = string.Empty;
    public string FileTypeLabel => FileTypeHelper.GetLabel(FileType);
    public string Excerpt { get; init; } = string.Empty;
    public int RelevancePercent { get; init; }
    public int? PageNumber { get; init; }
    public List<string> CollectionNames { get; init; } = new();
}

// -- Search history item: Display model for a recent search entry --

public class SearchHistoryItem
{
    public string QueryText { get; init; } = string.Empty;
    public int ResultCount { get; init; }
    public string SearchedAgo { get; init; } = string.Empty;

    /// <summary>What a screen reader says for this row.</summary>
    public override string ToString() => QueryText;
}

// -- Saved filter item: Display model for a bookmarked search filter --

public class SavedFilterItem
{
    public long Id { get; init; }
    public string QueryText { get; init; } = string.Empty;

    /// <summary>The search mode the filter restores.</summary>
    public SearchMode Mode { get; init; } = SearchMode.Semantic;

    /// <summary>The name of <see cref="Mode"/> shown in the filter's row, in the UI language.</summary>
    public string SearchType { get; init; } = string.Empty;

    public string SavedAt { get; init; } = string.Empty;

    /// <summary>The collection the search is narrowed to, and its name; null and empty for all of them.</summary>
    public long? CollectionId { get; init; }
    public string CollectionName { get; init; } = string.Empty;

    /// <summary>The kind of document the search is narrowed to, and the word on its key.</summary>
    public string? FileType { get; init; }
    public string FileTypeName { get; init; } = string.Empty;

    // -- Advanced filter settings ---------------------------------
    public double? MinScore { get; init; }
    public int? MaxResults { get; init; }
    public DateTime? DateAfter { get; init; }
    public DateTime? DateBefore { get; init; }
    public string? SortOrder { get; init; }
}
