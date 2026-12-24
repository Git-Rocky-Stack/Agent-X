using AgentX.App.Controls;
using AgentX.App.Helpers;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync.Models;

namespace AgentX.App.Services;

/// <summary>What a lamp on the instrument strip shows, and the same in words.</summary>
public sealed record StripLamp(LampState State, string Status);

/// <summary>Reads the lamps of the instrument strip off the state of the app.</summary>
public static class StripLamps
{
    private static readonly TimeSpan BackupIsRecent = TimeSpan.FromDays(7);

    public static StripLamp Model(StatusBarState state, ILocalizationService localization)
    {
        var status = state.IsConnected && !string.IsNullOrWhiteSpace(state.ActiveModelName)
            ? localization.GetString("Main_LampModelReady", state.ActiveModelName)
            : state.ConnectionStatus;

        return new(
            state.IsConnected ? LampState.Go : LampState.Hold,
            state.ProfileName.Length > 0
                ? localization.GetString("Main_LampModelProfile", status, state.ProfileName)
                : status);
    }

    public static StripLamp Inbox(AnnunciatorState state, ILocalizationService localization) =>
        state.InboxPendingCount > 0
            ? new(LampState.Hold, localization.GetString("Main_LampInboxWaiting", Figures.Grouped(state.InboxPendingCount)))
            : new(LampState.Off, localization.GetString("Main_LampInboxEmpty"));

    public static StripLamp Sync(AnnunciatorState state, ILocalizationService localization) => state switch
    {
        { SyncConfigured: false } => new(LampState.Off, localization.GetString("Main_LampSyncOff")),
        { SyncState: SyncState.Error } => new(LampState.NoGo, localization.GetString("Main_LampSyncFailed")),
        { SyncState: SyncState.Syncing } => new(LampState.Scope, localization.GetString("Main_LampSyncRunning")),
        _ => new(LampState.Go, localization.GetString("Main_LampSyncReady")),
    };

    public static StripLamp Jobs(AnnunciatorState state, ILocalizationService localization) =>
        state.JobsRunning ? new(LampState.Scope, localization.GetString("Main_LampJobsRunning"))
        : state.JobsLastRunFailed switch
        {
            null => new(LampState.Hold, localization.GetString("Ops_NotRead")),
            true => new(LampState.NoGo, localization.GetString("Main_LampJobsFailed")),
            false => new(LampState.Off, localization.GetString("Main_LampJobsIdle")),
        };

    public static StripLamp Backup(AnnunciatorState state, DateTime utcNow, ILocalizationService localization)
    {
        if (state.ScheduledBackupFailed)
            return new(LampState.NoGo, localization.GetString("Main_LampBackupFailed"));

        if (state.LastBackupUtc is not { } latest)
        {
            return state.BackupFilesMissing
                ? new(LampState.NoGo, localization.GetString("Main_LampBackupMissing"))
                : new(LampState.Off, localization.GetString("Main_LampBackupNone"));
        }

        var date = FormatHelper.DateAndTime(latest);
        return utcNow - latest <= BackupIsRecent
            ? new(LampState.Go, localization.GetString("Main_LampBackupLatest", date))
            : new(LampState.Hold, localization.GetString("Main_LampBackupOld", date));
    }

    public static StripLamp Privacy(bool isFullyLocal, ILocalizationService localization) =>
        isFullyLocal
            ? new(LampState.Go, localization.GetString("Dash_PrivacyLocalTitle"))
            : new(LampState.Hold, localization.GetString("Dash_PrivacyCloudTitle"));
}
