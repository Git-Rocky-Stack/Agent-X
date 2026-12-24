using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Search.Models;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace AgentX.Core.Services.Intelligence;

/// <summary>
/// Persists a bounded daily activity window for each durable conversation theme
/// cluster, counted from the dates of the messages, summaries and assignments of
/// its current members, so that trend reads stay cheap. A day is a calendar day of the user.
/// </summary>
public sealed class ConversationThemeTrendService : IConversationThemeTrendService
{
    private readonly AgentXDbContext _db;
    private readonly ILogger _logger;
    private readonly TimeProvider _clock;

    /// <param name="db">The database.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="clock">The time and the time zone that say which day it is; the system's when null.</param>
    public ConversationThemeTrendService(AgentXDbContext db, ILogger logger, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _logger = logger?.ForContext<ConversationThemeTrendService>()
                  ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<int> RefreshClusterTrendWindowAsync(
        long clusterId,
        int days = 30,
        CancellationToken ct = default)
    {
        if (clusterId <= 0 || days <= 0)
        {
            return 0;
        }

        var clusterExists = await _db.ConversationThemeClusters
            .AsNoTracking()
            .AnyAsync(cluster => cluster.Id == clusterId, ct)
            .ConfigureAwait(false);
        if (!clusterExists)
        {
            return 0;
        }

        var today = _clock.GetLocalNow().Date;
        var windowStart = today.AddDays(-(days - 1));
        var windowEndExclusive = today.AddDays(1);
        var startUtc = LocalDayRange.StartUtc(windowStart, _clock.LocalTimeZone);
        var endUtcExclusive = LocalDayRange.StartUtc(windowEndExclusive, _clock.LocalTimeZone);

        var members = _db.ConversationThemeMemberships
            .AsNoTracking()
            .Where(membership => membership.ClusterId == clusterId);

        // Every count comes from a date that is written once and stays: a conversation has only
        // one UpdatedAt and one current snapshot, so counting those would empty the earlier days
        // as soon as the conversation goes on.
        var messages = await _db.Messages
            .AsNoTracking()
            .Where(message => message.Timestamp >= startUtc
                           && message.Timestamp < endUtcExclusive
                           && members.Any(membership => membership.ConversationId == message.ConversationId))
            .Select(message => new { message.ConversationId, message.Timestamp })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var joined = await members
            .Select(membership => membership.AssignedAt)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var summarized = await _db.ConversationSummarySnapshots
            .AsNoTracking()
            .Where(snapshot => snapshot.GeneratedAt >= startUtc
                            && snapshot.GeneratedAt < endUtcExclusive
                            && members.Any(membership => membership.ConversationId == snapshot.ConversationId))
            .Select(snapshot => snapshot.GeneratedAt)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var activeByDate = CountByDate(messages
            .Select(message => (message.ConversationId, Date: DayOf(message.Timestamp)))
            .Distinct()
            .Select(day => day.Date));
        var newByDate = CountByDate(joined.Select(DayOf));
        var snapshotByDate = CountByDate(summarized.Select(DayOf));

        var existingRows = await _db.ConversationThemeDailyMetrics
            .Where(metric => metric.ClusterId == clusterId
                          && metric.Date >= windowStart
                          && metric.Date < windowEndExclusive)
            .ToDictionaryAsync(metric => metric.Date.Date, ct)
            .ConfigureAwait(false);

        var materializedAt = _clock.GetUtcNow().UtcDateTime;
        for (var offset = 0; offset < days; offset++)
        {
            var date = windowStart.AddDays(offset);
            if (!existingRows.TryGetValue(date, out var metric))
            {
                metric = new ConversationThemeDailyMetricEntity
                {
                    ClusterId = clusterId,
                    Date = date
                };
                _db.ConversationThemeDailyMetrics.Add(metric);
            }

            metric.ActiveConversationCount = activeByDate.GetValueOrDefault(date, 0);
            metric.NewConversationCount = newByDate.GetValueOrDefault(date, 0);
            metric.SnapshotRefreshCount = snapshotByDate.GetValueOrDefault(date, 0);
            metric.MaterializedAt = materializedAt;
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return days;
    }

    public async Task<int> RefreshRecentClusterTrendsAsync(
        int maxClusters = 4,
        int days = 30,
        CancellationToken ct = default)
    {
        if (maxClusters <= 0 || days <= 0)
        {
            return 0;
        }

        var today = _clock.GetLocalNow().Date;
        var dayStart = LocalDayRange.StartUtc(today, _clock.LocalTimeZone);

        // A row for today that was written before today began was made in a time zone that is ahead.
        var clusterIds = await (
            from cluster in _db.ConversationThemeClusters.AsNoTracking()
            join metric in _db.ConversationThemeDailyMetrics.AsNoTracking()
                    .Where(item => item.Date == today)
                on cluster.Id equals metric.ClusterId into metricGroup
            from metric in metricGroup.DefaultIfEmpty()
            where metric == null
                || metric.MaterializedAt < cluster.MaterializedAt
                || metric.MaterializedAt < dayStart
            orderby cluster.MaterializedAt descending
            select cluster.Id)
            .Take(maxClusters)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var refreshed = 0;
        foreach (var clusterId in clusterIds)
        {
            ct.ThrowIfCancellationRequested();

            if (await RefreshClusterTrendWindowAsync(clusterId, days, ct).ConfigureAwait(false) > 0)
            {
                refreshed++;
            }
        }

        _logger.Debug(
            "Refreshed durable theme trends for {ClusterCount} recent clusters",
            refreshed);

        return refreshed;
    }

    private DateTime DayOf(DateTime utc) => LocalDayRange.DayOf(utc, _clock.LocalTimeZone);

    private static Dictionary<DateTime, int> CountByDate(IEnumerable<DateTime> days) => days
        .GroupBy(day => day)
        .ToDictionary(group => group.Key, group => group.Count());
}
