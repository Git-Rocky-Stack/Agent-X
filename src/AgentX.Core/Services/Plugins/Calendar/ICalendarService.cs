using AgentX.Core.Services.Plugins.Calendar.Models;

namespace AgentX.Core.Services.Plugins.Calendar;

/// <summary>
/// High-level calendar service exposed by the <see cref="CalendarPlugin"/>.
/// Runs a sync, lists the calendars to choose from and keeps the sync settings.
/// </summary>
public interface ICalendarService
{
    /// <summary>
    /// Triggers a full sync cycle: fetches events from all enabled calendars across
    /// all connected providers and pushes new/updated items into the Smart Inbox pipeline.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Aggregated sync result across all providers and calendars.</returns>
    Task<SyncResult> SyncEventsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The last sync since the app started, scheduled or asked for; null when there was none.
    /// </summary>
    SyncResult? LastSyncResult { get; }

    /// <summary>
    /// Lists all calendars available from connected providers.
    /// Used by the settings UI to populate the calendar selection list.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Read-only list of calendar metadata.</returns>
    Task<IReadOnlyList<CalendarInfo>> ListAvailableCalendarsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the current sync settings for the calendar connector.
    /// </summary>
    Task<CalendarSyncSettings> GetSyncSettingsAsync();

    /// <summary>
    /// Updates the sync settings and persists them to the plugin data directory.
    /// </summary>
    /// <param name="settings">New settings to apply.</param>
    Task UpdateSyncSettingsAsync(CalendarSyncSettings settings);
}
