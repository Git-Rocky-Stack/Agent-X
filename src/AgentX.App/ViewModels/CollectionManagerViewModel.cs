using System.Collections.ObjectModel;
using System.Globalization;
using AgentX.App.Services;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

// ===========================================================================
// COLLECTION MANAGER VIEW MODEL
//
// Comprehensive ViewModel for the Collection Manager experience.
// Handles collection CRUD, document assignment, and tree navigation.
//
// Accepts ICollectionService and IDocumentService via DI and calls real
// services with graceful error handling.
// ===========================================================================

public partial class CollectionManagerViewModel : ObservableObject, IDisposable
{
    // -- Services ----------------------------------------------
    private readonly ICollectionService _collectionService;
    private readonly IDocumentService _documentService;
    private readonly ILocalizationService _localization;
    private readonly INotificationService? _notifications;

    // -- Page State ---------------------------------------------
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private bool _hasError;

    // -- Selected Collection ----------------------------------
    [ObservableProperty] private CollectionDisplayItem? _selectedCollection;

    // -- New Collection Input ---------------------------------
    [ObservableProperty] private string _newCollectionName = string.Empty;
    [ObservableProperty] private string _newCollectionDescription = string.Empty;

    // -- Multi-Select State -----------------------------------
    // -- Rename Editor --------------------------------------------
    [ObservableProperty] private bool _isRenaming;
    [ObservableProperty] private CollectionDisplayItem? _renameTarget;
    [ObservableProperty] private string _renameName = string.Empty;

    [ObservableProperty] private bool _isMultiSelectMode;
    [ObservableProperty] private int _selectedCount;

    public ObservableCollection<long> SelectedCollectionIds { get; } = new();

