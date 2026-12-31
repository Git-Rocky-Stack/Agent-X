using System.Collections.ObjectModel;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Annotations;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Indexing;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Tagging;
using AgentX.Core.Services.TemporalIdentity;
using AgentX.Core.Services.TemporalIdentity.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

// Knowledge vault view model
//
// Comprehensive ViewModel for the document management experience.
// Handles document import, filtering, indexing status, and file management.
//
// Accepts IDocumentService and IIndexingService via DI and calls real
// services with graceful error handling.

public partial class KnowledgeVaultViewModel : ObservableObject, IDisposable
{
    // -- Services ----------------------------------------------
    private readonly IDocumentService _documentService;
    private readonly IIndexingService _indexingService;
    private readonly IAiService _aiService;
    private readonly IAutoTagService _autoTagService;
    private readonly ICollectionService _collectionService;
    private readonly ILocalizationService _localization;
    private readonly ISyncService _sync;
    private readonly IWorkflowLaunchService _workflowLaunchService;
    private readonly IOperationsDrillInService _operationsDrillInService;
    private bool _suppressFilterRefresh;

    // Times how long a document stays open in the preview, for Temporal Identity.
    private readonly EngagementTracker _documentEngagement;

    /// <summary>The clock the engagement timing reads; tests replace it.</summary>
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    // The indexing service raises its events on its background thread, while the rows are
    // bound to the view: updates are posted to the context the view model was created on
    // (the UI thread, since the page builds it).
    private readonly SynchronizationContext? _uiContext;
    private volatile bool _disposed;

    // True while the vault page is on screen, so a preview left open behind another page
    // does not keep counting as read.
    private bool _isPreviewShown;

    // How much of a document's opening the model reads to name it.
    private const int TitleSourceLength = 1500;

    // Every document the filters let through, in their order. Documents shows those of them that
    // match the search box, so typing in it reads nothing from the database.
    private List<DocumentDisplayItem> _rows = new();

    // Whether the rows came from a load that succeeded.
    private bool _documentsWereRead;

    // Monotonic load token. Every document reload claims the next value; only the most
    // recent load is allowed to mutate the UI-bound Documents collection, so overlapping
    // reloads (e.g. a filter change landing while initialization is still in flight)
    // can neither tear the collection nor overwrite newer, correct state.
    private int _documentLoadGeneration;

    // -- Page State ---------------------------------------------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstLoad))]
    [NotifyPropertyChangedFor(nameof(IsVaultEmpty))]
    [NotifyPropertyChangedFor(nameof(HasNoMatches))]
    private bool _isLoading;

    [ObservableProperty] private bool _isImporting;

    [ObservableProperty] private int _importProgress;

