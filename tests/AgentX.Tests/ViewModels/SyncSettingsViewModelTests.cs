using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Sync.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class SyncSettingsViewModelTests
{
    private const string Reason = "share offline";

    private readonly Mock<ISyncService> _syncService = new();
    private readonly Mock<ICollectionService> _collectionService = new();
    private readonly Mock<IOperationsDrillInService> _operationsDrillInService = new();
    private readonly List<string> _calls = [];

    private SyncConfiguration? _stored = Configured();
    private SyncStatus _status = new();
    private bool _isLoopRunning;

    public SyncSettingsViewModelTests()
    {
        _syncService.SetupGet(service => service.Status).Returns(() => _status);
        _syncService.SetupGet(service => service.IsAutoSyncRunning).Returns(() => _isLoopRunning);
        _syncService.Setup(service => service.GetConfigurationAsync()).ReturnsAsync(() => _stored);
        _syncService.Setup(service => service.ConfigureAsync(It.IsAny<SyncConfiguration>()))
            .Callback((SyncConfiguration settings) =>
            {
                _calls.Add($"save:{settings.AutoSyncEnabled}");
                _stored = settings;
            })
            .Returns(Task.CompletedTask);
        _syncService.Setup(service => service.StartAutoSyncAsync(It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                _calls.Add("start");
                _isLoopRunning = true;
            })
            .Returns(Task.CompletedTask);
        _syncService.Setup(service => service.StopAutoSyncAsync())
            .Callback(() =>
            {
                _calls.Add("stop");
                _isLoopRunning = false;
            })
            .Returns(Task.CompletedTask);
        HistoryIs();
        CollectionsAre();
    }

    // ---- Opening the page ----

    [Fact]
    public async Task Opening_shows_what_is_saved()
    {
        CollectionsAre((1, "Alpha"), (2, "Beta"), (3, "Gamma"));
        _stored!.SyncScope = SyncScope.SelectedCollections;
        _stored.SelectedCollectionIds = "2,3";
        _stored.SyncIntervalMinutes = 60;
        _stored.AutoSyncEnabled = true;

        var sut = await OpenAsync();

        sut.IsReady.Should().BeTrue();
        sut.IsConfigured.Should().BeTrue();
        sut.SyncFolderPath.Should().Be(@"C:\Sync");
        sut.IntervalOptions[sut.SelectedIntervalIndex].Should().Be("Every hour");
        sut.ShowSelectedCollectionsPicker.Should().BeTrue();
        sut.AvailableCollections.Where(collection => collection.IsSelected).Select(collection => collection.Id).Should().Equal(2, 3);
        sut.SelectedCollectionSummary.Should().Be("Collections selected: 2");
        sut.AutoSyncEnabled.Should().BeTrue();
        _calls.Should().BeEmpty("showing the saved state of the switch is not switching it");
    }

    [Fact]
    public async Task Settings_that_could_not_be_read_are_not_called_not_configured()
    {
        _syncService.Setup(service => service.GetConfigurationAsync()).ThrowsAsync(new IOException(Reason));

        var sut = await OpenAsync();

        sut.IsReady.Should().BeFalse("nothing is known about the settings");
        sut.SyncOutcome.Should().Be(Outcome.Failed(
            "The sync settings could not be loaded. Open this page again; the log has the reason."));
    }

    [Theory]
    [InlineData(5, "Every 5 minutes")]
    [InlineData(45, "Every 30 minutes")]
    [InlineData(600, "Every 2 hours")]
    public async Task A_stored_interval_that_is_not_offered_shows_as_the_nearest_one(int minutes, string shown)
    {
        _stored!.SyncIntervalMinutes = minutes;

        var sut = await OpenAsync();

        sut.IntervalOptions[sut.SelectedIntervalIndex].Should().Be(shown);
    }

    [Fact]
    public async Task Edits_that_were_not_saved_are_still_there_when_the_page_is_opened_again()
    {
        var sut = await OpenAsync();
        sut.SyncFolderPath = @"D:\Shared";

        sut.StopFollowing();
        await sut.InitializeAsync();

        sut.SyncFolderPath.Should().Be(@"D:\Shared");
    }

    // ---- Saving ----

    [Fact]
    public async Task Save_is_offered_only_while_something_differs_from_what_is_saved()
    {
        CollectionsAre((1, "Alpha"));
        var sut = await OpenAsync();
        sut.SaveConfigurationCommand.CanExecute(null).Should().BeFalse();

        sut.SelectedIntervalIndex = 0;
        sut.SaveConfigurationCommand.CanExecute(null).Should().BeTrue();

        await sut.SaveConfigurationCommand.ExecuteAsync(null);
        sut.SaveConfigurationCommand.CanExecute(null).Should().BeFalse();
        sut.SaveOutcome.Should().Be(Outcome.Done("Sync settings saved"));
        _stored!.SyncIntervalMinutes.Should().Be(5);
    }

    [Fact]
    public async Task Sync_now_is_offered_only_once_a_folder_and_a_key_are_saved()
    {
        _stored = null;
        var sut = await OpenAsync();
        sut.SyncFolderPath = @"C:\Sync";
        sut.EncryptionKey = "secret";

        sut.IsConfigured.Should().BeFalse("nothing has been saved yet");
        sut.SyncNowCommand.CanExecute(null).Should().BeFalse();

        await sut.SaveConfigurationCommand.ExecuteAsync(null);

        sut.IsConfigured.Should().BeTrue();
        sut.SyncNowCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Saving_stores_the_ticked_collections()
    {
        CollectionsAre((10, "Research"), (21, "Operations"));
        var sut = await OpenAsync();
        sut.SelectedSyncScopeIndex = 1;
        foreach (var collection in sut.AvailableCollections)
        {
            collection.IsSelected = true;
        }

        await sut.SaveConfigurationCommand.ExecuteAsync(null);

        _stored!.SyncScope.Should().Be(SyncScope.SelectedCollections);
        _stored.SelectedCollectionIds!.Split(',').Should().BeEquivalentTo("10", "21");
    }

    [Theory]
    [InlineData("", "secret", 0, "Choose a sync folder first.")]
    [InlineData(@"C:\Sync", " ", 0, "Enter an encryption key. It encrypts everything written to the sync folder.")]
    [InlineData(@"C:\Sync", "secret", 1, "Select at least one collection, or set the scope to all data.")]
    public async Task What_is_missing_is_said_and_nothing_is_saved(string folder, string key, int scope, string message)
    {
        _stored = null;
        var sut = await OpenAsync();
        sut.SelectedIntervalIndex = 0;
        sut.SyncFolderPath = folder;
        sut.EncryptionKey = key;
        sut.SelectedSyncScopeIndex = scope;

        await sut.SaveConfigurationCommand.ExecuteAsync(null);

        sut.SaveOutcome.Should().Be(Outcome.Failed(message));
        _calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_save_that_fails_says_so_without_the_programs_reason()
    {
        var sut = await OpenAsync();
        _syncService.Setup(service => service.ConfigureAsync(It.IsAny<SyncConfiguration>())).ThrowsAsync(new IOException(Reason));
        sut.SyncFolderPath = @"D:\Shared";

        await sut.SaveConfigurationCommand.ExecuteAsync(null);

        sut.SaveOutcome.Should().Be(Outcome.Failed("The sync settings were not saved. Try again; the log has the reason."));
        sut.SaveConfigurationCommand.CanExecute(null).Should().BeTrue("the edit is still unsaved");
    }

    [Fact]
    public async Task Saving_while_the_loop_runs_starts_it_again_with_the_new_settings()
    {
        _stored!.AutoSyncEnabled = true;
        _isLoopRunning = true;
        var sut = await OpenAsync();
        sut.SelectedIntervalIndex = 0;

        await sut.SaveConfigurationCommand.ExecuteAsync(null);

        _calls.Should().Equal("save:True", "start");
    }

    // ---- The switch ----

    [Fact]
    public async Task Switching_on_is_saved_before_the_loop_starts()
    {
        // The loop runs only while the saved settings say so.
        var sut = await OpenAsync();

        sut.AutoSyncEnabled = true;
        await sut.AutoSyncChange;

        _calls.Should().Equal("save:True", "start");
        sut.AutoSyncEnabled.Should().BeTrue();
        sut.AutoSyncOutcome.Should().BeNull("the switch shows its own state");
    }

    [Fact]
    public async Task Switching_off_is_saved_so_it_stays_off_after_a_restart()
    {
        _stored!.AutoSyncEnabled = true;
        _isLoopRunning = true;
        var sut = await OpenAsync();

        sut.AutoSyncEnabled = false;
        await sut.AutoSyncChange;

        _calls.Should().Equal("save:False", "stop");
        sut.AutoSyncOutcome.Should().BeNull();
    }

    [Fact]
    public async Task Switching_does_not_save_the_edits_in_the_form()
    {
        var sut = await OpenAsync();
        sut.SyncFolderPath = @"D:\Not saved yet";

        sut.AutoSyncEnabled = true;
        await sut.AutoSyncChange;

        _stored!.SyncFolderPath.Should().Be(@"C:\Sync");
        sut.SaveConfigurationCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task A_loop_that_did_not_start_turns_the_switch_back_off_and_says_so()
    {
        _syncService.Setup(service => service.StartAutoSyncAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var sut = await OpenAsync();

        sut.AutoSyncEnabled = true;
        await sut.AutoSyncChange;

        sut.AutoSyncEnabled.Should().BeFalse();
        sut.AutoSyncOutcome.Should().Be(Outcome.Failed("Automatic sync was not switched on. Try again; the log has the reason."));
    }

    [Fact]
    public async Task A_switch_whose_state_could_not_be_saved_goes_back_to_what_the_loop_does()
    {
        _stored!.AutoSyncEnabled = true;
        _isLoopRunning = true;
        _syncService.Setup(service => service.ConfigureAsync(It.IsAny<SyncConfiguration>())).ThrowsAsync(new IOException(Reason));
        var sut = await OpenAsync();

        sut.AutoSyncEnabled = false;
        await sut.AutoSyncChange;

        sut.AutoSyncEnabled.Should().BeTrue("the loop still runs");
        sut.AutoSyncOutcome.Should().Be(Outcome.Failed("Automatic sync was not switched off. Try again; the log has the reason."));
    }

    [Fact]
    public async Task The_switch_needs_a_saved_folder_and_key()
    {
        _stored = null;
        var sut = await OpenAsync();

        sut.AutoSyncEnabled = true;
        await sut.AutoSyncChange;

        sut.AutoSyncEnabled.Should().BeFalse();
        sut.AutoSyncOutcome!.Text.Should().Be("Save the sync folder and the key first, then switch this on.");
        _calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_switch_moved_twice_in_a_row_ends_in_the_state_it_shows()
    {
        var saving = new TaskCompletionSource();
        var sut = await OpenAsync();
        _syncService.SetupSequence(service => service.GetConfigurationAsync())
            .Returns(async () =>
            {
                await saving.Task;
                return _stored;
            })
            .ReturnsAsync(() => _stored);

        sut.AutoSyncEnabled = true;
        sut.AutoSyncEnabled = false;
        saving.SetResult();
        await sut.AutoSyncChange;

        _calls.Should().Equal("save:True", "start", "save:False", "stop");
        _isLoopRunning.Should().BeFalse();
    }

    // ---- A pass ----

    [Fact]
    public async Task A_pass_reports_what_it_sent_and_received()
    {
        PassReturns(new SyncRunResult { ExportedChanges = 2, PeerFilesFound = 1, PeerFilesImported = 1, ChangesApplied = 4, ConflictsResolved = 1 });
        var sut = await OpenAsync();

        await sut.SyncNowCommand.ExecuteAsync(null);

        sut.SyncOutcome.Should().Be(Outcome.Done(
            "Sync complete", "Changes sent: 2. Changes received: 4. Skipped, because the copy here is newer: 1."));
        _syncService.Verify(service => service.StartAutoSyncAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task A_pass_that_left_files_for_later_does_not_claim_success()
    {
        var result = new SyncRunResult { PeerFilesFound = 1, PeerFilesPendingRetry = 1, ChangesFailed = 1 };
        result.Errors.Add("agentx-sync-peer: Conversation (remote id 9) could not be saved: constraint failed");
        PassReturns(result);
        var sut = await OpenAsync();

        await sut.SyncNowCommand.ExecuteAsync(null);

        sut.SyncOutcome!.Status.Should().Be("warning");
        sut.SyncOutcome.Text.Should().Be("Sync finished with problems");
        sut.SyncOutcome.Detail.Should()
            .StartWith("Files with changes that could not be saved: 1. The next sync tries them again.", "the problem comes first")
            .And.NotContain("constraint failed", "the reason is for the log, not the page");
    }

    [Fact]
    public async Task A_pass_that_failed_says_what_to_check_in_the_users_language()
    {
        var german = ReswLocalization.For("de");
        _syncService.Setup(service => service.SyncNowAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException(Reason));
        var sut = await OpenAsync("de");

        await sut.SyncNowCommand.ExecuteAsync(null);

        sut.SyncOutcome.Should().Be(Outcome.Failed(german.GetString("Sync_Failed")));
        sut.SyncOutcome!.Text.Should().NotContain(Reason);
    }

    [Fact]
    public async Task A_pass_that_ran_too_long_is_reported_as_stopped()
    {
        _syncService.Setup(service => service.SyncNowAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
        var sut = await OpenAsync();

        await sut.SyncNowCommand.ExecuteAsync(null);

        sut.SyncOutcome!.Status.Should().Be("cancelled");
        sut.SyncOutcome.Text.Should().StartWith("Sync was stopped after 10 minutes.");
    }

    // ---- A pass that was not started here ----

    [Fact]
    public Task A_background_pass_is_shown_while_it_runs_and_its_entry_when_it_ends() => OnTheUiThreadAsync(async () =>
    {
        var sut = await OpenAsync();

        await ServiceReportsAsync(SyncState.Syncing);
        sut.IsSyncing.Should().BeTrue();
        sut.SyncOutcome.Should().Be(Outcome.Working("Syncing"));

        HistoryIs(Pass(7));
        await ServiceReportsAsync(SyncState.Idle);
        sut.IsSyncing.Should().BeFalse();
        sut.SyncOutcome.Should().BeNull("the figures and the history show what it did");
        sut.SyncHistory.Select(entry => entry.Id).Should().Equal(7);
    });

    [Fact]
    public async Task A_background_pass_that_failed_is_shown_on_the_page()
    {
        _status = new SyncStatus { SyncState = SyncState.Error, ErrorMessage = Reason };

        var sut = await OpenAsync();

        sut.SyncOutcome!.IsFailure.Should().BeTrue();
        sut.SyncOutcome.Text.Should().StartWith("The last sync did not finish.").And.NotContain(Reason);
    }

    [Fact]
    public Task A_page_that_was_left_no_longer_listens() => OnTheUiThreadAsync(async () =>
    {
        var sut = await OpenAsync();

        sut.StopFollowing();
        await ServiceReportsAsync(SyncState.Syncing);

        sut.IsSyncing.Should().BeFalse();
        _syncService.VerifyRemove(service => service.StatusChanged -= It.IsAny<Action<SyncStatus>>(), Times.Once);
    });

    [Fact]
    public async Task Figures_come_from_the_service()
    {
        _status = new SyncStatus { PendingChanges = 3, LastSyncDurationMs = 1500 };

        var sut = await OpenAsync();

        sut.PendingChanges.Should().Be(3);
        sut.LastSyncDuration.Should().NotBeEmpty();
        sut.LastSyncAt.Should().Be("Never");
    }

    // ---- History ----

    [Theory]
    [InlineData("en-US", "Export", "Success", "Import", "Failed")]
    [InlineData("de", null, null, null, null)]
    public async Task Entries_name_their_direction_and_status_in_the_users_language(
        string locale, string? export, string? success, string? import, string? failed)
    {
        var texts = ReswLocalization.For(locale);
        HistoryIs(Pass(1, "export"), Pass(2, "import", isSuccess: false));

        var sut = await OpenAsync(locale);

        var sent = sut.SyncHistory.Single(row => row.Id == 1);
        var received = sut.SyncHistory.Single(row => row.Id == 2);
        (sent.DirectionText, sent.StatusText, sent.StatusTone).Should().Be(
            (export ?? texts.GetString("Sync_HistoryDirectionExport"), success ?? texts.GetString("Sync_HistoryStatusSuccess"), "success"));
        (received.DirectionText, received.StatusText, received.StatusTone).Should().Be(
            (import ?? texts.GetString("Sync_HistoryDirectionImport"), failed ?? texts.GetString("Sync_HistoryStatusFailed"), "failed"));
    }

    [Fact]
    public async Task A_pass_that_met_conflicts_says_so_in_amber()
    {
        var pass = Pass(1);
        pass.ConflictsDetected = 2;
        HistoryIs(pass);

        var row = (await OpenAsync()).SyncHistory.Single();

        (row.StatusText, row.StatusTone).Should().Be(("Conflicts: 2", "warning"));
    }

    [Fact]
    public async Task A_history_that_could_not_be_read_is_not_an_empty_one()
    {
        _syncService.Setup(service => service.GetSyncHistoryAsync(It.IsAny<int>())).ThrowsAsync(new IOException(Reason));

        var sut = await OpenAsync();

        sut.HasSyncHistory.Should().BeFalse();
        sut.HistoryOutcome.Should().Be(Outcome.Failed(
            "The sync history could not be loaded. Choose Refresh to try again; the log has the reason."));
    }

    [Fact]
    public async Task The_entry_opened_from_operations_is_marked_and_comes_first_until_it_is_dismissed()
    {
        HistoryIs(Pass(3), Pass(9));
        OperationsOpens(9);
        var sut = await OpenAsync();

        AssertFocusOn(sut, 9);
        sut.FocusedSyncSourceLabel.Should().Be("Opened from Operations");

        await sut.RefreshCommand.ExecuteAsync(null);
        AssertFocusOn(sut, 9);

        sut.DismissFocusedSyncLandingCommand.Execute(null);
        sut.FocusedSyncSourceLabel.Should().BeEmpty();
        sut.SyncHistory.Should().NotContain(item => item.IsFocused);
    }

    [Fact]
    public async Task An_entry_that_is_no_longer_there_is_said_to_be_gone()
    {
        HistoryIs(Pass(3));
        OperationsOpens(9);

        var sut = await OpenAsync();

        sut.HistoryOutcome!.Text.Should().Be("The sync you opened is no longer in the history.");
        sut.FocusedSyncSourceLabel.Should().BeEmpty();
        sut.SyncHistory.Should().ContainSingle();
    }

    [Fact]
    public async Task A_pass_that_went_well_settles_the_entry_opened_from_operations()
    {
        HistoryIs(Pass(3), Pass(9));
        OperationsOpens(9);
        PassReturns(new SyncRunResult { ExportedChanges = 1 });
        var sut = await OpenAsync();

        await sut.SyncNowCommand.ExecuteAsync(null);

        sut.FocusedSyncLogId.Should().Be(0);
        sut.SyncHistory.Should().NotContain(item => item.IsFocused);
    }

    // ---- Arranging ----

    private static SyncConfiguration Configured() => new()
    {
        SyncFolderPath = @"C:\Sync",
        EncryptionKey = "secret",
        AutoSyncEnabled = false,
        SyncIntervalMinutes = 15,
    };

    private static SyncLogEntity Pass(long id, string direction = "import", bool isSuccess = true) => new()
    {
        Id = id,
        Direction = direction,
        IsSuccess = isSuccess,
        ChangesApplied = 2,
        SyncedAt = DateTime.UtcNow.AddMinutes(-id),
        DurationMs = 1200,
    };

    private static void AssertFocusOn(SyncSettingsViewModel sut, long id)
    {
        sut.SyncHistory[0].Id.Should().Be(id);
        sut.SyncHistory.Where(item => item.IsFocused).Select(item => item.Id).Should().Equal(id);
    }

    private async Task<SyncSettingsViewModel> OpenAsync(string locale = "en-US")
    {
        var sut = new SyncSettingsViewModel(
            _syncService.Object, _collectionService.Object, ReswLocalization.For(locale), _operationsDrillInService.Object);
        await sut.InitializeAsync();
        return sut;
    }

    private void HistoryIs(params SyncLogEntity[] entries) =>
        _syncService.Setup(service => service.GetSyncHistoryAsync(It.IsAny<int>())).ReturnsAsync(entries);

    private void CollectionsAre(params (long Id, string Name)[] collections) =>
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(collections.Select(collection => new CollectionEntity { Id = collection.Id, Name = collection.Name }).ToArray());

    private void PassReturns(SyncRunResult result) =>
        _syncService.Setup(service => service.SyncNowAsync(It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private void OperationsOpens(long syncLogId) =>
        _operationsDrillInService.SetupSequence(service => service.ConsumePendingSyncRequest())
            .Returns(new OperationsSyncDrillInRequest(syncLogId, "Opened from Operations"))
            .Returns((OperationsSyncDrillInRequest?)null);

    private static async Task OnTheUiThreadAsync(Func<Task> test)
    {
        using var ui = new SingleThreadSynchronizationContext();
        await ui.RunAsync(test);
    }

    /// <summary>Reports a state as the service does, and waits until the page has heard of it.</summary>
    private async Task ServiceReportsAsync(SyncState state)
    {
        _status = new SyncStatus { SyncState = state };
        _syncService.Raise(service => service.StatusChanged += null, _status);
        await Task.Yield();
    }
}