    // -- Move Editor ("Move into...") --
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCollectionCommand))]
    private bool _isMoving;

    [ObservableProperty] private CollectionDisplayItem? _moveTarget;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCollectionCommand))]
    private CollectionMoveDestination? _selectedMoveDestination;

    [ObservableProperty] private bool _hasMoveDestinations;

    /// <summary>Where the collection in the move editor can go.</summary>
    public ObservableCollection<CollectionMoveDestination> MoveDestinations { get; } = new();

    // -- Stats ------------------------------------------------
    [ObservableProperty] private int _totalCollections;

    // -- Collections ------------------------------------------
    public ObservableCollection<CollectionDisplayItem> Collections { get; } = new();
    public ObservableCollection<DocumentDisplayItem> SelectedCollectionDocuments { get; } = new();

    // -- Computed Properties ----------------------------------
    public bool HasCollections => Collections.Count > 0;
    public bool HasSelectedCollection => SelectedCollection is not null;
    public bool HasSelectedCollectionDocuments => SelectedCollectionDocuments.Count > 0;
    public bool CanCreateCollection => !string.IsNullOrWhiteSpace(NewCollectionName);

    /// <summary>
    /// What the last "Add Documents" did, or null when it did not get as far as a result.
    /// </summary>
    public CollectionAddOutcome? LastAddOutcome { get; private set; }

    /// <summary>
    /// Asks the user to confirm a delete and answers true when they do. The page supplies it (a
    /// ContentDialog). While it is unset, Delete and Delete Selected delete nothing.
    /// </summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    /// <param name="collectionService">Collection reads and writes.</param>
    /// <param name="documentService">Imports the files picked for "Add Documents".</param>
    /// <param name="localization">Every text the page shows: errors, dates, the delete confirmations and the "Add Documents" summary.</param>
    /// <param name="notifications">Shows the "Add Documents" summary; no summary without it.</param>
    public CollectionManagerViewModel(
        ICollectionService collectionService,
        IDocumentService documentService,
        ILocalizationService localization,
        INotificationService? notifications = null)
    {
        _collectionService = collectionService;
        _documentService = documentService;
        _localization = localization;
        _notifications = notifications;
        Log.Debug("CollectionManagerViewModel created with services");
    }

    // ===============================================================
    // INITIALIZATION
    // ===============================================================

    public async Task InitializeAsync()
    {
        Log.Information("CollectionManagerViewModel initializing...");

        try
        {
            IsLoading = true;
            ClearError();

            await LoadCollectionsAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize CollectionManagerViewModel");
            SetError(_localization.GetString("CollMgr_LoadFailed"));
        }
        finally
        {
            IsLoading = false;
        }

        Log.Information("CollectionManagerViewModel initialized");
    }

    private async Task LoadCollectionsAsync()
    {
        Collections.Clear();
        SelectedCollectionDocuments.Clear();
        SelectedCollection = null;

        try
        {
            var rootCollections = await _collectionService.GetRootCollectionsAsync();
            foreach (var entity in rootCollections)
            {
                var display = MapCollectionToDisplay(entity);
                Collections.Add(display);
            }

            TotalCollections = await _collectionService.GetCollectionCountAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load collections from service");
        }

        OnPropertyChanged(nameof(HasCollections));
        OnPropertyChanged(nameof(HasSelectedCollection));
    }

    private CollectionDisplayItem MapCollectionToDisplay(AgentX.Core.Data.Entities.CollectionEntity entity)
    {
        var item = new CollectionDisplayItem
        {
            Id = entity.Id,
            Name = entity.Name,
            Description = entity.Description,
            ColorHex = entity.ColorHex ?? "#AA2024",
            ParentCollectionId = entity.ParentCollectionId,
            // The stored count, which the collection service keeps correct on every read.
            // The document links are not loaded with the tree, so counting them showed 0
            // (or whatever links happened to be tracked already).
            DocumentCount = entity.DocumentCount,
            CreatedAtFormatted = FormatDate(entity.CreatedAt),
            UpdatedAtFormatted = FormatHelper.TimeAgoWithMonths(entity.UpdatedAt)
        };

        // Recursively map children
        if (entity.ChildCollections is not null)
        {
            foreach (var child in entity.ChildCollections)
            {
                item.Children.Add(MapCollectionToDisplay(child));
            }
        }

        return item;
    }

    // ===============================================================
    // PROPERTY CHANGE HOOKS
    // ===============================================================

    partial void OnSelectedCollectionChanged(CollectionDisplayItem? value)
    {
        OnPropertyChanged(nameof(HasSelectedCollection));
        OnPropertyChanged(nameof(HasSelectedCollectionDocuments));
        MarkCurrentCollection(Collections, value);
    }

    /// <summary>Lights the row of the collection that is open, and no other.</summary>
    private static void MarkCurrentCollection(
        IEnumerable<CollectionDisplayItem> items, CollectionDisplayItem? current)
    {
        foreach (var item in items)
        {
            item.IsCurrent = ReferenceEquals(item, current);
            MarkCurrentCollection(item.Children, current);
        }
    }

    partial void OnNewCollectionNameChanged(string value)
    {
        CreateCollectionCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanCreateCollection));
    }

    // ===============================================================
    // COMMANDS
    // ===============================================================

    [RelayCommand(CanExecute = nameof(CanCreateCollection))]
    private async Task CreateCollectionAsync()
    {
        if (string.IsNullOrWhiteSpace(NewCollectionName)) return;

        var name = NewCollectionName.Trim();
        var description = NewCollectionDescription.Trim();

        Log.Information("Creating collection: {Name}", name);
        ClearError();

        try
        {
            var entity = await _collectionService.CreateCollectionAsync(
                name,
                string.IsNullOrEmpty(description) ? null : description);

            // Shown the way the list shows every collection: its creation date, and "just now"
            // in the user's language as the last update.
            var newCollection = MapCollectionToDisplay(entity);

            Collections.Add(newCollection);
            TotalCollections = await _collectionService.GetCollectionCountAsync();
            OnPropertyChanged(nameof(HasCollections));

            // Clear the input fields
            NewCollectionName = string.Empty;
            NewCollectionDescription = string.Empty;

            Log.Information("Collection created: {Name} (ID: {Id})", name, entity.Id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to create collection: {Name}", name);
            SetError(_localization.GetString("CollMgr_CreateFailed", ex.Message));
        }
    }

    /// <summary>
    /// Opens the rename editor on a collection, seeded with its current name.
    /// </summary>
    [RelayCommand]
    private void BeginRenameCollection(CollectionDisplayItem? item)
    {
        if (item is null)
        {
            return;
        }

        RenameTarget = item;
        RenameName = item.Name;
        IsRenaming = true;
    }

    /// <summary>
    /// Commits the rename to the database and reflects it in the list.
    /// </summary>
    [RelayCommand]
    private async Task RenameCollectionAsync()
    {
        var target = RenameTarget;
        var newName = RenameName?.Trim();

        if (target is null || string.IsNullOrEmpty(newName))
        {
            return;
        }

        ClearError();

        try
        {
            await _collectionService.UpdateCollectionAsync(target.Id, newName, target.Description);
            target.Name = newName;
            Log.Information("Renamed collection {CollectionId} to {Name}", target.Id, newName);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to rename collection {CollectionId}", target.Id);
            SetError(_localization.GetString("CollMgr_RenameFailed", ex.Message));
            return;
        }
        finally
        {
            IsRenaming = false;
            RenameTarget = null;
        }
    }

    /// <summary>
    /// Closes the rename editor without writing anything.
    /// </summary>
    [RelayCommand]
    private void CancelRename()
    {
        IsRenaming = false;
        RenameTarget = null;
        RenameName = string.Empty;
    }

    /// <summary>
    /// Opens the move editor ("Move into...") on a collection with the places it can go. The
    /// list shows two levels, top-level collections and their sub-collections, so a collection
    /// can move to the top level or into another top-level collection, and only one without
    /// sub-collections of its own can become a sub-collection (its children would otherwise
    /// sink to a third level the list does not show).
    /// </summary>
    [RelayCommand]
    private void BeginMoveCollection(CollectionDisplayItem? item)
    {
        if (item is null)
        {
            return;
        }

        MoveDestinations.Clear();

        if (item.ParentCollectionId is not null)
        {
            MoveDestinations.Add(new CollectionMoveDestination(null, _localization.GetString("CollMgr_MoveToTopLevel")));
        }

        if (item.Children.Count == 0)
        {
            foreach (var candidate in Collections)
            {
                if (candidate.Id != item.Id && candidate.Id != item.ParentCollectionId)
                {
                    MoveDestinations.Add(new CollectionMoveDestination(candidate.Id, candidate.Name));
                }
            }
        }

        MoveTarget = item;
        HasMoveDestinations = MoveDestinations.Count > 0;
        SelectedMoveDestination = MoveDestinations.FirstOrDefault();
        IsMoving = true;
    }

    private bool CanMoveCollection() => IsMoving && MoveTarget is not null && SelectedMoveDestination is not null;

    /// <summary>
    /// Moves the collection in the move editor to the chosen place and shows it there, at the
    /// end of its new siblings, where the collection service puts it too.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanMoveCollection))]
    private async Task MoveCollectionAsync()
    {
        var target = MoveTarget;
        var destination = SelectedMoveDestination;
        if (target is null || destination is null)
        {
            return;
        }

        ClearError();

        try
        {
            await _collectionService.MoveCollectionAsync(target.Id, destination.ParentId);

            var oldSiblings = FindParentCollection(target.Id)?.Children ?? Collections;
            oldSiblings.Remove(target);
            target.ParentCollectionId = destination.ParentId;

            if (destination.ParentId is null)
            {
                Collections.Add(target);
            }
            else if (FindCollectionById(destination.ParentId.Value) is { } parent)
            {
                parent.Children.Add(target);
            }
            else
            {
                // The destination left the list in the meantime; show the stored tree.
                await LoadCollectionsAsync();
            }

            OnPropertyChanged(nameof(HasCollections));
            Log.Information("Moved collection {CollectionId} under {ParentId}",
                target.Id, destination.ParentId?.ToString() ?? "the top level");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to move collection {CollectionId}", target.Id);
            SetError(_localization.GetString("CollMgr_MoveFailed", ex.Message));
        }
        finally
        {
            CloseMoveEditor();
        }
    }

    /// <summary>
    /// Closes the move editor without moving anything.
    /// </summary>
    [RelayCommand]
    private void CancelMove() => CloseMoveEditor();

    private void CloseMoveEditor()
    {
        IsMoving = false;
        MoveTarget = null;
        SelectedMoveDestination = null;
        MoveDestinations.Clear();
        HasMoveDestinations = false;
    }

    /// <summary>
    /// Deletes a collection once the user confirms. Its documents stay in the vault and its
    /// sub-collections move up to its parent (or to the top level).
    /// </summary>
    [RelayCommand]
    private async Task DeleteCollectionAsync(long id)
    {
        Log.Information("Delete collection requested: {CollectionId}", id);

        var name = FindCollectionById(id)?.Name ?? string.Empty;
        var confirmed = await IsConfirmedAsync(new ConfirmationRequest(
            _localization.GetString("CollMgr_DeleteConfirmTitle"),
            _localization.GetString("CollMgr_DeleteConfirmMessage", name),
            _localization.GetString("CollMgr_DeleteConfirmButton"),
            _localization.GetString("CollMgr_ConfirmCancelButton")));
        if (!confirmed)
        {
            Log.Information("Delete of collection {CollectionId} was not confirmed", id);
            return;
        }

        ClearError();

        try
        {
            await _collectionService.DeleteCollectionAsync(id);

            var item = FindCollectionById(id);
            if (item is not null)
            {
                // Check if it's a root collection or child
                var parentCollection = FindParentCollection(id);
                var siblings = parentCollection?.Children ?? Collections;
                var insertAt = siblings.IndexOf(item);
                siblings.Remove(item);

                // The service moves the deleted collection's children up to its parent (or to
                // the root). Mirror that here, in the deleted row's place, so the children stay
                // visible instead of disappearing with their parent's row until a refresh.
                foreach (var child in item.Children.ToList())
                {
                    child.ParentCollectionId = item.ParentCollectionId;
                    if (insertAt >= 0 && insertAt <= siblings.Count)
                    {
                        siblings.Insert(insertAt++, child);
                    }
                    else
                    {
                        siblings.Add(child);
                    }
                }

                item.Children.Clear();

                TotalCollections = await _collectionService.GetCollectionCountAsync();
                OnPropertyChanged(nameof(HasCollections));

                // If the deleted collection was selected, clear selection
                if (SelectedCollection?.Id == id)
                {
                    SelectedCollection = null;
                    SelectedCollectionDocuments.Clear();
                    OnPropertyChanged(nameof(HasSelectedCollectionDocuments));
                }

                Log.Information("Collection deleted: {CollectionId}", id);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete collection: {CollectionId}", id);
            SetError(_localization.GetString("CollMgr_DeleteFailed", ex.Message));
        }
    }

    [RelayCommand]
    private async Task SelectCollectionAsync(CollectionDisplayItem? collection)
    {
        if (collection is null) return;

        Log.Debug("Select collection: {CollectionId} ({Name})", collection.Id, collection.Name);

        SelectedCollection = collection;
        await LoadCollectionDocumentsAsync(collection.Id);
    }

    /// <summary>
    /// Adds files to the selected collection. The file picker lives in the code-behind, which
    /// passes the picked paths here. Files new to the vault are imported and added; a file
    /// whose content is already in the vault adds that existing document, where it used to be
    /// skipped without a word. <see cref="LastAddOutcome"/> records how many files were added,
    /// were already in the collection, or failed, and the same counts are shown to the user.
    /// </summary>
    [RelayCommand]
    private async Task AddFilesToCollectionAsync(IReadOnlyList<string>? filePaths)
    {
        LastAddOutcome = null;
        var collection = SelectedCollection;
        if (collection is null || filePaths is null || filePaths.Count == 0) return;

        Log.Information("Adding {Count} file(s) to collection: {CollectionId}", filePaths.Count, collection.Id);
        ClearError();

        var added = 0;
        var alreadyInCollection = 0;
        var failures = new List<CollectionAddFailure>();

        try
        {
            var report = await _documentService.ImportFilesWithReportAsync(filePaths);
            failures.AddRange(report.Failed.Select(failure => new CollectionAddFailure(failure.FilePath, failure.Reason)));

            // New documents and the existing documents duplicates matched both go into the
            // collection; the service says which of them were members already.
            var documents = report.Imported
                .Select(document => (FilePath: document.FilePath, DocumentId: document.Id))
                .Concat(report.Duplicates.Select(duplicate => (duplicate.FilePath, DocumentId: duplicate.ExistingDocumentId)));

            foreach (var (filePath, documentId) in documents)
            {
                try
                {
                    if (await _collectionService.AddDocumentToCollectionAsync(documentId, collection.Id))
                    {
                        added++;
                    }
                    else
                    {
                        alreadyInCollection++;
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to add document {DocumentId} to collection {CollectionId}", documentId, collection.Id);
                    failures.Add(new CollectionAddFailure(filePath, ex.Message));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to add documents to collection");
            SetError(_localization.GetString("CollMgr_AddDocumentsFailed", ex.Message));
            return;
        }

        if (SelectedCollection?.Id == collection.Id)
        {
            await LoadCollectionDocumentsAsync(collection.Id);
            collection.DocumentCount = SelectedCollectionDocuments.Count;
        }
        else
        {
            collection.DocumentCount += added;
        }

        LastAddOutcome = new CollectionAddOutcome(added, alreadyInCollection, failures);
        Log.Information(
            "Add to collection {CollectionId}: {Added} added, {AlreadyInCollection} already in it, {Failed} failed",
            collection.Id, added, alreadyInCollection, failures.Count);

        ReportAddOutcome(LastAddOutcome);
    }

    /// <summary>
    /// Shows what "Add Documents" did. A failure names the first file that failed and why.
    /// </summary>
    private void ReportAddOutcome(CollectionAddOutcome outcome)
    {
        if (_notifications is null)
        {
            return;
        }

        var counts = _localization.GetString(
            "CollMgr_AddDocumentsCounts", outcome.Added, outcome.AlreadyInCollection, outcome.Failures.Count);

        if (outcome.Failures.Count == 0)
        {
            _notifications.ShowSuccess(_localization.GetString("CollMgr_AddDocumentsDone"), counts, durationMs: 6000);
            return;
        }

        var first = outcome.Failures[0];
        var fileName = Path.GetFileName(first.FilePath);
        _notifications.ShowError(
            _localization.GetString("CollMgr_AddDocumentsIncomplete"),
            _localization.GetString("CollMgr_AddDocumentsFirstFailure", counts, fileName, first.Reason),
            durationMs: 10000);
    }

    [RelayCommand]
    private async Task RemoveDocumentFromCollectionAsync(long docId)
    {
        if (SelectedCollection is null) return;

        Log.Information("Remove document {DocumentId} from collection {CollectionId}",
            docId, SelectedCollection.Id);
        ClearError();

        try
        {
            await _collectionService.RemoveDocumentFromCollectionAsync(docId, SelectedCollection.Id);

            var doc = SelectedCollectionDocuments.FirstOrDefault(d => d.Id == docId);
            if (doc is not null)
            {
                SelectedCollectionDocuments.Remove(doc);
                SelectedCollection.DocumentCount = Math.Max(0, SelectedCollection.DocumentCount - 1);
                OnPropertyChanged(nameof(HasSelectedCollectionDocuments));
            }

            Log.Information("Document removed from collection");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to remove document from collection");
            SetError(_localization.GetString("CollMgr_RemoveDocumentFailed", ex.Message));
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Log.Debug("Collection manager refresh requested");
        await InitializeAsync();
    }

    // ===============================================================
    // MULTI-SELECT / BATCH COMMANDS
    // ===============================================================

    /// <summary>
    /// Toggles multi-select mode on or off. When toggled off, all selections are cleared.
    /// </summary>
    [RelayCommand]
    private void ToggleMultiSelect()
    {
        IsMultiSelectMode = !IsMultiSelectMode;
        if (!IsMultiSelectMode)
        {
            SelectedCollectionIds.Clear();
            SetSelectionFlags(Collections, isSelected: false);
            SelectedCount = 0;
        }
        Log.Debug("Collection multi-select mode toggled: {IsActive}", IsMultiSelectMode);
    }

    /// <summary>
    /// Toggles the selection state of a single collection by its database ID.
    /// If already selected, it is deselected; otherwise it is added to the selection.
    /// </summary>
    [RelayCommand]
    private void ToggleCollectionSelection(long collectionId)
    {
        if (SelectedCollectionIds.Contains(collectionId))
            SelectedCollectionIds.Remove(collectionId);
        else
            SelectedCollectionIds.Add(collectionId);

        var item = FindCollectionById(collectionId);
        if (item is not null)
        {
            item.IsSelected = SelectedCollectionIds.Contains(collectionId);
        }

        SelectedCount = SelectedCollectionIds.Count;
    }

    /// <summary>
    /// Selects all currently displayed root collections.
    /// </summary>
    [RelayCommand]
    private void SelectAllCollections()
    {
        SelectedCollectionIds.Clear();
        AddAllCollectionIds(Collections);
        SetSelectionFlags(Collections, isSelected: true);
        SelectedCount = SelectedCollectionIds.Count;
        Log.Debug("Selected all {Count} collections", SelectedCount);
    }

    /// <summary>
    /// Applies a selection flag across the whole collection tree so every row's checkbox
    /// matches the view model's selection.
    /// </summary>
    private static void SetSelectionFlags(
        ObservableCollection<CollectionDisplayItem> items, bool isSelected)
    {
        foreach (var item in items)
        {
            item.IsSelected = isSelected;
            if (item.Children.Count > 0)
            {
                SetSelectionFlags(item.Children, isSelected);
            }
        }
    }

    /// <summary>
    /// Recursively collects IDs from all collections in the tree for Select All.
    /// </summary>
    private void AddAllCollectionIds(ObservableCollection<CollectionDisplayItem> items)
    {
        foreach (var item in items)
        {
            SelectedCollectionIds.Add(item.Id);
            if (item.Children.Count > 0)
            {
                AddAllCollectionIds(item.Children);
            }
        }
    }

    /// <summary>
    /// Deletes all currently selected collections in bulk, once the user confirms.
    /// After completion, the selection is cleared, multi-select mode is exited,
    /// and the collection list is refreshed. Without confirmation the selection is kept.
    /// </summary>
    [RelayCommand]
    private async Task BulkDeleteCollectionsAsync()
    {
        if (SelectedCollectionIds.Count == 0) return;

        var count = SelectedCollectionIds.Count;
        var confirmed = await IsConfirmedAsync(new ConfirmationRequest(
            _localization.GetString("CollMgr_BulkDeleteConfirmTitle"),
            _localization.GetString("CollMgr_BulkDeleteConfirmMessage", count),
            _localization.GetString("CollMgr_DeleteConfirmButton"),
            _localization.GetString("CollMgr_ConfirmCancelButton")));
        if (!confirmed)
        {
            Log.Information("Bulk delete of {Count} collections was not confirmed", count);
            return;
        }

        Log.Information("Bulk deleting {Count} collections", count);
        ClearError();
        IsLoading = true;

        try
        {
            foreach (var id in SelectedCollectionIds.ToList())
            {
                await _collectionService.DeleteCollectionAsync(id);
            }

            await LoadCollectionsAsync();
            TotalCollections = await _collectionService.GetCollectionCountAsync();
            OnPropertyChanged(nameof(HasCollections));

            Log.Information("Bulk deleted {Count} collections", count);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Bulk delete collections failed");
            SetError(_localization.GetString("CollMgr_BulkDeleteFailed", ex.Message));
        }
        finally
        {
            SelectedCollectionIds.Clear();
            SetSelectionFlags(Collections, isSelected: false);
            SelectedCount = 0;
            IsMultiSelectMode = false;
            IsLoading = false;
        }
    }

    // ===============================================================
    // PRIVATE HELPERS
    // ===============================================================

    private async Task LoadCollectionDocumentsAsync(long collectionId)
    {
        SelectedCollectionDocuments.Clear();

        try
        {
            var documents = await _collectionService.GetDocumentsInCollectionAsync(collectionId);
            foreach (var doc in documents)
            {
                SelectedCollectionDocuments.Add(new DocumentDisplayItem
                {
                    Id = doc.Id,
                    FileName = doc.FileName,
                    FilePath = doc.FilePath,
                    FileType = doc.FileType,
                    FileSizeFormatted = FormatHelper.FormatBytes(doc.FileSizeBytes),
                    ImportedAtFormatted = FormatHelper.TimeAgoWithMonths(doc.ImportedAt),
                    ChunkCount = doc.ChunkCount,
                    WordCount = doc.WordCount,
                    PageCount = doc.PageCount,
                    IndexingStatus = doc.IndexingStatus,
                    StatusColor = GetStatusColor(doc.IndexingStatus),
                    Tags = new ObservableCollection<string>()
                });
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load documents for collection {CollectionId}", collectionId);
        }

        OnPropertyChanged(nameof(HasSelectedCollectionDocuments));
    }

    /// <summary>
    /// A date in the order the user's language writes one ("Sep 27, 2026" in English), from the
    /// pattern relative times use once they show the date itself.
    /// </summary>
    private string FormatDate(DateTime date)
    {
        const string EnglishPattern = "MMM d, yyyy";
        var pattern = _localization.GetString("TimeAgo_DateFormat");
        if (string.IsNullOrWhiteSpace(pattern) || pattern == "TimeAgo_DateFormat")
        {
            pattern = EnglishPattern;
        }

        try
        {
            return date.ToString(pattern, CultureInfo.CurrentCulture);
        }
        catch (FormatException)
        {
            return date.ToString(EnglishPattern, CultureInfo.CurrentCulture);
        }
    }

    private static string GetStatusColor(string status) => status switch
    {
        "completed" => "#41E25E",
        "processing" => "#FFB000",
        "pending" => "#58C4BC",
        "failed" => "#C8453E",
        _ => "#6B7280"
    };

    /// <summary>
    /// Recursively finds a collection by ID in the tree.
    /// </summary>
    private CollectionDisplayItem? FindCollectionById(long id)
    {
        foreach (var collection in Collections)
        {
            if (collection.Id == id) return collection;

            var child = FindCollectionByIdRecursive(collection.Children, id);
            if (child is not null) return child;
        }
        return null;
    }

    private static CollectionDisplayItem? FindCollectionByIdRecursive(
        ObservableCollection<CollectionDisplayItem> children, long id)
    {
        foreach (var child in children)
        {
            if (child.Id == id) return child;

            var nested = FindCollectionByIdRecursive(child.Children, id);
            if (nested is not null) return nested;
        }
        return null;
    }

    /// <summary>
    /// Finds the parent collection that contains the child with the given ID.
    /// </summary>
    private CollectionDisplayItem? FindParentCollection(long childId)
    {
        foreach (var collection in Collections)
        {
            if (collection.Children.Any(c => c.Id == childId))
                return collection;

            var parent = FindParentCollectionRecursive(collection.Children, childId);
            if (parent is not null) return parent;
        }
        return null;
    }

    private static CollectionDisplayItem? FindParentCollectionRecursive(
        ObservableCollection<CollectionDisplayItem> children, long childId)
    {
        foreach (var child in children)
        {
            if (child.Children.Any(c => c.Id == childId))
                return child;

            var parent = FindParentCollectionRecursive(child.Children, childId);
            if (parent is not null) return parent;
        }
        return null;
    }

    /// <summary>
    /// Asks <see cref="ConfirmDestructiveActionAsync"/>. No handler, or a dialog that fails to
    /// open, counts as "not confirmed": nothing is deleted without an answer.
    /// </summary>
    private async Task<bool> IsConfirmedAsync(ConfirmationRequest request)
    {
        if (ConfirmDestructiveActionAsync is not { } confirm)
        {
            Log.Warning("No confirmation handler is attached; '{Title}' was not carried out", request.Title);
            return false;
        }

        try
        {
            return await confirm(request);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The confirmation '{Title}' could not be shown", request.Title);
            return false;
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

    // ===============================================================
    // DISPOSAL
    // ===============================================================

    public void Dispose()
    {
        Log.Debug("CollectionManagerViewModel disposed");
    }
}

/// <summary>
/// Outcome of "Add Documents": files whose document was added to the collection, files whose
/// document was a member already, and files that did not end up in it.
/// </summary>
public sealed record CollectionAddOutcome(int Added, int AlreadyInCollection, IReadOnlyList<CollectionAddFailure> Failures);

/// <summary>A file "Add Documents" could not put in the collection, and why.</summary>
public sealed record CollectionAddFailure(string FilePath, string Reason);

/// <summary>
/// A place "Move into..." offers: a top-level collection (its id), or the top level itself
/// (<paramref name="ParentId"/> null).
/// </summary>
public sealed record CollectionMoveDestination(long? ParentId, string Name)
{
    /// <summary>What a screen reader says for this choice.</summary>
    public override string ToString() => Name;
}

// ===========================================================================
// COLLECTION DISPLAY ITEM
// ===========================================================================

/// <summary>
/// Represents a collection displayed in the Collection Manager UI.
/// Supports hierarchical nesting via Children collection.
/// </summary>
public class CollectionDisplayItem : ObservableObject
{
    private string _name = string.Empty;
    private string? _description;
    private int _documentCount;
    private bool _isExpanded;
    private bool _isSelected;
    private bool _isCurrent;

    public long Id { get; set; }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string? Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
    }

    public string? ColorHex { get; set; }
    public long? ParentCollectionId { get; set; }

    public int DocumentCount
    {
        get => _documentCount;
        set => SetProperty(ref _documentCount, value);
    }

    public string CreatedAtFormatted { get; set; } = string.Empty;
    public string UpdatedAtFormatted { get; set; } = string.Empty;

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>
    /// Whether this collection is ticked in multi-select mode. Lives on the item so the
    /// row's checkbox has something to bind to; the view model's id list alone cannot
    /// drive a per-row control.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Whether this is the collection open beside the tree.</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    public ObservableCollection<CollectionDisplayItem> Children { get; set; } = new();

    /// <summary>
    /// Whether this collection has child collections.
    /// </summary>
    public bool HasChildren => Children.Count > 0;
}
