using AgentX.App.Controls;
using AgentX.App.Services;
using AgentX.Core.Services.Sync.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services;

/// <summary>A lamp says its state in words: to a screen reader, and to whoever points at it.</summary>
public class StripLampsTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    private static readonly AnnunciatorState Quiet = new(
        InboxPendingCount: 0,
        SyncConfigured: false,
        SyncState: SyncState.Idle,
        JobsRunning: false,
        JobsLastRunFailed: false,
        LastBackupUtc: null,
        BackupFilesMissing: false,
        ScheduledBackupFailed: false);

    [Fact]
    public void Nothing_to_report_leaves_every_lamp_dark_and_says_why()
    {
        var english = ReswLocalization.For();

        StripLamps.Inbox(Quiet, english).Should().Be(new StripLamp(LampState.Off, "Nothing is waiting"));
        StripLamps.Sync(Quiet, english).Should().Be(new StripLamp(LampState.Off, "Not set up"));
        StripLamps.Jobs(Quiet, english).Should().Be(new StripLamp(LampState.Off, "No workflow is running"));
        StripLamps.Backup(Quiet, Now, english).Should().Be(new StripLamp(LampState.Off, "No backup yet"));
    }

    [Fact]
    public void The_model_lamp_names_the_profile_in_use()
    {
        var english = ReswLocalization.For();
        var ready = new StatusBarState(true, "Connected to Ollama", "qwen2.5:7b", false, 0, 12);

        StripLamps.Model(ready, english).Should().Be(new StripLamp(LampState.Go, "qwen2.5:7b is ready"));
        StripLamps.Model(ready with { ProfileName = "Licensing" }, english)
            .Should().Be(new StripLamp(LampState.Go, "qwen2.5:7b is ready. Profile in use: Licensing"));
    }

    [Fact]
    public void The_inbox_lamp_waits_with_the_items() =>
        StripLamps.Inbox(Quiet with { InboxPendingCount = 3 }, ReswLocalization.For("de"))
            .Should().Be(new StripLamp(LampState.Hold, "Wartende Elemente: 3"));

    [Theory]
    [InlineData(SyncState.Error, LampState.NoGo, "The last sync failed")]
    [InlineData(SyncState.Syncing, LampState.Scope, "Syncing")]
    [InlineData(SyncState.Idle, LampState.Go, "Set up, no problems")]
    public void The_sync_lamp_follows_the_sync(SyncState state, LampState lamp, string status) =>
        StripLamps.Sync(Quiet with { SyncConfigured = true, SyncState = state }, ReswLocalization.For())
            .Should().Be(new StripLamp(lamp, status));

    [Fact]
    public void A_running_workflow_outshines_the_failed_one_before_it()
    {
        var failed = Quiet with { JobsLastRunFailed = true };

        StripLamps.Jobs(failed, ReswLocalization.For()).State.Should().Be(LampState.NoGo);
        StripLamps.Jobs(failed with { JobsRunning = true }, ReswLocalization.For()).State.Should().Be(LampState.Scope);
    }

    [Fact]
    public void Workflow_runs_that_could_not_be_read_are_not_reported_as_none() =>
        StripLamps.Jobs(Quiet with { JobsLastRunFailed = null }, ReswLocalization.For())
            .Should().Be(new StripLamp(LampState.Hold, "Could not be read"));

    [Fact]
    public void A_backup_turns_amber_after_a_week()
    {
        var english = ReswLocalization.For();

        StripLamps.Backup(Quiet with { LastBackupUtc = Now.AddDays(-7) }, Now, english).State.Should().Be(LampState.Go);

        var old = StripLamps.Backup(Quiet with { LastBackupUtc = Now.AddDays(-8) }, Now, english);
        old.State.Should().Be(LampState.Hold);
        old.Status.Should().EndWith("more than a week ago");
    }

    [Fact]
    public void A_backup_whose_files_are_gone_is_a_fault() =>
        StripLamps.Backup(Quiet with { BackupFilesMissing = true }, Now, ReswLocalization.For())
            .Should().Be(new StripLamp(LampState.NoGo, "The backup files cannot be found"));

    [Fact]
    public void A_scheduled_backup_that_failed_is_a_fault_even_when_a_recent_one_exists() =>
        StripLamps.Backup(Quiet with { LastBackupUtc = Now.AddDays(-1), ScheduledBackupFailed = true }, Now, ReswLocalization.For())
            .Should().Be(new StripLamp(LampState.NoGo, "The last scheduled backup failed"));

    [Fact]
    public void The_model_lamp_names_the_model_or_the_provider_that_does_not_answer()
    {
        var connected = new StatusBarState(
            IsConnected: true,
            ConnectionStatus: "Connected",
            ActiveModelName: "llama3.2",
            IsIndexing: false,
            IndexingQueueLength: 0,
            DocumentCount: 0);
        var silent = connected with { IsConnected = false, ConnectionStatus = "Ollama does not answer" };

        StripLamps.Model(connected, ReswLocalization.For()).Should().Be(new StripLamp(LampState.Go, "llama3.2 is ready"));
        StripLamps.Model(silent, ReswLocalization.For()).Should().Be(new StripLamp(LampState.Hold, "Ollama does not answer"));
    }
}
