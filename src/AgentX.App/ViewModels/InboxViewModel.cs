using System.Collections.ObjectModel;
using AgentX.App.Services;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class InboxViewModel : ObservableObject
{
    private readonly IOperationsDrillInService? _operationsDrillInService;
    private readonly IInboxService _inboxService;
    private readonly ILocalizationService _localization;

    // -- Page State -------------------------------------------
    [ObservableProperty] private bool _isLoading;

    /// <summary>True while previews are being generated, which can be stopped.</summary>
    [ObservableProperty] private bool _isGeneratingPreviews;

    /// <summary>How the last action on the inbox ended, or why the list could not be read.</summary>
    [ObservableProperty] private Outcome? _outcome;

    /// <summary>True when the list was read and nothing is in it.</summary>
    [ObservableProperty] private bool _isEmpty;

    [ObservableProperty] private string _statusFilter = "pending";

    // -- Inbox Items ------------------------------------------
    public ObservableCollection<InboxDisplayItem> InboxItems { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptAllCommand))]
    private int _pendingCount;

    /// <summary>How many items were accepted or rejected and still stand in the list.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(DeleteDecidedCommand))] private int _decidedCount;

    /// <summary>Asks the user before entries are deleted; the page shows the dialog.</summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    [ObservableProperty] private long _focusedInboxItemId;
    [ObservableProperty] private string _focusedInboxSourceLabel = string.Empty;

    /// <summary>The collection that accepted items go into.</summary>
    public CollectionPicker TargetCollection { get; }

    // -- Filter Options ---------------------------------------
    /// <summary>
    /// The STATUS list: each filter's value (what <see cref="StatusFilter"/> and the inbox
    /// service use) and the name shown for it in the user's language.
    /// </summary>
    public IReadOnlyList<FilterChoice> StatusFilters { get; }

    public InboxViewModel(
        IInboxService inboxService,
        ICollectionService collectionService,
        ILocalizationService localization,
        IOperationsDrillInService? operationsDrillInService = null)
    {
        _inboxService = inboxService;
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        TargetCollection = new CollectionPicker(collectionService, localization.GetString("Inbox_AsSuggested"));
        _operationsDrillInService = operationsDrillInService;

        StatusFilters = new[] { "pending", "accepted", "rejected", "deferred", "all" }
            .Select(value => new FilterChoice(value, DescribeStatus(value)))
            .ToList();
        MarkSelectedFilter();
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        if (!IsGeneratingPreviews)
        {
            Outcome = null;
        }

        try
        {
            await TargetCollection.LoadAsync();
            if (await LoadInboxItemsAsync())
            {
                await ApplyPendingOperationsRequestAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize InboxViewModel");
            Outcome = Outcome.Failed(_localization.GetString("Inbox_LoadFailed"));
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Reads the list again. False, with <see cref="Outcome"/> saying so, when it could not be read.</summary>
    private async Task<bool> LoadInboxItemsAsync()
    {
        try
        {
            var filter = StatusFilter == "all" ? null : StatusFilter;
            var items = await _inboxService.GetAllItemsAsync(filter, take: int.MaxValue);

            InboxItems.Clear();
            foreach (var item in items)
            {
                InboxItems.Add(new InboxDisplayItem
                {
                    Id = item.Id,
                    FileName = item.FileName,
                    FilePath = item.FilePath,
                    FileTypeText = item.SourceType == "browser-extension"
                        ? string.Empty
                        : FileTypeHelper.GetLabel(Path.GetExtension(item.FileName)),
                    FileSizeBytes = item.FileSizeBytes,
                    Status = item.Status,
                    StatusLabel = DescribeStatus(item.Status),
                    Preview = item.Preview ?? string.Empty,
                    SuggestedCollectionName = item.SuggestedCollectionName ?? string.Empty,
                    SuggestedTags = string.Join(", ", (item.SuggestedTags ?? string.Empty).Split(
                        ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
                    AddedAt = item.AddedAt,
                    HasPreview = !string.IsNullOrEmpty(item.Preview),
                    SourceType = item.SourceType ?? string.Empty,
                    SourceUrl = item.SourceUrl ?? string.Empty,
                    IsBrowserClip = item.SourceType == "browser-extension",
                    IsFocused = false
                });
            }

            ReapplyFocusedInboxItem();
            IsEmpty = InboxItems.Count == 0;

            var counts = await _inboxService.GetStatusCountsAsync();
            foreach (var option in StatusFilters)
            {
                option.Count = option.Value == "all" ? counts.Values.Sum() : counts.GetValueOrDefault(option.Value);
            }

            PendingCount = counts.GetValueOrDefault("pending");
            DecidedCount = counts.GetValueOrDefault("accepted") + counts.GetValueOrDefault("rejected");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load inbox items");
            IsEmpty = false;
            Outcome = Outcome.Failed(_localization.GetString("Inbox_LoadFailed"));
            return false;
        }
    }

    private async Task ApplyPendingOperationsRequestAsync()
    {
        var request = _operationsDrillInService?.ConsumePendingInboxRequest();
        if (request is null)
        {
            return;
        }

        var focusedItem = InboxItems.FirstOrDefault(item => item.Id == request.ItemId);
        if (focusedItem is null && StatusFilter != "all")
        {
            StatusFilter = "all";
            await LoadInboxItemsAsync();
            focusedItem = InboxItems.FirstOrDefault(item => item.Id == request.ItemId);
        }

        if (focusedItem is null)
        {
            Outcome = Outcome.Stopped(_localization.GetString("Inbox_RequestedItemGone"));
            return;
        }

        FocusedInboxItemId = request.ItemId;
        FocusedInboxSourceLabel = request.SourceLabel;
        foreach (var item in InboxItems)
        {
            item.IsFocused = item.Id == request.ItemId;
        }

        var currentIndex = InboxItems.IndexOf(focusedItem);
        if (currentIndex > 0)
        {
            InboxItems.Move(currentIndex, 0);
        }
    }

    private void ReapplyFocusedInboxItem()
    {
        if (FocusedInboxItemId <= 0 || string.IsNullOrWhiteSpace(FocusedInboxSourceLabel))
        {
            ClearInboxItemFocus();
            return;
        }

        var focusedItem = InboxItems.FirstOrDefault(item => item.Id == FocusedInboxItemId);
        if (focusedItem is null)
        {
            ClearFocusedInboxLanding();
            return;
        }

        foreach (var item in InboxItems)
        {
            item.IsFocused = item.Id == FocusedInboxItemId;
        }

        var currentIndex = InboxItems.IndexOf(focusedItem);
        if (currentIndex > 0)
        {
            InboxItems.Move(currentIndex, 0);
        }
    }

    private void ClearInboxItemFocus()
    {
        foreach (var item in InboxItems)
        {
            item.IsFocused = false;
        }
    }

    private void ClearFocusedInboxLanding()
    {
        FocusedInboxItemId = 0;
        FocusedInboxSourceLabel = string.Empty;
        ClearInboxItemFocus();
    }

    [RelayCommand]
    private async Task FilterByStatusAsync(string status)
    {
        StatusFilter = status;
        Outcome = null;
        await LoadInboxItemsAsync();
    }

    [RelayCommand]
    private Task AcceptItemAsync(long itemId)
    {
        var name = NameOf(itemId);
        return ActAsync(
            async () =>
            {
                var result = await _inboxService.AcceptItemAsync(itemId, TargetCollection.SelectedId);
                if (itemId == FocusedInboxItemId)
                {
                    ClearFocusedInboxLanding();
                }

                return Outcome.Done(_localization.GetString("Inbox_ItemAccepted", name), DescribeAccepted(result.Outcome));
            },
            ex => ex is FileNotFoundException
                ? _localization.GetString("Inbox_AcceptFileGone", name)
                : _localization.GetString("Inbox_AcceptFailed", name));
    }

    [RelayCommand]
    private Task RejectItemAsync(long itemId)
    {
        var name = NameOf(itemId);
        return ActAsync(
            async () =>
            {
                await _inboxService.RejectItemAsync(itemId);
                return Outcome.Done(_localization.GetString("Inbox_ItemRejected", name));
            },
            _ => _localization.GetString("Inbox_RejectFailed", name));
    }

    [RelayCommand]
    private Task DeferItemAsync(long itemId)
    {
        var name = NameOf(itemId);
        return ActAsync(
            async () =>
            {
                await _inboxService.DeferItemAsync(itemId);
                return Outcome.Done(_localization.GetString("Inbox_ItemDeferred", name));
            },
            _ => _localization.GetString("Inbox_DeferFailed", name));
    }

    private bool HasPendingItems => PendingCount > 0;

    [RelayCommand(CanExecute = nameof(HasPendingItems))]
    private Task AcceptAllAsync() => ActAsync(
        async () => DescribeBatchAccept(await _inboxService.AcceptAllPendingAsync()),
        _ => _localization.GetString("Inbox_AcceptAllFailed"));

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task GeneratePreviewsAsync(CancellationToken ct)
    {
        IsGeneratingPreviews = true;
        Outcome = Outcome.Working(_localization.GetString("Inbox_GeneratingPreviews"));

        try
        {
            var run = await _inboxService.GenerateAllPreviewsAsync(ct);
            if (await LoadInboxItemsAsync())
            {
                Outcome = InboxPreviewText.Describe(run, _localization);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The previews made before the stop are kept.
            if (await LoadInboxItemsAsync())
            {
                Outcome = Outcome.Stopped(_localization.GetString("Inbox_PreviewsCancelled"));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to generate previews");
            Outcome = Outcome.Failed(_localization.GetString("Inbox_PreviewsFailed"));
        }
        finally
        {
            IsGeneratingPreviews = false;
        }
    }

    private bool HasDecidedItems => DecidedCount > 0;

    /// <summary>
    /// Deletes the entries of all accepted and rejected items once the user confirms. Documents
    /// that were imported stay in the vault.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasDecidedItems))]
    private async Task DeleteDecidedAsync()
    {
        var count = DecidedCount;
        var confirmed = await new ConfirmationRequest(
            _localization.GetString("Inbox_DeleteDecidedTitle"),
            _localization.GetString("Inbox_DeleteDecidedMessage", count),
            _localization.GetString("CollMgr_DeleteConfirmButton"),
            _localization.GetString("CollMgr_ConfirmCancelButton")).IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed)
        {
            return;
        }

        await ActAsync(
            async () =>
            {
                await _inboxService.DeleteProcessedItemsAsync();
                return Outcome.Done(_localization.GetString("Inbox_DecidedDeleted", count));
            },
            _ => _localization.GetString("Inbox_DeleteDecidedFailed"));
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Outcome = null;
        await LoadInboxItemsAsync();
    }

    /// <summary>Carries out an action, reads the list again and says how the action ended.</summary>
    private async Task ActAsync(Func<Task<Outcome>> action, Func<Exception, string> describeFailure)
    {
        Outcome = null;
        try
        {
            var outcome = await action();
            if (await LoadInboxItemsAsync())
            {
                Outcome = outcome;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "An inbox action failed");
            Outcome = Outcome.Failed(describeFailure(ex));
        }
    }

    private string NameOf(long itemId) =>
        InboxItems.FirstOrDefault(item => item.Id == itemId)?.FileName ?? string.Empty;

    [RelayCommand]
    private void DismissFocusedInboxLanding() => ClearFocusedInboxLanding();

    /// <summary>
    /// The name shown for an inbox status, or for the "all" filter, in the user's language.
    /// A status this page does not know is shown as it is stored.
    /// </summary>
    internal string DescribeStatus(string status) => status switch
    {
        "pending" => _localization.GetString("Inbox_StatusPending"),
        "accepted" => _localization.GetString("Inbox_StatusAccepted"),
        "rejected" => _localization.GetString("Inbox_StatusRejected"),
        "deferred" => _localization.GetString("Inbox_StatusDeferred"),
        "all" => _localization.GetString("Inbox_StatusAll"),
        _ => status,
    };

    private string DescribeAccepted(InboxAcceptOutcome outcome) => outcome switch
    {
        InboxAcceptOutcome.Imported => _localization.GetString("Inbox_AcceptedQueued"),
        InboxAcceptOutcome.AlreadyInVault => _localization.GetString("Inbox_AcceptedLinked"),
        _ => _localization.GetString("Inbox_AlreadyAccepted"),
    };

    /// <summary>Counts what was imported and linked, and what is still waiting.</summary>
    private Outcome DescribeBatchAccept(InboxBatchAcceptResult result)
    {
        var accepted = _localization.GetString("Inbox_AcceptedCount", result.Accepted);
        if (result.AlreadyInVault > 0)
        {
            accepted = _localization.GetString("Inbox_AcceptedWithVault", accepted, result.AlreadyInVault);
        }

        if (result.Failed == 0)
        {
            return Outcome.Done(accepted);
        }

        var waiting = _localization.GetString("Inbox_NotAccepted", result.Failed);
        return result.Accepted == 0 ? Outcome.Failed(waiting) : Outcome.Partly(accepted, waiting);
    }

    partial void OnStatusFilterChanged(string value) => MarkSelectedFilter();

    private void MarkSelectedFilter()
    {
        foreach (var option in StatusFilters)
        {
            option.IsSelected = option.Value == StatusFilter;
        }
    }
}

public partial class InboxDisplayItem : ObservableObject
{
    /// <summary>"PDF"; empty for a web clip, which says that it is one.</summary>
    public string FileTypeText { get; init; } = string.Empty;

    [ObservableProperty] private long _id;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private long _fileSizeBytes;
    [ObservableProperty] private string _status = "pending";
    [ObservableProperty] private string _statusLabel = string.Empty;
    [ObservableProperty] private string _preview = string.Empty;
    [ObservableProperty] private string _suggestedCollectionName = string.Empty;
    [ObservableProperty] private string _suggestedTags = string.Empty;
    [ObservableProperty] private DateTime _addedAt;
    [ObservableProperty] private bool _hasPreview;
    [ObservableProperty] private string _sourceType = string.Empty;
    [ObservableProperty] private string _sourceUrl = string.Empty;
    [ObservableProperty] private bool _isBrowserClip;
    [ObservableProperty] private bool _isFocused;
}
