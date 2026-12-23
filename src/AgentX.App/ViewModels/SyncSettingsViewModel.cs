using System.Collections.ObjectModel;
using System.Globalization;
using AgentX.App.Services;
using AgentX.App.ViewModels.Sync;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Sync.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The Collaborative Sync page: where the shared folder is, what is synced and when, a pass on
/// demand, and what the passes did.
/// <para>
/// The folder, the key, the interval and the scope take effect when they are saved; the switch takes
/// effect at once. Passes also run in the background, and the loop belongs to the service and outlives
/// the page, so the page follows <see cref="ISyncService.StatusChanged"/> while it is open.
/// </para>
/// </summary>
public partial class SyncSettingsViewModel : ObservableObject
{
    private const int HistoryLength = 50;
    private const int AllDataIndex = 0;
    private const int SelectedCollectionsIndex = 1;
    private static readonly TimeSpan PassTimeLimit = TimeSpan.FromMinutes(10);

    /// <summary>The minutes behind each entry of <see cref="IntervalOptions"/>.</summary>
    private static readonly int[] IntervalMinutes = [5, 15, 30, 60, 120];

    private readonly ISyncService _syncService;
    private readonly ICollectionService _collectionService;
    private readonly ILocalizationService _localization;
    private readonly IOperationsDrillInService? _operationsDrillInService;

    private SyncChoices _saved;
    private SynchronizationContext? _uiContext;
    private bool _isFollowing;
    private bool _applyingAutoSyncState;

    // ---- What the page can show ----

    /// <summary>True once the settings have been read. Until then nothing about them is claimed.</summary>
    [ObservableProperty] private bool _isReady;

    /// <summary>True when a folder and a key are saved, which is what a pass needs.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
    private bool _isConfigured;

    /// <summary>True while a pass runs, whoever started it.</summary>
    [ObservableProperty] private bool _isSyncing;

    /// <summary>How the last pass ended, or why the settings could not be read.</summary>
    [ObservableProperty] private Outcome? _syncOutcome;

    /// <summary>How the last save ended, or what is still missing for one.</summary>
    [ObservableProperty] private Outcome? _saveOutcome;

    /// <summary>Why the switch did not do what it was moved to.</summary>
    [ObservableProperty] private Outcome? _autoSyncOutcome;

    /// <summary>Why the history could not be read, or that the entry asked for is gone.</summary>
    [ObservableProperty] private Outcome? _historyOutcome;

    // ---- Settings ----

    /// <summary>The folder every installation can reach: a network share, a cloud folder, a USB drive.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveConfigurationCommand))]
    private string _syncFolderPath = string.Empty;

