using AgentX.Core.Services.OAuth;
using AgentX.Core.Services.Plugins.Calendar.Models;
using Serilog;

namespace AgentX.Core.Services.Plugins.Calendar;

/// <summary>
/// Concrete implementation of <see cref="ICalendarService"/> that delegates
/// to the <see cref="CalendarPlugin"/> for provider iteration and sync orchestration.
/// </summary>
public sealed class CalendarService : ICalendarService
{
    private readonly CalendarPlugin _plugin;
    private readonly ILogger _log;

    /// <summary>
    /// Creates a new <see cref="CalendarService"/> bound to the given plugin instance.
    /// </summary>
    /// <param name="plugin">The owning <see cref="CalendarPlugin"/> that manages providers and sync.</param>
    /// <param name="logger">Serilog logger pre-enriched with calendar context.</param>
    public CalendarService(CalendarPlugin plugin, ILogger logger)
    {
        _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        _log = logger?.ForContext<CalendarService>()
               ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public SyncResult? LastSyncResult => _plugin.LastSyncResult;

    /// <inheritdoc />
    public async Task<SyncResult> SyncEventsAsync(CancellationToken cancellationToken = default)
    {
        _log.Information("Manual calendar sync triggered");
        var result = await _plugin.TriggerSyncAsync(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            _log.Warning("Sync returned no result - sync may already be in progress");
            return new SyncResult
            {
                ItemsAdded = 0,
                ItemsUpdated = 0,
                ItemsSkipped = 0,
                ItemsFailed = 0,
                StartedAt = DateTime.UtcNow,
                CompletedAt = DateTime.UtcNow,
            };
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CalendarInfo>> ListAvailableCalendarsAsync(
        CancellationToken cancellationToken = default)
    {
        var allCalendars = new List<CalendarInfo>();

        foreach (var provider in _plugin.GetProviders())
        {
            try
            {
                var calendars = await provider.ListCalendarsAsync(cancellationToken).ConfigureAwait(false);
                allCalendars.AddRange(calendars);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _log.Error(ex, "Failed to list calendars from provider {ProviderId}",
                    provider.ProviderId);
            }
        }

        return allCalendars;
    }

    /// <inheritdoc />
    public Task<CalendarSyncSettings> GetSyncSettingsAsync()
    {
        return Task.FromResult(_plugin.GetSettings());
    }

    /// <inheritdoc />
    public async Task UpdateSyncSettingsAsync(CalendarSyncSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _plugin.UpdateSettingsAsync(settings).ConfigureAwait(false);
    }
}
