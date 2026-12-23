using System.Collections.ObjectModel;
using System.Globalization;
using AgentX.App.Services;
using AgentX.Core.Data.Entities;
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

    // Whether the rows on screen came from a read that succeeded.
    private bool _collectionsWereRead;

    // -- Page State ---------------------------------------------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCollections))]
    private bool _isLoading;

    /// <summary>
    /// How the last thing done with the list went, when there is something to say about it. What
    /// was done with the open collection is in its own <see cref="CollectionDisplayItem.Outcome"/>.
    /// </summary>
    [ObservableProperty] private Outcome? _listOutcome;

    // -- Selected Collection ----------------------------------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPickHint))]
    private CollectionDisplayItem? _selectedCollection;

    /// <summary>True once the open collection's documents have been read and there are none.</summary>
    [ObservableProperty] private bool _isOpenCollectionEmpty;

    // -- New Collection Input ---------------------------------
    [ObservableProperty] private string _newCollectionName = string.Empty;
    [ObservableProperty] private string _newCollectionDescription = string.Empty;

    // -- Multi-Select State -----------------------------------
    [ObservableProperty] private bool _isMultiSelectMode;
    [ObservableProperty] private int _selectedCount;

    public ObservableCollection<long> SelectedCollectionIds { get; } = new();

    // -- Stats ------------------------------------------------
    [ObservableProperty] private int _totalCollections;

    // -- Collections ------------------------------------------
    public ObservableCollection<CollectionDisplayItem> Collections { get; } = new();
    public ObservableCollection<DocumentDisplayItem> SelectedCollectionDocuments { get; } = new();

    // -- Computed Properties ----------------------------------
    /// <summary>True once the list has been read and holds nothing; a list that could not be read is not an empty one.</summary>
    public bool HasNoCollections => !IsLoading && _collectionsWereRead && Collections.Count == 0;

    /// <summary>True while there are collections and none of them is open.</summary>
    public bool ShowPickHint => SelectedCollection is null && Collections.Count > 0;

    public bool CanCreateCollection => !string.IsNullOrWhiteSpace(NewCollectionName);

    /// <summary>
    /// Asks the user to confirm a delete and answers true when they do. The page supplies it (a
    /// ContentDialog). While it is unset, Delete and Delete Selected delete nothing.
    /// </summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    /// <summary>
    /// Asks for a collection's name, given the present one, and answers null when the user
    /// cancels. The page supplies it.
    /// </summary>
    public Func<string, Task<string?>>? AskForNameAsync { get; set; }

    /// <summary>
    /// Asks where a collection should go and answers null when the user cancels or there is
    /// nowhere to go. The page supplies it.
    /// </summary>
    public Func<CollectionMoveRequest, Task<CollectionMoveDestination?>>? AskForDestinationAsync { get; set; }

    /// <param name="collectionService">Collection reads and writes.</param>
    /// <param name="documentService">Imports the files picked for "Add Documents".</param>
    /// <param name="localization">Every text the page shows: errors, dates, the delete confirmations and the "Add Documents" summary.</param>
    /// <param name="notifications">Shows the "Add Documents" summary; no summary without it.</param>
    public CollectionManagerViewModel(
        ICollectionService collectionService,
        IDocumentService documentService,
        ILocalizationService localization)
    {
        _collectionService = collectionService;
        _documentService = documentService;
        _localization = localization;
        Log.Debug("CollectionManagerViewModel created with services");
    }

    // ===============================================================
    // INITIALIZATION
    // ===============================================================

    public async Task InitializeAsync()
    {
        IsLoading = true;
        ListOutcome = null;

        try
        {
            await LoadCollectionsAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Reads the list and opens again what was open. When it cannot be read, the rows on screen
    /// stay and <see cref="ListOutcome"/> says so.
    /// </summary>
    private async Task LoadCollectionsAsync()
    {
        IReadOnlyList<CollectionEntity> roots;
        int total;
        try
        {
            roots = await _collectionService.GetRootCollectionsAsync();
            total = await _collectionService.GetCollectionCountAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to read the collections");
            ListOutcome = Outcome.Failed(_localization.GetString("CollMgr_LoadFailed"));
            return;
        }

        var open = SelectedCollection;
        Collections.Clear();
        foreach (var entity in roots)
        {
            Collections.Add(MapCollectionToDisplay(entity));
        }

        // The new rows are not ticked
        ClearSelection();
        TotalCollections = total;
        _collectionsWereRead = true;
        NotifyCollectionsChanged();

        var openAgain = open is null ? null : FindCollectionById(open.Id);
        if (openAgain is not null && open!.Outcome is { IsWorking: true })
        {
            openAgain.Outcome = open.Outcome;
        }

        await OpenAsync(openAgain);
    }

    private void NotifyCollectionsChanged()
    {
        OnPropertyChanged(nameof(HasNoCollections));
        OnPropertyChanged(nameof(ShowPickHint));
    }

    private CollectionDisplayItem MapCollectionToDisplay(CollectionEntity entity)
    {
        var item = new CollectionDisplayItem
        {
            Id = entity.Id,
            Name = entity.Name,
            Description = entity.Description,
            ParentCollectionId = entity.ParentCollectionId,
            // The stored count, which the collection service keeps correct on every read.
            // The document links are not loaded with the tree, so counting them showed 0
            // (or whatever links happened to be tracked already).
            DocumentCount = entity.DocumentCount,
            CreatedAtFormatted = FormatHelper.Date(entity.CreatedAt),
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

    partial void OnSelectedCollectionChanged(CollectionDisplayItem? oldValue, CollectionDisplayItem? newValue)
    {
        // A result has been seen once its collection is left; work still going on is not over.
        if (oldValue?.Outcome is { IsWorking: false })
        {
            oldValue.Outcome = null;
        }

        MarkCurrentCollection(Collections, newValue);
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
        ListOutcome = null;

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
            NotifyCollectionsChanged();

            // Clear the input fields
            NewCollectionName = string.Empty;
            NewCollectionDescription = string.Empty;

            Log.Information("Collection created: {Name} (ID: {Id})", name, entity.Id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to create collection: {Name}", name);
            ListOutcome = Outcome.Failed(_localization.GetString("CollMgr_CreateFailed"));
        }
    }

    /// <summary>Asks for a collection's new name and stores it.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RenameCollectionAsync(CollectionDisplayItem? item)
    {
        if (item is null || AskForNameAsync is null)
        {
            return;
        }

        var name = (await AskForNameAsync(item.Name))?.Trim();
        if (string.IsNullOrEmpty(name) || name == item.Name)
        {
            return;
        }

        ListOutcome = null;

        try
        {
            await _collectionService.UpdateCollectionAsync(item.Id, name, item.Description);
            item.Name = name;
            Log.Information("Renamed collection {CollectionId}", item.Id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to rename collection {CollectionId}", item.Id);
            ListOutcome = Outcome.Failed(_localization.GetString("CollMgr_RenameFailed"));
        }
    }

    /// <summary>
    /// Asks where a collection should go and moves it there, to the end of its new siblings,
    /// where the collection service puts it too.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task MoveCollectionAsync(CollectionDisplayItem? item)
    {
        if (item is null || AskForDestinationAsync is null ||
            await AskForDestinationAsync(new CollectionMoveRequest(item.Name, DestinationsFor(item))) is not { } destination)
        {
            return;
        }

        item.Outcome = null;

        try
        {
            await _collectionService.MoveCollectionAsync(item.Id, destination.ParentId);

            var oldSiblings = FindParentCollection(item.Id)?.Children ?? Collections;
            oldSiblings.Remove(item);
            item.ParentCollectionId = destination.ParentId;

            if (destination.ParentId is null)
            {
                Collections.Add(item);
            }
            else if (FindCollectionById(destination.ParentId.Value) is { } parent)
            {
                parent.Children.Add(item);
            }
            else
            {
                // The destination left the list in the meantime; show the stored tree.
                await LoadCollectionsAsync();
            }

            NotifyCollectionsChanged();
            Log.Information("Moved collection {CollectionId} under {ParentId}",
                item.Id, destination.ParentId?.ToString() ?? "the top level");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to move collection {CollectionId}", item.Id);
            item.Outcome = Outcome.Failed(_localization.GetString("CollMgr_MoveFailed"));
        }
    }

    /// <summary>
    /// The places a collection can move to. The list shows two levels, so it can go to the top
    /// level or into another top-level collection, and only one without sub-collections of its
    /// own can become a sub-collection: its children would otherwise sink to a third level the
    /// list does not show.
    /// </summary>
    private List<CollectionMoveDestination> DestinationsFor(CollectionDisplayItem item)
    {
        var destinations = new List<CollectionMoveDestination>();
        if (item.ParentCollectionId is not null)
        {
            destinations.Add(new CollectionMoveDestination(null, _localization.GetString("CollMgr_MoveToTopLevel")));
        }

        if (item.Children.Count == 0)
        {
            destinations.AddRange(Collections
                .Where(candidate => candidate.Id != item.Id && candidate.Id != item.ParentCollectionId)
                .Select(candidate => new CollectionMoveDestination(candidate.Id, candidate.Name)));
        }

        return destinations;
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
        var confirmed = await new ConfirmationRequest(
            _localization.GetString("CollMgr_DeleteConfirmTitle"),
            _localization.GetString("CollMgr_DeleteConfirmMessage", name),
            _localization.GetString("CollMgr_DeleteConfirmButton"),
            _localization.GetString("CollMgr_ConfirmCancelButton")).IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed)
        {
            Log.Information("Delete of collection {CollectionId} was not confirmed", id);
            return;
        }

        ListOutcome = null;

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
                NotifyCollectionsChanged();

                // If the deleted collection was selected, clear selection
                if (SelectedCollection?.Id == id)
                {
                    await OpenAsync(null);
                }

                Log.Information("Collection deleted: {CollectionId}", id);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete collection: {CollectionId}", id);
            ListOutcome = Outcome.Failed(_localization.GetString("CollMgr_DeleteFailed"));
        }
    }

    /// <summary>Opens a collection; one opened while the last is still being read takes its place.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SelectCollectionAsync(CollectionDisplayItem? collection)
    {
        if (collection is not null)
        {
            await OpenAsync(collection);
        }
    }

    private async Task OpenAsync(CollectionDisplayItem? collection)
    {
        SelectedCollection = collection;
        SelectedCollectionDocuments.Clear();
        IsOpenCollectionEmpty = false;
        if (collection is not null)
        {
            await LoadCollectionDocumentsAsync(collection);
        }
    }

    /// <summary>The file types the Add Documents picker offers, the same as the Knowledge Vault's.</summary>
    public IReadOnlyList<string> GetImportFileTypes() =>
        KnowledgeVaultViewModel.ToPickerFileTypes(_documentService.GetSupportedExtensions());

    /// <summary>
    /// Adds files to the open collection. The file picker lives in the code-behind, which passes
    /// the picked paths here. Files new to the vault are imported and added; for a file whose
    /// content is already in the vault that document is added.
    /// </summary>
    [RelayCommand]
    private async Task AddFilesToCollectionAsync(IReadOnlyList<string>? filePaths)
    {
        if (SelectedCollection is not { } collection || filePaths is null || filePaths.Count == 0)
        {
            return;
        }

        Log.Information("Adding {Count} file(s) to collection: {CollectionId}", filePaths.Count, collection.Id);
        collection.Outcome = Outcome.Working(_localization.GetString("CollMgr_AddingDocuments"));

        Outcome result;
        try
        {
            result = await AddFilesAsync(collection.Id, filePaths);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to add documents to collection {CollectionId}", collection.Id);
            result = Outcome.Failed(_localization.GetString("CollMgr_AddDocumentsFailed"));
        }

        // Reading the list again in the meantime has replaced its rows
        (FindCollectionById(collection.Id) ?? collection).Outcome = result;
    }

    private async Task<Outcome> AddFilesAsync(long collectionId, IReadOnlyList<string> filePaths)
    {
        var report = await _documentService.ImportFilesWithReportAsync(filePaths);
        var problems = report.Failed.Select(failure => DocumentImportText.Problem(_localization, failure)).ToList();
        var added = 0;
        var alreadyThere = 0;

        // New documents and the existing documents duplicates matched both go into the
        // collection; the service says which of them were members already.
        var documents = report.Imported
            .Select(document => (document.FilePath, DocumentId: document.Id))
            .Concat(report.Duplicates.Select(duplicate => (duplicate.FilePath, DocumentId: duplicate.ExistingDocumentId)));

        foreach (var (filePath, documentId) in documents)
        {
            try
            {
                if (await _collectionService.AddDocumentToCollectionAsync(documentId, collectionId))
                {
                    added++;
                }
                else
                {
                    alreadyThere++;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to add document {DocumentId} to collection {CollectionId}", documentId, collectionId);
                problems.Add(DocumentImportText.Problem(
                    _localization, filePath, _localization.GetString("CollMgr_NotAddedReason")));
            }
        }

        Log.Information(
            "Add to collection {CollectionId}: {Added} added, {AlreadyThere} already in it, {Failed} failed",
            collectionId, added, alreadyThere, problems.Count);

        if (SelectedCollection is { } open && open.Id == collectionId && await LoadCollectionDocumentsAsync(open))
        {
            open.DocumentCount = SelectedCollectionDocuments.Count;
        }
        else if (FindCollectionById(collectionId) is { } listed)
        {
            listed.DocumentCount += added;
        }

        return DocumentImportText.Describe(
            _localization,
            done: added > 0 ? _localization.GetString("CollMgr_DocumentsAdded", added) : null,
            alreadyThere: alreadyThere > 0 ? _localization.GetString("CollMgr_AlreadyThereCount", alreadyThere) : null,
            withoutText: report.ExtractionFailedCount,
            notDone: _localization.GetString("CollMgr_NotAdded", problems.Count),
            problems);
    }

    [RelayCommand]
    private async Task RemoveDocumentFromCollectionAsync(long docId)
    {
        if (SelectedCollection is not { } collection) return;

        Log.Information("Remove document {DocumentId} from collection {CollectionId}", docId, collection.Id);
        collection.Outcome = null;

        try
        {
            await _collectionService.RemoveDocumentFromCollectionAsync(docId, collection.Id);
            collection.DocumentCount = Math.Max(0, collection.DocumentCount - 1);
            if (ReferenceEquals(collection, SelectedCollection) &&
                SelectedCollectionDocuments.FirstOrDefault(document => document.Id == docId) is { } row)
            {
                SelectedCollectionDocuments.Remove(row);
                IsOpenCollectionEmpty = SelectedCollectionDocuments.Count == 0;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to remove document {DocumentId} from collection {CollectionId}", docId, collection.Id);
            collection.Outcome = Outcome.Failed(_localization.GetString("CollMgr_RemoveDocumentFailed"));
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
            ClearSelection();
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

    private void ClearSelection()
    {
        SelectedCollectionIds.Clear();
        SetSelectionFlags(Collections, isSelected: false);
        SelectedCount = 0;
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
        var confirmed = await new ConfirmationRequest(
            _localization.GetString("CollMgr_BulkDeleteConfirmTitle"),
            _localization.GetString("CollMgr_BulkDeleteConfirmMessage", count),
            _localization.GetString("CollMgr_DeleteConfirmButton"),
            _localization.GetString("CollMgr_ConfirmCancelButton")).IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed)
        {
            Log.Information("Bulk delete of {Count} collections was not confirmed", count);
            return;
        }

        Log.Information("Bulk deleting {Count} collections", count);
        ListOutcome = null;
        IsLoading = true;

        try
        {
            foreach (var id in SelectedCollectionIds.ToList())
            {
                await _collectionService.DeleteCollectionAsync(id);
            }

            Log.Information("Bulk deleted {Count} collections", count);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Bulk delete collections failed");
            ListOutcome = Outcome.Failed(_localization.GetString("CollMgr_BulkDeleteFailed"));
        }

        // Those deleted before one failed are gone as well, so the list is read again either way
        await LoadCollectionsAsync();
        ClearSelection();
        IsMultiSelectMode = false;
        IsLoading = false;
    }

    // ===============================================================
    // PRIVATE HELPERS
    // ===============================================================

    /// <summary>
    /// Reads the open collection's documents. When they cannot be read, the rows on screen stay
    /// and the collection says so.
    /// </summary>
    /// <returns>Whether the rows on screen are this collection's documents.</returns>
    private async Task<bool> LoadCollectionDocumentsAsync(CollectionDisplayItem collection)
    {
        IReadOnlyList<DocumentEntity> documents;
        try
        {
            documents = await _collectionService.GetDocumentsInCollectionAsync(collection.Id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load the documents of collection {CollectionId}", collection.Id);
            collection.Outcome = Outcome.Failed(_localization.GetString("CollMgr_DocumentsLoadFailed"));
            return false;
        }

        // Another collection was opened in the meantime
        if (!ReferenceEquals(collection, SelectedCollection))
        {
            return false;
        }

        SelectedCollectionDocuments.Clear();
        foreach (var document in documents)
        {
            SelectedCollectionDocuments.Add(new DocumentDisplayItem
            {
                Id = document.Id,
                FileName = document.FileName,
                FilePath = document.FilePath,
                FileType = document.FileType,
                FileSizeFormatted = FormatHelper.FormatBytes(document.FileSizeBytes),
                ImportedAtFormatted = FormatHelper.TimeAgoWithMonths(document.ImportedAt),
                ChunkCount = document.ChunkCount,
                WordCount = document.WordCount,
                PageCount = document.PageCount,
                IndexingStatus = document.IndexingStatus,
                Tags = new ObservableCollection<string>()
            });
        }

        IsOpenCollectionEmpty = documents.Count == 0;
        return true;
    }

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

    // ===============================================================
    // DISPOSAL
    // ===============================================================

    public void Dispose()
    {
        Log.Debug("CollectionManagerViewModel disposed");
    }
}

/// <summary>A collection that is to be moved, by name, and the places it can go. There may be none.</summary>
public sealed record CollectionMoveRequest(string Name, IReadOnlyList<CollectionMoveDestination> Destinations);

/// <summary>
/// A place a collection can move to: a top-level collection (its id), or the top level itself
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
    private Outcome? _outcome;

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

    /// <summary>How the last thing done with this collection went, when there is something to say about it.</summary>
    public Outcome? Outcome
    {
        get => _outcome;
        set => SetProperty(ref _outcome, value);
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
