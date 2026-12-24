using System;
using AgentX.Core.Services.Sync.Models;

namespace AgentX.App.Services;

/// <summary>
/// A truthful snapshot of the annunciator subsystems (DESIGN.md: every lamp
/// is data-bound). Values come from typed service queries, never from
/// display strings, so lamp semantics survive localization.
/// </summary>
/// <param name="InboxPendingCount">Inbox items waiting to be sorted.</param>
/// <param name="SyncConfigured">Whether sync is set up.</param>
/// <param name="SyncState">What sync is doing.</param>
/// <param name="JobsRunning">Whether a workflow is running.</param>
/// <param name="JobsLastRunFailed">Whether the latest workflow run failed; null while no run could be read.</param>
/// <param name="LastBackupUtc">When the latest backup was made; null when there is none.</param>
/// <param name="BackupFilesMissing">Whether backups were made but none of their files is where it was saved.</param>
/// <param name="ScheduledBackupFailed">Whether the latest scheduled backup could not be made.</param>
public sealed record AnnunciatorState(
    int InboxPendingCount,
    bool SyncConfigured,
    SyncState SyncState,
    bool JobsRunning,
    bool? JobsLastRunFailed,
    DateTime? LastBackupUtc,
    bool BackupFilesMissing,
    bool ScheduledBackupFailed);

/// <summary>
/// Aggregates the instrument-strip annunciator sources (Inbox, Sync,
/// Workflows, Backup) on a polling cadence: cheap queries every cycle,
/// heavier history queries every fourth cycle and as soon as a backup was made
/// or deleted. Each source fails soft -
/// a failing subsystem keeps its previous reading instead of taking the
/// cluster down.
/// </summary>
public interface IAnnunciatorService : IDisposable
{
    /// <summary>Raised on each poll cycle with the merged snapshot.</summary>
    event EventHandler<AnnunciatorState>? StateChanged;

    /// <summary>
    /// Reads the lamps now and then at the given interval. Startup calls it once the database is ready.
    /// </summary>
    void StartPolling(int intervalMs = 30_000);

    /// <summary>Stops polling and releases the timer.</summary>
    void StopPolling();
}