    /// <summary>The passphrase the files in the folder are encrypted with.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveConfigurationCommand))]
    private string _encryptionKey = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveConfigurationCommand))]
    private int _selectedIntervalIndex = NearestIntervalIndex(new SyncConfiguration().SyncIntervalMinutes);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveConfigurationCommand))]
    [NotifyPropertyChangedFor(nameof(ShowSelectedCollectionsPicker))]
    private int _selectedSyncScopeIndex = AllDataIndex;

    /// <summary>The switch. Moving it starts or stops the background loop; see <see cref="AutoSyncChange"/>.</summary>
    [ObservableProperty] private bool _autoSyncEnabled;

    public IReadOnlyList<string> IntervalOptions { get; }

    public IReadOnlyList<string> SyncScopeOptions { get; }

    public ObservableCollection<SyncCollectionSelectionItem> AvailableCollections { get; } = [];

    public bool ShowSelectedCollectionsPicker => SelectedSyncScopeIndex == SelectedCollectionsIndex;

    public bool HasAvailableCollections => AvailableCollections.Count > 0;

    public string SelectedCollectionSummary => _localization.GetString(
        "Sync_CollectionsSelected", AvailableCollections.Count(collection => collection.IsSelected));

    // ---- Figures and history ----

    [ObservableProperty] private string _lastSyncAt;

    /// <summary>Local changes that were sent and that no other installation has confirmed yet.</summary>
    [ObservableProperty] private int _pendingChanges;

    /// <summary>How long the last pass took, or empty before the first one.</summary>
    [ObservableProperty] private string _lastSyncDuration = string.Empty;

    /// <summary>The passes that ran, newest first.</summary>
    public ObservableCollection<SyncHistoryItem> SyncHistory { get; } = [];

    public bool HasSyncHistory => SyncHistory.Count > 0;

    [ObservableProperty] private long _focusedSyncLogId;
    [ObservableProperty] private string _focusedSyncSourceLabel = string.Empty;

    public SyncSettingsViewModel(
        ISyncService syncService,
        ICollectionService collectionService,
        ILocalizationService localization,
        IOperationsDrillInService? operationsDrillInService = null)
    {
        _syncService = syncService;
        _collectionService = collectionService;
        _localization = localization;
        _operationsDrillInService = operationsDrillInService;

        _lastSyncAt = _localization.GetString("Sync_LastSyncNever");
        IntervalOptions =
        [
            _localization.GetString("Sync_IntervalEvery5Minutes"),
            _localization.GetString("Sync_IntervalEvery15Minutes"),
            _localization.GetString("Sync_IntervalEvery30Minutes"),
            _localization.GetString("Sync_IntervalEveryHour"),
            _localization.GetString("Sync_IntervalEvery2Hours"),
        ];
        SyncScopeOptions =
        [
            _localization.GetString("Sync_ScopeAll"),
            _localization.GetString("Sync_ScopeSelectedCollections"),
        ];

        _saved = CurrentChoices;
    }

    /// <summary>
    /// Reads the settings, the state and the history, and follows the service from here on. Called each
    /// time the page is shown; edits that were not saved on an earlier visit are kept.
    /// </summary>
    public async Task InitializeAsync()
    {
        StartFollowing();
        SyncOutcome = null;
        SaveOutcome = null;
        AutoSyncOutcome = null;

        try
        {
            if (!HasChanges)
            {
                await LoadSettingsAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The sync settings could not be read");
            IsReady = false;
            SyncOutcome = Outcome.Failed(_localization.GetString("Sync_LoadFailed"));
            return;
        }

        ShowStatus(_syncService.Status);
        SyncOutcome = DescribeState(_syncService.Status);
        await LoadHistoryAsync();
        IsReady = true;
    }

    private async Task LoadSettingsAsync()
    {
        var stored = await _syncService.GetConfigurationAsync();
        var settings = stored ?? new SyncConfiguration();

        SyncFolderPath = settings.SyncFolderPath ?? string.Empty;
        EncryptionKey = settings.EncryptionKey ?? string.Empty;
        SelectedIntervalIndex = NearestIntervalIndex(settings.SyncIntervalMinutes);
        SelectedSyncScopeIndex = settings.SyncScope == SyncScope.SelectedCollections ? SelectedCollectionsIndex : AllDataIndex;
        ShowAutoSync(settings.AutoSyncEnabled);
        await LoadCollectionsAsync(ParseIds(settings.SelectedCollectionIds));

        _saved = CurrentChoices;
        IsConfigured = IsComplete(stored);
        SaveConfigurationCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadCollectionsAsync(IReadOnlySet<long> selected)
    {
        var collections = await _collectionService.GetAllCollectionsAsync();

        AvailableCollections.Clear();
        foreach (var (collection, name) in CollectionPicker.Named(collections))
        {
            AvailableCollections.Add(new SyncCollectionSelectionItem(
                collection.Id,
                name,
                _localization.GetString("Dash_CollectionDocs", collection.DocumentCount),
                selected.Contains(collection.Id),
                OnCollectionSelectionChanged));
        }

        OnPropertyChanged(nameof(HasAvailableCollections));
        OnPropertyChanged(nameof(SelectedCollectionSummary));
    }

    private void OnCollectionSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCollectionSummary));
        SaveConfigurationCommand.NotifyCanExecuteChanged();
    }

    // ---- Saving ----

    /// <summary>What the page holds, in the form it is compared and stored.</summary>
    private SyncChoices CurrentChoices => new(
        SyncFolderPath.Trim(),
        EncryptionKey,
        SelectedIntervalIndex,
        SelectedSyncScopeIndex,
        ShowSelectedCollectionsPicker
            ? string.Join(',', AvailableCollections
                .Where(collection => collection.IsSelected)
                .Select(collection => collection.Id.ToString(CultureInfo.InvariantCulture)))
            : string.Empty);

    private bool HasChanges => CurrentChoices != _saved;

    [RelayCommand(CanExecute = nameof(HasChanges))]
    private async Task SaveConfigurationAsync()
    {
        var choices = CurrentChoices;
        if (DescribeMissing(choices) is { } missing)
        {
            SaveOutcome = Outcome.Failed(missing);
            return;
        }

        SaveOutcome = null;
        AutoSyncOutcome = null;
        try
        {
            await _syncService.ConfigureAsync(new SyncConfiguration
            {
                SyncFolderPath = choices.FolderPath,
                EncryptionKey = choices.EncryptionKey,
                AutoSyncEnabled = AutoSyncEnabled,
                SyncIntervalMinutes = IntervalMinutes[choices.IntervalIndex],
                SyncScope = choices.ScopeIndex == SelectedCollectionsIndex ? SyncScope.SelectedCollections : SyncScope.All,
                SelectedCollectionIds = choices.CollectionIds.Length > 0 ? choices.CollectionIds : null,
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The sync settings could not be saved");
            SaveOutcome = Outcome.Failed(_localization.GetString("Sync_ConfigSaveFailed"));
            return;
        }

        SyncFolderPath = choices.FolderPath;
        _saved = choices;
        IsConfigured = true;
        SaveConfigurationCommand.NotifyCanExecuteChanged();
        SaveOutcome = Outcome.Done(_localization.GetString("Sync_ConfigSaved"));

        if (AutoSyncEnabled)
        {
            // The loop reads the interval when it starts, so it is started again.
            await RunLoopAsync(on: true);
        }
    }

    private string? DescribeMissing(SyncChoices choices)
    {
        if (choices.FolderPath.Length == 0)
        {
            return _localization.GetString("Sync_FolderRequired");
        }

        if (string.IsNullOrWhiteSpace(choices.EncryptionKey))
        {
            return _localization.GetString("Sync_KeyRequired");
        }

        return choices is { ScopeIndex: SelectedCollectionsIndex, CollectionIds.Length: 0 }
            ? _localization.GetString("Sync_SelectCollectionRequired")
            : null;
    }

    // ---- The switch ----

    /// <summary>
    /// The last move of the switch, still being carried out or done. Moves are carried out one after
    /// the other, so a switch moved twice in a row ends in the state it shows.
    /// </summary>
    internal Task AutoSyncChange { get; private set; } = Task.CompletedTask;

    partial void OnAutoSyncEnabledChanged(bool value)
    {
        if (!_applyingAutoSyncState)
        {
            AutoSyncChange = SwitchAutoSyncAsync(value, AutoSyncChange);
        }
    }

    /// <summary>
    /// Saves the state of the switch first, because the loop runs only while the saved settings say so
    /// and must not come back after a restart, then starts or stops the loop.
    /// </summary>
    private async Task SwitchAutoSyncAsync(bool on, Task previous)
    {
        await previous;
        AutoSyncOutcome = null;

        try
        {
            var stored = await _syncService.GetConfigurationAsync();
            if (on && !IsComplete(stored))
            {
                ShowAutoSync(false);
                AutoSyncOutcome = Outcome.Failed(_localization.GetString("Sync_SaveBeforeAutoSync"));
                return;
            }

            if (stored is not null && stored.AutoSyncEnabled != on)
            {
                stored.AutoSyncEnabled = on;
                await _syncService.ConfigureAsync(stored);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The automatic sync setting could not be saved");
            ShowAutoSyncFailure(on);
            return;
        }

        await RunLoopAsync(on);
    }

    /// <summary>Starts or stops the loop, and lets the switch show what the loop really does.</summary>
    private async Task RunLoopAsync(bool on)
    {
        try
        {
            await (on ? _syncService.StartAutoSyncAsync() : _syncService.StopAutoSyncAsync());
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The automatic sync loop could not be switched {State}", on ? "on" : "off");
        }

        if (_syncService.IsAutoSyncRunning != on)
        {
            ShowAutoSyncFailure(on);
        }
    }

    private void ShowAutoSyncFailure(bool on)
    {
        ShowAutoSync(_syncService.IsAutoSyncRunning);
        AutoSyncOutcome = Outcome.Failed(on
            ? _localization.GetString("Sync_AutoSyncNotStarted")
            : _localization.GetString("Sync_AutoSyncNotStopped"));
    }

    /// <summary>Shows a state on the switch without that counting as the user moving it.</summary>
    private void ShowAutoSync(bool on)
    {
        _applyingAutoSyncState = true;
        AutoSyncEnabled = on;
        _applyingAutoSyncState = false;
    }

    // ---- A pass ----

    [RelayCommand(CanExecute = nameof(IsConfigured))]
    private async Task SyncNowAsync()
    {
        IsSyncing = true;
        SyncOutcome = Outcome.Working(_localization.GetString("Sync_Running"));

        Outcome ended;
        using var limit = new CancellationTokenSource(PassTimeLimit);
        try
        {
            var result = await _syncService.SyncNowAsync(limit.Token);
            ended = SyncResultText.Describe(result, _localization);
            if (!result.HasProblems)
            {
                ClearFocusedSyncLanding();
            }
        }
        catch (OperationCanceledException)
        {
            Log.Warning("The sync was stopped after {Limit}", PassTimeLimit);
            ended = SyncResultText.TimedOut(_localization);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The sync failed");
            ended = SyncResultText.Failed(_localization);
        }

        ShowStatus(_syncService.Status);
        await LoadHistoryAsync();
        SyncOutcome = ended;
    }

    // ---- Following the service ----

    private void StartFollowing()
    {
        if (_isFollowing)
        {
            return;
        }

        _uiContext = SynchronizationContext.Current;
        _syncService.StatusChanged += OnServiceStatusChanged;
        _isFollowing = true;
    }

    /// <summary>
    /// Called when the page is left. The service lives as long as the app, so a page that kept
    /// listening would never be released.
    /// </summary>
    public void StopFollowing()
    {
        _syncService.StatusChanged -= OnServiceStatusChanged;
        _isFollowing = false;
    }

    /// <summary>Raised on the thread the pass runs on.</summary>
    private void OnServiceStatusChanged(SyncStatus status)
    {
        if (_uiContext is null)
        {
            _ = FollowAsync(status);
        }
        else
        {
            _uiContext.Post(_ => _ = FollowAsync(status), null);
        }
    }

    private async Task FollowAsync(SyncStatus status)
    {
        // A pass started here reports its own end, with what it did.
        if (!_isFollowing || SyncNowCommand.IsRunning)
        {
            return;
        }

        var wasSyncing = IsSyncing;
        ShowStatus(status);
        if (wasSyncing == IsSyncing)
        {
            return;
        }

        SyncOutcome = DescribeState(status);
        if (wasSyncing)
        {
            await LoadHistoryAsync();
        }
    }

    private void ShowStatus(SyncStatus status)
    {
        IsSyncing = status.SyncState == SyncState.Syncing;
        PendingChanges = status.PendingChanges;
        LastSyncAt = status.LastSyncAt is { } at
            ? FormatHelper.TimeAgoWithMonths(at)
            : _localization.GetString("Sync_LastSyncNever");
        LastSyncDuration = status.LastSyncDurationMs > 0
            ? FormatHelper.FormatDuration(status.LastSyncDurationMs)
            : string.Empty;
    }

    /// <summary>What a pass that was not started here is doing or left behind; null when all is well.</summary>
    private Outcome? DescribeState(SyncStatus status) => status.SyncState switch
    {
        SyncState.Syncing => Outcome.Working(_localization.GetString("Sync_Running")),
        SyncState.Error => Outcome.Failed(_localization.GetString("Sync_LastFailed")),
        _ => null,
    };

    // ---- History ----

    [RelayCommand]
    private async Task RefreshAsync()
    {
        ShowStatus(_syncService.Status);
        SyncOutcome = DescribeState(_syncService.Status);
        await LoadHistoryAsync();
    }

    private async Task LoadHistoryAsync()
    {
        HistoryOutcome = null;
        try
        {
            var history = await _syncService.GetSyncHistoryAsync(HistoryLength);
            SyncHistory.Clear();
            foreach (var entry in history)
            {
                SyncHistory.Add(Describe(entry));
            }

            ShowEntryOpenedFromOperations();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The sync history could not be read");
            SyncHistory.Clear();
            HistoryOutcome = Outcome.Failed(_localization.GetString("Sync_HistoryLoadFailed"));
        }

        OnPropertyChanged(nameof(HasSyncHistory));
    }

    private SyncHistoryItem Describe(SyncLogEntity entry)
    {
        // A pass that met conflicts is amber here as on Operations: it ran, and left something to check.
        var (tone, status) = !entry.IsSuccess
            ? ("failed", _localization.GetString("Sync_HistoryStatusFailed"))
            : entry.ConflictsDetected > 0
                ? ("warning", _localization.GetString("Ops_SyncPassConflicts", entry.ConflictsDetected))
                : ("success", _localization.GetString("Sync_HistoryStatusSuccess"));

        return new SyncHistoryItem
        {
            Id = entry.Id,
            StatusTone = tone,
            StatusText = status,
            DirectionText = entry.Direction.Equals("export", StringComparison.OrdinalIgnoreCase)
                ? _localization.GetString("Sync_HistoryDirectionExport")
                : _localization.GetString("Sync_HistoryDirectionImport"),
            ChangesApplied = entry.ChangesApplied,
            SyncedAgo = FormatHelper.TimeAgoWithMonths(entry.SyncedAt),
            SyncedAt = FormatHelper.DateAndTime(entry.SyncedAt),
            Duration = FormatHelper.FormatDuration(entry.DurationMs),
            ErrorMessage = entry.ErrorMessage ?? string.Empty,
        };
    }

    /// <summary>Marks the entry Operations sent the user to, and puts it first.</summary>
    private void ShowEntryOpenedFromOperations()
    {
        if (_operationsDrillInService?.ConsumePendingSyncRequest() is { SyncLogId: > 0 } request)
        {
            FocusedSyncLogId = request.SyncLogId;
            FocusedSyncSourceLabel = request.SourceLabel;
        }

        if (FocusedSyncLogId <= 0)
        {
            return;
        }

        var opened = SyncHistory.FirstOrDefault(item => item.Id == FocusedSyncLogId);
        if (opened is null)
        {
            ClearFocusedSyncLanding();
            HistoryOutcome = Outcome.Stopped(_localization.GetString("Sync_FocusedEntryMissing"));
            return;
        }

        opened.IsFocused = true;
        SyncHistory.Move(SyncHistory.IndexOf(opened), 0);
    }

    [RelayCommand]
    private void DismissFocusedSyncLanding() => ClearFocusedSyncLanding();

    private void ClearFocusedSyncLanding()
    {
        FocusedSyncLogId = 0;
        FocusedSyncSourceLabel = string.Empty;
        foreach (var item in SyncHistory)
        {
            item.IsFocused = false;
        }
    }

    // ---- Helpers ----

    private static bool IsComplete(SyncConfiguration? settings) =>
        settings is not null &&
        !string.IsNullOrWhiteSpace(settings.SyncFolderPath) &&
        !string.IsNullOrWhiteSpace(settings.EncryptionKey);

    /// <summary>Older versions stored any number of minutes; such a value shows as the nearest entry.</summary>
    private static int NearestIntervalIndex(int minutes) =>
        Array.IndexOf(IntervalMinutes, IntervalMinutes.MinBy(option => Math.Abs(option - minutes)));

    private static HashSet<long> ParseIds(string? list)
    {
        var ids = new HashSet<long>();
        foreach (var part in (list ?? string.Empty).Split(',', StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(part, CultureInfo.InvariantCulture, out var id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    private sealed record SyncChoices(
        string FolderPath,
        string EncryptionKey,
        int IntervalIndex,
        int ScopeIndex,
        string CollectionIds);
}

/// <summary>A collection the user can include when only selected collections are synced.</summary>
public sealed partial class SyncCollectionSelectionItem(
    long id, string name, string detailLabel, bool isSelected, Action selectionChanged) : ObservableObject
{
    public long Id { get; } = id;

    public string Name { get; } = name;

    /// <summary>The number of documents in it, as shown under the name.</summary>
    public string DetailLabel { get; } = detailLabel;

    [ObservableProperty] private bool _isSelected = isSelected;

    partial void OnIsSelectedChanged(bool value) => selectionChanged();
}