    /// <summary>How far a running import is; how it went is the <see cref="Outcome"/>.</summary>
    [ObservableProperty] private string _importStatus = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVaultEmpty))]
    [NotifyPropertyChangedFor(nameof(HasNoMatches))]
    private long _totalDocuments;

    [ObservableProperty] private string _totalStorageFormatted = "0 B";
    [ObservableProperty] private int _indexingQueueLength;
    [ObservableProperty] private bool _isIndexing;

    /// <summary>How the last thing done on this page went, when there is something to say about it.</summary>
    [ObservableProperty] private Outcome? _outcome;

    [ObservableProperty] private string _focusedDocumentVisibilityHint = string.Empty;

    // -- Filters ----------------------------------------------
    [ObservableProperty] private string? _fileTypeFilter;
    [ObservableProperty] private string? _statusFilter;
    [ObservableProperty] private string? _tagFilter;
    [ObservableProperty] private string _searchQuery = string.Empty;

    // -- Advanced Filters -------------------------------------
    [ObservableProperty] private bool _isAdvancedFiltersOpen;
    [ObservableProperty] private long? _collectionFilter;
    [ObservableProperty] private DateTime? _dateAfterFilter;
    [ObservableProperty] private DateTime? _dateBeforeFilter;
    [ObservableProperty] private string _sortBy = "date";

    // -- Multi-Select (Feature 8) -----------------------------
    [ObservableProperty] private bool _isMultiSelectMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(SelectedCountText))]
    [NotifyCanExecuteChangedFor(nameof(BulkDeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(BulkReindexCommand))]
    private int _selectedCount;

    // -- Duplicate Detection (Feature 14) ------------------------
    [ObservableProperty] private bool _showDuplicateWarning;
    [ObservableProperty] private string _duplicateWarningMessage = string.Empty;

    /// <summary>Which dropped or picked file matches which document, one line each.</summary>
    [ObservableProperty] private IReadOnlyList<string> _duplicateMatches = Array.Empty<string>();

    // The files the open question is about, each with its line in DuplicateMatches, and the clean
    // files that came with them: neither is imported before the user answers.
    private readonly List<(string Path, string Match)> _duplicatesInQuestion = new();
    private readonly List<string> _filesWaiting = new();

    // -- Selected Document Preview -----------------------------
    [ObservableProperty] private DocumentDisplayItem? _selectedDocument;
    [ObservableProperty] private bool _isPreviewOpen;

    // -- Collections ------------------------------------------
    public ObservableCollection<DocumentDisplayItem> Documents { get; } = new();
    public ObservableCollection<long> SelectedDocumentIds { get; } = new();

    // -- Drop-down filters ------------------------------------

    /// <summary>The tags to filter by, after the entry that shows every document.</summary>
    public ObservableCollection<FilterOption<string>> TagOptions { get; } = new();

    /// <summary>The collections to filter by, after the entry that shows every document.</summary>
    public ObservableCollection<FilterOption<long?>> CollectionOptions { get; }

    /// <summary>
    /// The entry <see cref="TagFilter"/> stands on. A drop-down sets null while its entries are
    /// being replaced, which is no choice of the user's and leaves the filter alone.
    /// </summary>
    public FilterOption<string>? SelectedTagOption
    {
        get => TagOptions.FirstOrDefault(option => option.Value == TagFilter);
        set
        {
            if (value is not null)
            {
                TagFilter = value.Value;
            }
        }
    }

    /// <summary>The entry <see cref="CollectionFilter"/> stands on; null is ignored, as above.</summary>
    public FilterOption<long?>? SelectedCollectionOption
    {
        get => CollectionOptions.FirstOrDefault(option => option.Value == CollectionFilter);
        set
        {
            if (value is not null)
            {
                CollectionFilter = value.Value;
            }
        }
    }

    // -- Computed Properties ----------------------------------
    public bool HasDocuments => Documents.Count > 0;

    /// <summary>True while the vault is read and there is no list to look at yet.</summary>
    public bool IsFirstLoad => IsLoading && Documents.Count == 0;

    public bool HasSelection => SelectedCount > 0;
    public string SelectedCountText => _localization.GetString("Vault_SelectedCount", SelectedCount);

    /// <summary>
    /// True once the vault has been read and holds nothing. A vault that could not be read, or
    /// whose filters hide everything, is not an empty one.
    /// </summary>
    public bool IsVaultEmpty => !IsLoading && _documentsWereRead && Documents.Count == 0 && TotalDocuments == 0;

    /// <summary>True when the vault holds documents and the filters show none of them.</summary>
    public bool HasNoMatches => !IsLoading && _documentsWereRead && Documents.Count == 0 && TotalDocuments > 0;

    /// <summary>True when something hides documents. The order of the list hides none.</summary>
    public bool HasActiveFilters =>
        FileTypeFilter is not null
        || StatusFilter is not null
        || AdvancedFilterCount > 0
        || !string.IsNullOrEmpty(SearchQuery);

    /// <summary>
    /// The name of the key in front of the tag, collection and date filters. It counts the ones that
    /// are set, so they are not forgotten while they are out of sight.
    /// </summary>
    public string AdvancedLabel => AdvancedFilters.Label(_localization, AdvancedFilterCount);

    private int AdvancedFilterCount => AdvancedFilters.Count(
        TagFilter is not null, CollectionFilter is not null, DateAfterFilter is not null, DateBeforeFilter is not null);

    public bool HasSelectedDocument => SelectedDocument is not null;
    public NavigateHandler? NavigateRequested { get; set; }

    /// <summary>
    /// Asks the operator to confirm a deletion before anything is removed; the page supplies a
    /// dialog. Deleting cannot be undone, so without an answer of true (or without a handler)
    /// nothing is deleted.
    /// </summary>
    public Func<DocumentDeletionRequest, Task<bool>>? ConfirmDeleteAsync { get; set; }

    /// <summary>The previewed document's passages and annotations.</summary>
    public DocumentNotesViewModel Notes { get; }

    public KnowledgeVaultViewModel(
        IDocumentService documentService,
        IIndexingService indexingService,
        IAiService aiService,
        IAutoTagService autoTagService,
        ICollectionService collectionService,
        ILocalizationService localization,
        IWorkflowLaunchService workflowLaunchService,
        IOperationsDrillInService operationsDrillInService,
        ITemporalIdentityService temporalIdentity,
        IAnnotationService annotationService,
        ISyncService sync)
    {
        _documentService = documentService;
        _indexingService = indexingService;
        _aiService = aiService;
        _autoTagService = autoTagService;
        _collectionService = collectionService;
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        CollectionOptions = new(CollectionPicker.List(_localization.GetString("Collections_All"), []));
        _workflowLaunchService = workflowLaunchService;
        _operationsDrillInService = operationsDrillInService;
        _sync = sync;
        _documentEngagement = new EngagementTracker(temporalIdentity, EngagementTargetType.Document, () => UtcNow());
        Notes = new DocumentNotesViewModel(annotationService, localization, sync);

        // Rows showed the status they were loaded with until the next refresh, so a document
        // imported as "pending" never turned "Indexed" (or "Failed") on screen.
        _uiContext = SynchronizationContext.Current;
        _indexingService.DocumentIndexed += OnDocumentIndexed;
        _indexingService.DocumentIndexingFailed += OnDocumentIndexingFailed;

        Log.Debug("KnowledgeVaultViewModel created with services");
    }

    // -- Initialization --

    public async Task InitializeAsync()
    {
        Log.Information("KnowledgeVaultViewModel initializing...");

        try
        {
            IsLoading = true;
            Outcome = null;

            await LoadDocumentsAsync();
            await Task.WhenAll(
                LoadStatsAsync(),
                CheckIndexingStatusAsync(),
                LoadTagsAsync(),
                LoadCollectionsAsync());
            await ApplyPendingOperationsDocumentRequestAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize KnowledgeVaultViewModel");
            Outcome = Outcome.Failed(_localization.GetString("Vault_LoadFailed"));
        }
        finally
        {
            IsLoading = false;
        }

        Log.Information("KnowledgeVaultViewModel initialized");
    }

    private async Task LoadDocumentsAsync()
    {
        // Claim this load's place in line. The rows only change below if this is still the
        // newest load by the time its data has been read.
        var generation = Interlocked.Increment(ref _documentLoadGeneration);

        IReadOnlyList<DocumentEntity> documents;
        IReadOnlyDictionary<long, IReadOnlyList<TagEntity>> tags;
        try
        {
            // The pickers yield local calendar days while ImportedAt is stored in UTC; the
            // "before" day is inclusive, so the bound is the end of that day.
            var (fileType, status, tag, collection, sortBy) =
                (FileTypeFilter, StatusFilter, TagFilter, CollectionFilter, SortBy);
            DateTime? importedAfter = DateAfterFilter is { } after ? LocalDayRange.StartUtc(after) : null;
            DateTime? importedBefore = DateBeforeFilter is { } before ? LocalDayRange.EndUtc(before) : null;

            // SQLite reads on the thread that asks, so the look-up leaves the UI thread.
            (documents, tags) = await Task.Run(async () =>
            {
                var found = await _documentService.GetAllDocumentsAsync(
                    fileTypeFilter: fileType,
                    statusFilter: status,
                    tagFilter: tag,
                    collectionId: collection,
                    importedAfter: importedAfter,
                    importedBefore: importedBefore,
                    sortBy: sortBy);
                return (found, await ReadTagsAsync(found));
            });
        }
        catch (Exception ex)
        {
            // A load that failed says nothing about the vault: the rows on screen stay, and the
            // page does not pretend that there are no documents.
            Log.Error(ex, "Failed to load documents from service");
            if (generation == Volatile.Read(ref _documentLoadGeneration))
            {
                Outcome = Outcome.Failed(_localization.GetString("Vault_LoadFailed"));
            }

            return;
        }

        // A newer reload started while this one was reading: its rows are the right ones. This is
        // what keeps a filter change from clobbering an initialization or drill-in in flight.
        if (generation != Volatile.Read(ref _documentLoadGeneration))
        {
            return;
        }

        // A document that is on the page already keeps its row, and the open one its preview.
        var known = _rows.ToDictionary(row => row.Id);
        if (SelectedDocument is { } open)
        {
            known[open.Id] = open;
        }

        var rows = new List<DocumentDisplayItem>(documents.Count);
        foreach (var document in documents)
        {
            var row = known.GetValueOrDefault(document.Id)
                ?? new DocumentDisplayItem { Localization = _localization, Id = document.Id };
            row.Show(document);
            row.Tags = tags.TryGetValue(document.Id, out var documentTags)
                ? documentTags.Select(tag => tag.Name).ToList()
                : [];
            rows.Add(row);
        }

        _rows = rows;
        _documentsWereRead = true;
        ShowMatches();
    }

    /// <summary>The tags of <paramref name="documents"/> in one read. Without them the list still stands.</summary>
    private async Task<IReadOnlyDictionary<long, IReadOnlyList<TagEntity>>> ReadTagsAsync(
        IReadOnlyList<DocumentEntity> documents)
    {
        if (documents.Count > 0)
        {
            try
            {
                return await _autoTagService.GetTagsForDocumentsAsync(documents.Select(document => document.Id).ToArray());
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to read the tags of the listed documents");
            }
        }

        return new Dictionary<long, IReadOnlyList<TagEntity>>();
    }

    /// <summary>
    /// Shows the rows that match the search box. The list is left alone when they are the ones it
    /// shows already, so reading the vault again moves nothing.
    /// </summary>
    private void ShowMatches()
    {
        var matches = _rows.Where(row => MatchesSearch(row.FileName, row.Tags, SearchQuery)).ToList();
        if (!Documents.SequenceEqual(matches))
        {
            Documents.Clear();
            foreach (var row in matches)
            {
                Documents.Add(row);
            }
        }

        SyncSelectionWithDocuments();
        NotifyDocumentsChanged();
    }

    /// <summary>The row of a document, also of one the search box hides at the moment.</summary>
    private DocumentDisplayItem? FindRow(long id) => _rows.Find(row => row.Id == id);

    private void NotifyDocumentsChanged()
    {
        OnPropertyChanged(nameof(HasDocuments));
        OnPropertyChanged(nameof(IsFirstLoad));
        OnPropertyChanged(nameof(IsVaultEmpty));
        OnPropertyChanged(nameof(HasNoMatches));
    }

    /// <summary>
    /// Whether a document matches the vault's search box: the query occurs in its file name or
    /// in one of its tag names, ignoring case. The box does not look inside documents; Semantic
    /// Search and Ask Your Files search their content.
    /// </summary>
    internal static bool MatchesSearch(string fileName, IEnumerable<string> tags, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        var term = query.Trim();
        return fileName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || tags.Any(tag => tag.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Keeps the multi-select state in step with the rows on screen. Selections whose rows are no
    /// longer shown are dropped: a bulk action must only touch rows the user can see checked.
    /// </summary>
    private void SyncSelectionWithDocuments()
    {
        var visibleIds = new HashSet<long>(Documents.Select(document => document.Id));
        for (var i = SelectedDocumentIds.Count - 1; i >= 0; i--)
        {
            if (!visibleIds.Contains(SelectedDocumentIds[i]))
            {
                SelectedDocumentIds.RemoveAt(i);
            }
        }

        foreach (var row in _rows)
        {
            row.IsSelected = SelectedDocumentIds.Contains(row.Id);
        }

        SelectedCount = SelectedDocumentIds.Count;
    }

    private async Task LoadStatsAsync()
    {
        try
        {
            var (count, storageBytes) = await Task.Run(async () =>
                (await _documentService.GetTotalDocumentCountAsync(), await _documentService.GetTotalStorageBytesAsync()));
            TotalDocuments = count;
            TotalStorageFormatted = FormatHelper.FormatBytes(storageBytes);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load vault stats");
        }
    }

    private async Task CheckIndexingStatusAsync()
    {
        try
        {
            IndexingQueueLength = await _indexingService.GetQueueLengthAsync();
            IsIndexing = _indexingService.IsProcessing;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to check indexing status");
            IndexingQueueLength = 0;
            IsIndexing = false;
        }
    }

    private async Task LoadTagsAsync()
    {
        try
        {
            var tags = await Task.Run(() => _autoTagService.GetAllTagsAsync());

            TagOptions.Clear();
            TagOptions.Add(new FilterOption<string>(null, _localization.GetString("Vault_AllTags")));
            foreach (var tag in tags)
            {
                TagOptions.Add(new FilterOption<string>(tag.Name, tag.Name));
            }

            // A tag that was deleted meanwhile would keep hiding documents, with nothing on the
            // page to show why.
            if (SelectedTagOption is null)
            {
                TagFilter = null;
            }

            OnPropertyChanged(nameof(SelectedTagOption));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load tags");
        }
    }

    private async Task LoadCollectionsAsync()
    {
        try
        {
            var collections = await Task.Run(() => _collectionService.GetAllCollectionsAsync());
            var options = CollectionPicker.List(_localization.GetString("Collections_All"), collections, withCounts: true);

            CollectionOptions.Clear();
            foreach (var option in options)
            {
                CollectionOptions.Add(option);
            }

            if (SelectedCollectionOption is null)
            {
                CollectionFilter = null;
            }

            OnPropertyChanged(nameof(SelectedCollectionOption));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load collections");
        }
    }

    // --- Live indexing updates ---

    private void OnDocumentIndexed(object? sender, long documentId) =>
        PostToUi(() => _ = RefreshDocumentAfterIndexingAsync(documentId, failure: null));

    private void OnDocumentIndexingFailed(object? sender, DocumentIndexingFailedEventArgs e) =>
        PostToUi(() => _ = RefreshDocumentAfterIndexingAsync(e.DocumentId, e.Error));

    /// <summary>
    /// Runs <paramref name="action"/> on the context the view model was created on: inline
    /// when already there (or when there is none), posted otherwise.
    /// </summary>
    private void PostToUi(Action action)
    {
        if (_disposed)
        {
            return;
        }

        if (_uiContext is null || ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            action();
            return;
        }

        _uiContext.Post(_ => action(), null);
    }

    /// <summary>
    /// Brings the row of a document the indexing pipeline has just finished, or failed, up to
    /// date with the stored document (status, error, chunk count), and refreshes the queue
    /// indicators. Documents that are not on screen only refresh the indicators.
    /// </summary>
    private async Task RefreshDocumentAfterIndexingAsync(long documentId, string? failure)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var item = FindRow(documentId);
            if (item is not null)
            {
                DocumentEntity? entity = null;
                try
                {
                    entity = await _documentService.GetDocumentAsync(documentId);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to reload document {DocumentId} after indexing", documentId);
                }

                if (_disposed)
                {
                    return;
                }

                if (entity is not null)
                {
                    item.Show(entity);
                }
                else
                {
                    // Not readable now: show what the pipeline reported.
                    item.IndexingStatus = failure is null ? "completed" : "failed";
                    item.IndexingError = failure;
                }
            }

            await CheckIndexingStatusAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to refresh document {DocumentId} after indexing", documentId);
        }
    }

    // -- Property change hooks --

    partial void OnFileTypeFilterChanged(string? value) => OnFilterChanged();

    partial void OnStatusFilterChanged(string? value) => OnFilterChanged();

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        if (!_suppressFilterRefresh && _documentsWereRead)
        {
            ShowMatches();
        }
    }

    partial void OnTagFilterChanged(string? value)
    {
        OnPropertyChanged(nameof(SelectedTagOption));
        OnFilterChanged();
    }

    partial void OnCollectionFilterChanged(long? value)
    {
        OnPropertyChanged(nameof(SelectedCollectionOption));
        OnFilterChanged();
    }

    partial void OnDateAfterFilterChanged(DateTime? value) => OnFilterChanged();

    partial void OnDateBeforeFilterChanged(DateTime? value) => OnFilterChanged();

    partial void OnSortByChanged(string value) => OnFilterChanged();

    private void OnFilterChanged()
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(AdvancedLabel));
        if (!_suppressFilterRefresh)
        {
            // LoadDocumentsAsync reports its own failures, and the newest of overlapping loads wins.
            _ = LoadDocumentsAsync();
        }
    }

    partial void OnSelectedDocumentChanged(DocumentDisplayItem? oldValue, DocumentDisplayItem? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsOpen = false;
        }

        if (newValue is not null)
        {
            newValue.IsOpen = true;
        }
    }

    partial void OnSelectedDocumentChanged(DocumentDisplayItem? value)
    {
        // Moving off a document records the time it was open; the next one starts timing.
        if (_isPreviewShown)
        {
            _ = value is null
                ? _documentEngagement.CloseAsync()
                : _documentEngagement.OpenAsync(value.Id);
        }

        IsPreviewOpen = value is not null;
        OnPropertyChanged(nameof(HasSelectedDocument));

        // The preview's passage and annotations follow the previewed document. The load
        // handles its own failures.
        _ = Notes.ShowDocumentAsync(value?.Id, value?.FileName);

        if (value is null)
        {
            ClearFocusedDocumentLanding();
            return;
        }

        if (!value.HasFocusedSourceLabel)
        {
            ClearFocusedDocumentLanding();
        }
    }

    // -- Commands --

    /// <summary>
    /// Imports a batch of files and reports what actually happened. The file picker lives in
    /// the code-behind because WinUI 3 pickers need a window handle; picked and dropped files
    /// reach this through the duplicate check in <see cref="ImportWithDedupAsync"/>.
    /// </summary>
    /// <param name="filePaths">Files to import.</param>
    /// <param name="allowDuplicates">
    /// True when the user chose "Import all anyway", so files matching an existing document
    /// are imported as separate documents instead of being skipped.
    /// </param>
    private async Task ImportBatchAsync(IReadOnlyList<string> filePaths, bool allowDuplicates)
    {
        if (filePaths.Count == 0) return;

        Log.Information("Importing {Count} file(s)", filePaths.Count);

        IsImporting = true;
        ImportProgress = 0;
        ImportStatus = _localization.GetString("Vault_ImportingFiles", filePaths.Count);
        Outcome = null;

        try
        {
            var progressReporter = new Progress<int>(completed =>
            {
                ImportProgress = (int)((double)completed / filePaths.Count * 100);
                ImportStatus = _localization.GetString("Vault_ImportingFileProgress", completed, filePaths.Count);
            });

            var report = await _documentService.ImportFilesWithReportAsync(
                filePaths, allowDuplicates: allowDuplicates, progress: progressReporter);

            Outcome = DescribeImport(_localization, report);
            Log.Information(
                "Import completed: {Imported}/{Total} imported, {ExtractionFailed} unreadable, {Duplicates} duplicates skipped, {Failed} failed",
                report.Imported.Count, filePaths.Count, report.ExtractionFailedCount, report.Duplicates.Count, report.Failed.Count);

            // Refresh the document list
            await LoadDocumentsAsync();
            await LoadStatsAsync();
            await CheckIndexingStatusAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to import files");
            Outcome = Outcome.Failed(_localization.GetString("Vault_ImportFilesFailed"));
        }
        finally
        {
            IsImporting = false;
        }
    }

    /// <summary>
    /// What an import did: the real counts of what was imported, was in the vault before, holds no
    /// readable text or was not imported, and the files that were not, by name.
    /// </summary>
    internal static Outcome DescribeImport(ILocalizationService localization, DocumentImportReport report) =>
        DocumentImportText.Describe(
            localization,
            done: report.Imported.Count > 0
                ? localization.GetString("Vault_ImportSucceeded", report.Imported.Count)
                : null,
            alreadyThere: report.Duplicates.Count > 0
                ? localization.GetString("Vault_AlreadyThereCount", report.Duplicates.Count)
                : null,
            withoutText: report.ExtractionFailedCount,
            notDone: localization.GetString("Vault_ImportNotImported", report.Failed.Count),
            problems: report.Failed.Select(failure => DocumentImportText.Problem(localization, failure)).ToList());

    /// <summary>
    /// Opens a folder picker and imports all supported files from the folder.
    /// The actual picker logic is handled in the code-behind.
    /// This command is invoked after the code-behind obtains the folder path.
    /// </summary>
    [RelayCommand]
    private async Task ImportFolderAsync(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;

        Log.Information("Importing folder: {FolderPath}", folderPath);

        IsImporting = true;
        ImportProgress = 0;
        ImportStatus = _localization.GetString("Vault_ScanningFolder");
        Outcome = null;

        List<string> filePaths;
        try
        {
            filePaths = await Task.Run(() => EnumerateSupportedFiles(folderPath));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to scan folder: {FolderPath}", folderPath);
            Outcome = Outcome.Failed(_localization.GetString("Vault_ImportFolderFailed"));
            IsImporting = false;
            return;
        }

        if (filePaths.Count == 0)
        {
            Outcome = Outcome.Failed(_localization.GetString("Vault_NoSupportedFilesInFolder"));
            IsImporting = false;
            return;
        }

        await ImportBatchAsync(filePaths, allowDuplicates: false);
    }

    /// <summary>
    /// The file types the Import Files picker offers: every extension a document processor reads,
    /// built in or from an active plugin, the same set folder imports use. Asked for each time the
    /// picker opens, because plugins are enabled and disabled while the app runs.
    /// </summary>
    public IReadOnlyList<string> GetImportFileTypes() =>
        ToPickerFileTypes(_documentService.GetSupportedExtensions());

    /// <summary>
    /// <paramref name="extensions"/> as a file picker accepts them: in lower case, each once and
    /// in alphabetical order, starting with a dot and made of letters, digits, '-', '_', '+' and
    /// inner dots (".tar.gz"). A plugin's "zzz" or "*.zzz" becomes ".zzz"; a blank entry, or one
    /// with a wildcard, a space or another character the picker rejects, is left out.
    /// </summary>
    public static IReadOnlyList<string> ToPickerFileTypes(IEnumerable<string?> extensions)
    {
        var fileTypes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var extension in extensions)
        {
            var fileType = extension?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(fileType))
            {
                continue;
            }

            if (fileType.StartsWith("*.", StringComparison.Ordinal))
            {
                fileType = fileType[1..];
            }

            if (!fileType.StartsWith('.'))
            {
                fileType = "." + fileType;
            }

            if (IsPickerFileType(fileType))
            {
                fileTypes.Add(fileType);
            }
        }

        return fileTypes.ToList();
    }

    private static bool IsPickerFileType(string fileType) =>
        fileType.Length > 1 &&
        !fileType.EndsWith('.') &&
        !fileType.Contains("..", StringComparison.Ordinal) &&
        fileType.Skip(1).All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '+' or '.');

    /// <summary>
    /// Supported files under <paramref name="folderPath"/>, including subfolders. Subfolders
    /// the user cannot read are skipped instead of aborting the whole scan.
    /// </summary>
    private List<string> EnumerateSupportedFiles(string folderPath)
    {
        var supportedExtensions = _documentService.GetSupportedExtensions();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };

        return Directory.EnumerateFiles(folderPath, "*", options)
            .Where(file => supportedExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
            .ToList();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Log.Debug("Refresh requested");
        await InitializeAsync();
    }

    private Task<string?> SyncNoteAsync(params long[] ids) =>
        SyncDeletionNote.ForAsync(_sync, _localization, DeletedKinds.Document, ids);

    [RelayCommand]
    private async Task DeleteDocumentAsync(long id)
    {
        Log.Information("Delete document requested: {DocumentId}", id);
        Outcome = null;

        var name = await GetDocumentNameAsync(id);
        if (name is null)
        {
            Log.Warning("Delete requested for document {DocumentId}, which was not found", id);
            return;
        }

        if (!await IsDeletionConfirmedAsync(new DocumentDeletionRequest(1, name, await SyncNoteAsync(id))))
        {
            Log.Information("Delete of document {DocumentId} was not confirmed", id);
            return;
        }

        try
        {
            await _documentService.DeleteDocumentAsync(id);
            ForgetDeletedDocuments([id]);

            _rows.RemoveAll(row => row.Id == id);
            ShowMatches();

            await LoadStatsAsync();
            Log.Information("Document deleted: {DocumentId}", id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete document: {DocumentId}", id);
            Outcome = Outcome.Failed(_localization.GetString("Vault_DeleteFailed"));
        }
    }

    [RelayCommand]
    private async Task ReindexDocumentAsync(long id)
    {
        Log.Information("Re-index document requested: {DocumentId}", id);
        Outcome = null;

        try
        {
            // Before the call: the document can be indexed before it returns
            var item = FindRow(id);
            if (item is not null)
            {
                item.IndexingStatus = "pending";
                item.IndexingError = null;
            }

            await _documentService.ReindexDocumentAsync(id);
            await CheckIndexingStatusAsync();

            Log.Information("Document queued for re-indexing: {DocumentId}", id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to re-index document: {DocumentId}", id);
            Outcome = Outcome.Failed(_localization.GetString("Vault_ReindexFailed"));
            await ReadIndexingStatesAgainAsync([id]);
        }
    }

    /// <summary>
    /// Shows what is stored for documents whose rows already said that they are being indexed,
    /// and then were not taken on.
    /// </summary>
    private async Task ReadIndexingStatesAgainAsync(IReadOnlyCollection<long> ids)
    {
        foreach (var item in _rows.Where(row => ids.Contains(row.Id)).ToList())
        {
            try
            {
                if (await _documentService.GetDocumentAsync(item.Id) is { } entity)
                {
                    item.Show(entity);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to read the state of document {DocumentId} again", item.Id);
            }
        }
    }

    /// <summary>
    /// Opens a document in the preview. The open document is <see cref="SelectedDocument"/> alone;
    /// the check marks for working on several at once are a different matter and stay as they are.
    /// </summary>
    [RelayCommand]
    private async Task SelectDocumentAsync(long id)
    {
        var item = FindRow(id);
        SelectedDocument = item;
        if (item is null)
        {
            return;
        }

        // What the row was read with may be old by now, its summary above all.
        try
        {
            if (await _documentService.GetDocumentAsync(id) is { } entity)
            {
                item.Show(entity);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to read document {DocumentId} again for the preview", id);
        }
    }

    [RelayCommand]
    private void ClosePreview()
    {
        // Closing the preview leaves the multi-select checkboxes as they are.
        SelectedDocument = null;
    }

    /// <summary>
    /// Asks the active model for a short title from the opening of the document's text and stores
    /// it. The row says so while it waits, and a title that could not be written is reported.
    /// </summary>
    [RelayCommand]
    private async Task GenerateTitleAsync(long id)
    {
        var item = FindRow(id);
        if (item is null || item.IsWritingTitle)
        {
            return;
        }

        Outcome = null;
        item.IsWritingTitle = true;
        try
        {
            var opening = await _documentService.GetDocumentPreviewTextAsync(id, TitleSourceLength);
            if (string.IsNullOrWhiteSpace(opening))
            {
                Outcome = Outcome.Failed(_localization.GetString("Vault_TitleNeedsText"));
                return;
            }

            var answer = await _aiService.ChatAsync(
                new List<ChatMessage>
                {
                    new() { Role = "user", Content = opening, Timestamp = DateTime.UtcNow }
                },
                systemPrompt: "Write a concise, descriptive title (5 to 10 words) for the following document, in the document's language. Return only the title, without quotes or explanation.",
                options: new ChatOptions { Temperature = 0.3, MaxTokens = 50 });

            var title = answer?.Trim().Trim('"', '\'', '*').Trim();
            if (string.IsNullOrWhiteSpace(title) || !await _documentService.SetExtractedTitleAsync(id, title))
            {
                Log.Warning("No title was stored for document {DocumentId}", id);
                Outcome = Outcome.Failed(_localization.GetString("Vault_TitleFailed"));
                return;
            }

            item.ExtractedTitle = title;
            Log.Information("Generated a title for document {DocumentId}", id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to generate a title for document {DocumentId}", id);
            Outcome = Outcome.Failed(_localization.GetString("Vault_TitleFailed"));
        }
        finally
        {
            item.IsWritingTitle = false;
        }
    }

    /// <summary>Shows a document's file in its folder, or says that it is gone.</summary>
    [RelayCommand]
    private void ShowInFolder(string? filePath)
    {
        Outcome = null;
        if (!FileExplorer.Show(filePath))
        {
            Outcome = Outcome.Failed(_localization.GetString("OriginalFileMissing"));
        }
    }

    [RelayCommand]
    private async Task LaunchDocumentInWorkflowAsync(long id)
    {
        Outcome = null;

        try
        {
            var document = await _documentService.GetDocumentAsync(id);
            if (document is null)
            {
                Outcome = Outcome.Failed(_localization.GetString("Vault_WorkflowDocumentMissing"));
                return;
            }

            var previewText = await _documentService.GetDocumentPreviewTextAsync(id);
            if (string.IsNullOrWhiteSpace(previewText) && string.IsNullOrWhiteSpace(document.Summary))
            {
                Outcome = Outcome.Failed(_localization.GetString("Vault_WorkflowNotEnoughText"));
                return;
            }

            _workflowLaunchService.StageRequest(BuildWorkflowLaunchRequest(document, previewText));
            NavigateRequested?.Invoke("Workflows");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to launch document {DocumentId} into workflow", id);
            Outcome = Outcome.Failed(_localization.GetString("Vault_WorkflowPrepareFailed"));
        }
    }

    [RelayCommand]
    private void FilterByType(string? type)
    {
        FileTypeFilter = type;
        Log.Debug("Filter by type: {Type}", type ?? "all");
    }

    [RelayCommand]
    private void FilterByStatus(string? status)
    {
        StatusFilter = status;
        Log.Debug("Filter by status: {Status}", status ?? "all");
    }

    [RelayCommand]
    private void ToggleAdvancedFilters() => IsAdvancedFiltersOpen = !IsAdvancedFiltersOpen;

    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        ResetFilters();
        await LoadDocumentsAsync();
        Log.Debug("Filters cleared");
    }

    // -- Multi-select & bulk operations --

    [RelayCommand]
    private void ToggleMultiSelect()
    {
        IsMultiSelectMode = !IsMultiSelectMode;
        if (!IsMultiSelectMode) ClearSelection();
        Log.Debug("Multi-select mode: {Mode}", IsMultiSelectMode);
    }

    [RelayCommand]
    private void ToggleDocumentSelection(long id)
    {
        var isSelected = !SelectedDocumentIds.Remove(id);
        if (isSelected)
        {
            SelectedDocumentIds.Add(id);
        }

        if (FindRow(id) is { } row)
        {
            row.IsSelected = isSelected;
        }

        SelectedCount = SelectedDocumentIds.Count;
    }

    [RelayCommand]
    private void SelectAllDocuments()
    {
        SelectedDocumentIds.Clear();
        foreach (var doc in Documents)
        {
            SelectedDocumentIds.Add(doc.Id);
            doc.IsSelected = true;
        }
        SelectedCount = SelectedDocumentIds.Count;
    }

    private void ClearSelection()
    {
        foreach (var doc in Documents) doc.IsSelected = false;
        SelectedDocumentIds.Clear();
        SelectedCount = 0;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task BulkDeleteAsync()
    {
        if (SelectedDocumentIds.Count == 0) return;
        var ids = SelectedDocumentIds.ToList();
        Outcome = null;

        // A single document is named in the confirmation; several are counted.
        var name = ids.Count == 1 ? await GetDocumentNameAsync(ids[0]) : null;
        if (!await IsDeletionConfirmedAsync(new DocumentDeletionRequest(ids.Count, name, await SyncNoteAsync([.. ids]))))
        {
            Log.Information("Bulk delete of {Count} documents was not confirmed", ids.Count);
            return;
        }

        Log.Information("Bulk delete: {Count} documents", ids.Count);

        try
        {
            var kept = await _documentService.BulkDeleteAsync(ids);
            ForgetDeletedDocuments(ids.Except(kept).ToList());
            if (kept.Count > 0)
            {
                Outcome = Outcome.Failed(_localization.GetString("Vault_BulkDeleteIncomplete", kept.Count));
            }

            await LoadDocumentsAsync();
            await LoadStatsAsync();
            ClearSelection();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Bulk delete failed");
            Outcome = Outcome.Failed(_localization.GetString("Vault_BulkDeleteFailed"));
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task BulkReindexAsync()
    {
        if (SelectedDocumentIds.Count == 0) return;
        var ids = SelectedDocumentIds.ToList();
        Log.Information("Bulk reindex: {Count} documents", ids.Count);
        Outcome = null;

        try
        {
            // Before the call: the first document can be done before the last one is queued
            foreach (var item in _rows.Where(row => ids.Contains(row.Id)))
            {
                item.IndexingStatus = "pending";
                item.IndexingError = null;
            }

            var notQueued = await _documentService.BulkReindexAsync(ids);
            if (notQueued.Count > 0)
            {
                Outcome = Outcome.Failed(_localization.GetString("Vault_BulkReindexIncomplete", notQueued.Count));
                await ReadIndexingStatesAgainAsync(notQueued);
            }

            await CheckIndexingStatusAsync();
            ClearSelection();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Bulk reindex failed");
            Outcome = Outcome.Failed(_localization.GetString("Vault_BulkReindexFailed"));
            await ReadIndexingStatesAgainAsync(ids);
        }
    }

    // -- Drag and drop support --

    /// <summary>
    /// Called by the code-behind when items are dropped onto the drop zone. Dropped folders
    /// are expanded to the supported files they contain, and everything dropped (files and
    /// folders together) is imported as one batch through the duplicate check.
    /// </summary>
    public async Task HandleDroppedItemsAsync(IReadOnlyList<string> filePaths, IReadOnlyList<string> folderPaths)
    {
        if (filePaths.Count == 0 && folderPaths.Count == 0) return;

        Log.Information("Items dropped: {FileCount} file(s), {FolderCount} folder(s)", filePaths.Count, folderPaths.Count);
        Outcome = null;

        var toImport = new List<string>(filePaths);
        var unreadableFolders = new List<string>();
        foreach (var folderPath in folderPaths)
        {
            try
            {
                toImport.AddRange(await Task.Run(() => EnumerateSupportedFiles(folderPath)));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to scan dropped folder: {FolderPath}", folderPath);
                unreadableFolders.Add(folderPath);
            }
        }

        var distinct = toImport.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (distinct.Count > 0)
        {
            await ImportWithDedupAsync(distinct);
        }

        foreach (var folderPath in unreadableFolders)
        {
            Outcome = DocumentImportText.WithProblem(
                Outcome, _localization.GetString("Vault_DroppedFolderUnreadable", folderPath));
        }

        if (distinct.Count == 0 && unreadableFolders.Count == 0)
        {
            Outcome = Outcome.Failed(_localization.GetString("Vault_NoSupportedFilesDropped"));
        }
    }

    // -- Duplicate detection --

    /// <summary>
    /// Imports files the vault does not hold yet. When it holds some of them, all of them wait
    /// for the user's answer: skip those, import everything, or nothing. Files picked while an
    /// earlier question is still open join it, so one answer covers every file that waits.
    /// </summary>
    [RelayCommand]
    private async Task ImportWithDedupAsync(IReadOnlyList<string>? filePaths)
    {
        if (filePaths is null || filePaths.Count == 0) return;

        Log.Information("Starting duplicate check for {Count} file(s)", filePaths.Count);

        var clean = new List<string>();
        var duplicates = new List<(string Path, string Match)>();

        foreach (var path in filePaths)
        {
            try
            {
                var result = await _documentService.CheckForDuplicateAsync(path);
                if (result.IsDuplicate)
                {
                    duplicates.Add((path, _localization.GetString(
                        "Vault_DuplicateMatch", Path.GetFileName(path), result.ExistingFileName ?? string.Empty)));
                }
                else
                {
                    clean.Add(path);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Duplicate check failed for {FilePath}, treating as non-duplicate", path);
                clean.Add(path);
            }
        }

        if (duplicates.Count == 0)
        {
            await ImportBatchAsync(filePaths, allowDuplicates: false);
            return;
        }

        Log.Information("Duplicate check complete: {Duplicates} duplicates, {Clean} clean",
            duplicates.Count, clean.Count);

        _filesWaiting.AddRange(clean.Except(_filesWaiting, StringComparer.OrdinalIgnoreCase).ToList());
        _duplicatesInQuestion.AddRange(duplicates.ExceptBy(
            _duplicatesInQuestion.Select(duplicate => duplicate.Path),
            duplicate => duplicate.Path,
            StringComparer.OrdinalIgnoreCase).ToList());

        DuplicateWarningMessage = _localization.GetString("Vault_DuplicateWarning", _duplicatesInQuestion.Count);
        DuplicateMatches = _duplicatesInQuestion.Select(duplicate => duplicate.Match).ToList();
        ShowDuplicateWarning = true;
    }

    /// <summary>Imports the files that wait and leaves out those the vault already holds.</summary>
    [RelayCommand]
    private async Task SkipDuplicatesAsync()
    {
        var (waiting, _) = CloseDuplicateQuestion();
        await ImportBatchAsync(waiting, allowDuplicates: false);
    }

    /// <summary>
    /// Imports every file that waits. Those the vault already holds become separate documents,
    /// because the user explicitly asked for them.
    /// </summary>
    [RelayCommand]
    private async Task ImportAllAnywayAsync()
    {
        var (waiting, duplicates) = CloseDuplicateQuestion();
        await ImportBatchAsync([.. waiting, .. duplicates], allowDuplicates: true);
    }

    /// <summary>Closes the question and imports nothing.</summary>
    [RelayCommand]
    private void DismissDuplicateWarning() => CloseDuplicateQuestion();

    /// <summary>
    /// Closes the question and hands over the files it held. They are claimed before anything is
    /// awaited, so a second click finds none and cannot import them twice.
    /// </summary>
    private (List<string> Waiting, List<string> Duplicates) CloseDuplicateQuestion()
    {
        ShowDuplicateWarning = false;

        var waiting = _filesWaiting.ToList();
        var duplicates = _duplicatesInQuestion.Select(duplicate => duplicate.Path).ToList();
        _filesWaiting.Clear();
        _duplicatesInQuestion.Clear();
        return (waiting, duplicates);
    }

    // -- Private helpers --

    /// <summary>
    /// The file name the deletion confirmation names: from the row or the preview when the
    /// document is on screen, otherwise from the vault. Null when the document does not exist.
    /// </summary>
    private async Task<string?> GetDocumentNameAsync(long id)
    {
        var shown = FindRow(id) ?? (SelectedDocument?.Id == id ? SelectedDocument : null);
        if (shown is not null)
        {
            return shown.FileName;
        }

        try
        {
            return (await _documentService.GetDocumentAsync(id))?.FileName;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to look up document {DocumentId} for its deletion", id);
            return null;
        }
    }

    /// <summary>
    /// Asks the page to confirm <paramref name="request"/>. No handler, or a dialog that could
    /// not be shown, counts as not confirmed: a deletion never goes ahead unasked.
    /// </summary>
    private async Task<bool> IsDeletionConfirmedAsync(DocumentDeletionRequest request)
    {
        if (ConfirmDeleteAsync is null)
        {
            Log.Warning("No deletion confirmation is available, so nothing was deleted");
            return false;
        }

        try
        {
            return await ConfirmDeleteAsync(request);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The deletion confirmation could not be shown, so nothing was deleted");
            return false;
        }
    }

    /// <summary>
    /// Lets go of documents that were just deleted: the time the previewed one was open is not
    /// recorded, and its preview closes, so nothing in it can act on a document that no longer
    /// exists.
    /// </summary>
    private void ForgetDeletedDocuments(IReadOnlyCollection<long> ids)
    {
        if (_documentEngagement.OpenTargetId is { } open && ids.Contains(open))
        {
            _documentEngagement.Discard();
        }

        if (SelectedDocument is { } previewed && ids.Contains(previewed.Id))
        {
            SelectedDocument = null;
        }
    }


    private async Task ApplyPendingOperationsDocumentRequestAsync()
    {
        var request = _operationsDrillInService.ConsumePendingDocumentRequest();
        if (request is null || request.DocumentId <= 0)
        {
            return;
        }

        await FocusDocumentAsync(request.DocumentId, request.SourceLabel);
    }

    /// <summary>
    /// Opens the vault on a specific document handed over by another surface (Jump-To,
    /// the command palette, an Operations drill-in). Widens active filters when they
    /// would hide the document, floats it to the top of the list, and selects it.
    /// </summary>
    public async Task ApplyNavigationParameterAsync(object? parameter)
    {
        switch (parameter)
        {
            case NavigationIntents.UnindexedDocuments:
                ResetFilters();
                StatusFilter = DocumentStatusFilter.NotIndexed;
                break;

            case long documentId when documentId > 0:
                await FocusDocumentAsync(documentId, sourceLabel: null);
                break;
        }
    }

    /// <summary>
    /// Brings <paramref name="documentId"/> into view and selects it. Shared by every
    /// caller that navigates here with a specific document in mind.
    /// </summary>
    private async Task FocusDocumentAsync(long documentId, string? sourceLabel)
    {
        ClearFocusedDocumentLanding();

        // The payload can arrive before the page's first load completes, so make sure
        // there is something to search before concluding the document is missing.
        if (Documents.Count == 0)
        {
            await LoadDocumentsAsync();
        }

        var target = Documents.FirstOrDefault(document => document.Id == documentId);
        if (target is null && HasActiveFilters)
        {
            ResetFilters();
            await LoadDocumentsAsync();
            target = Documents.FirstOrDefault(document => document.Id == documentId);
            if (target is not null)
            {
                FocusedDocumentVisibilityHint = _localization.GetString("Vault_FiltersWidened");
            }
        }

        if (target is null)
        {
            Log.Debug("Requested document {DocumentId} is not present in the vault", documentId);
            return;
        }

        if (sourceLabel is not null)
        {
            target.FocusedSourceLabel = sourceLabel;
        }

        if (Documents.Remove(target))
        {
            Documents.Insert(0, target);
        }

        await SelectDocumentAsync(target.Id);
    }

    private void ClearFocusedDocumentLanding()
    {
        FocusedDocumentVisibilityHint = string.Empty;

        foreach (var document in Documents)
        {
            document.FocusedSourceLabel = string.Empty;
        }
    }

    /// <summary>Lifts every filter without reloading for each one. The order of the list stays.</summary>
    private void ResetFilters()
    {
        _suppressFilterRefresh = true;
        try
        {
            FileTypeFilter = null;
            StatusFilter = null;
            TagFilter = null;
            CollectionFilter = null;
            DateAfterFilter = null;
            DateBeforeFilter = null;
            SearchQuery = string.Empty;
        }
        finally
        {
            _suppressFilterRefresh = false;
        }
    }

    /// <summary>
    /// The input the Workflows page opens with: the document's name, title, summary and preview
    /// under headings in the user's language, each heading underlined to its own length. The
    /// recommended workflow is named as stored, since the page matches it by name.
    /// </summary>
    private WorkflowLaunchRequest BuildWorkflowLaunchRequest(
        AgentX.Core.Data.Entities.DocumentEntity document,
        string? previewText)
    {
        var lines = new List<string>
        {
            _localization.GetString("Vault_WorkflowSourceLine"),
            _localization.GetString("Vault_WorkflowDocumentLine", document.FileName)
        };

        if (!string.IsNullOrWhiteSpace(document.ExtractedTitle))
        {
            lines.Add(_localization.GetString("Vault_WorkflowTitleLine", document.ExtractedTitle.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(document.Summary))
        {
            var heading = _localization.GetString("Vault_WorkflowSummaryHeading");
            lines.Add(string.Empty);
            lines.Add(heading);
            lines.Add(new string('-', heading.Length));
            lines.Add(document.Summary.Trim());
        }

        if (!string.IsNullOrWhiteSpace(previewText)
            && !string.Equals(
                document.Summary?.Trim(),
                previewText.Trim(),
                StringComparison.Ordinal))
        {
            var heading = _localization.GetString("Vault_WorkflowPreviewHeading");
            lines.Add(string.Empty);
            lines.Add(heading);
            lines.Add(new string('-', heading.Length));
            lines.Add(previewText.Trim());
        }

        return new WorkflowLaunchRequest
        {
            InputText = string.Join(Environment.NewLine, lines),
            SourceLabel = _localization.GetString("Vault_WorkflowSourceLabel", document.FileName),
            RecommendedWorkflowName = "Summarize & Act"
        };
    }

    // -- Disposal --

    /// <summary>
    /// The vault page left the screen: the previewed document stops counting as read, and the
    /// time it was shown is recorded.
    /// </summary>
    public Task PauseDocumentEngagementAsync()
    {
        _isPreviewShown = false;
        return _documentEngagement.CloseAsync();
    }

    /// <summary>The vault page is on screen again: the previewed document counts as read from now.</summary>
    public void ResumeDocumentEngagement()
    {
        _isPreviewShown = true;
        if (SelectedDocument is { } open)
        {
            _ = _documentEngagement.OpenAsync(open.Id);
        }
    }

    /// <summary>
    /// Stops the live row updates. The indexing service is a singleton, so without this every
    /// view model it ever notified would stay reachable from its events. Nothing else is
    /// released or stopped: imports and indexing already under way carry on.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _indexingService.DocumentIndexed -= OnDocumentIndexed;
        _indexingService.DocumentIndexingFailed -= OnDocumentIndexingFailed;
        Log.Debug("KnowledgeVaultViewModel disposed");
    }
}

/// <summary>
/// What a deletion would remove, for the confirmation the page shows: one document by name,
/// or several by count.
/// </summary>
/// <param name="Count">How many documents would be deleted.</param>
/// <param name="DocumentName">The file name when exactly one document would be deleted.</param>
/// <param name="SyncNote">What sync does with the deletion; null when only this computer is affected.</param>
public sealed record DocumentDeletionRequest(int Count, string? DocumentName, string? SyncNote = null);
