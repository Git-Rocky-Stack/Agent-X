using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Analytics;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services;

public sealed class AnalyticsServiceTests : IDisposable
{
    private readonly TestDbContextFactory _dbFactory = new();

    public void Dispose() => _dbFactory.Dispose();

    public static TheoryData<string, Func<IAnalyticsService, Task>> EveryRead => new()
    {
        { "summary", service => service.GetSummaryAsync() },
        { "daily conversations", service => service.GetDailyConversationMetricsAsync() },
        { "daily documents", service => service.GetDailyDocumentMetricsAsync() },
        { "daily searches", service => service.GetDailySearchMetricsAsync() },
        { "model usage", service => service.GetModelUsageAsync() },
        { "file types", service => service.GetFileTypeDistributionAsync() },
        { "performance", service => service.GetPerformanceMetricsAsync() },
        { "workflows", service => service.GetWorkflowIntelligenceOverviewAsync() },
        { "daily runs", service => service.GetDailyWorkflowRunMetricsAsync() },
        { "conversations", service => service.GetConversationIntelligenceAsync() },
        { "recall", service => service.GetConversationRecallOverviewAsync() },
        { "themes", service => service.GetConversationThemeOverviewAsync() },
        { "theme trends", service => service.GetConversationThemeTrendOverviewAsync() },
    };

    [Theory]
    [MemberData(nameof(EveryRead))]
    public async Task Figures_that_cannot_be_read_are_an_error_and_not_zero(
        string figures, Func<IAnalyticsService, Task> read)
    {
        var db = _dbFactory.CreateContext();
        db.Dispose();

        var act = () => read(new AnalyticsService(db));

        await act.Should().ThrowAsync<ObjectDisposedException>("the {0} could not be read", figures);
    }

    [Fact]
    public async Task A_day_is_a_calendar_day_of_the_user_also_when_the_clocks_change()
    {
        using var db = _dbFactory.CreateContext();
        DateTime[] times =
        [
            new(2026, 3, 7, 7, 59, 0, DateTimeKind.Utc), // March 6, 23:59
            new(2026, 3, 7, 8, 0, 0, DateTimeKind.Utc), // March 7, 00:00
            new(2026, 3, 8, 7, 30, 0, DateTimeKind.Utc), // March 7, 23:30
            new(2026, 3, 9, 6, 30, 0, DateTimeKind.Utc), // March 8, 23:30, one hour ahead
            new(2026, 3, 9, 7, 10, 0, DateTimeKind.Utc), // March 9, 00:10
            new(2026, 3, 10, 0, 3, 0, DateTimeKind.Utc) // March 9, 17:03
        ];
        var workflow = new WorkflowEntity { Name = "Brief", CreatedAt = times[0], UpdatedAt = times[0] };
        db.Workflows.Add(workflow);
        foreach (var time in times)
        {
            db.Conversations.Add(new ConversationEntity { Title = "A", CreatedAt = time, UpdatedAt = time });
            db.Documents.Add(new DocumentEntity
            {
                FileName = "a.md",
                FilePath = $"/a{time.Ticks}.md",
                FileType = "md",
                ContentHash = $"{time.Ticks}",
                ImportedAt = time,
                FileModifiedAt = time
            });
            db.SearchHistory.Add(new SearchHistoryEntity { Query = "a", SearchedAt = time });
            db.SearchHistory.Add(new SearchHistoryEntity { Query = "a", SearchedAt = time, IsSaved = true }); // kept, not run
            db.WorkflowRuns.Add(new WorkflowRunEntity { Workflow = workflow, Status = "completed", StartedAt = time });
        }

        await db.SaveChangesAsync();
        var now = new DateTimeOffset(2026, 3, 10, 0, 4, 0, TimeSpan.Zero); // March 9, 17:04
        var sut = new AnalyticsService(db, new FixedClock(now, FixedClock.Pacific));

        foreach (var series in new[]
                 {
                     await sut.GetDailyConversationMetricsAsync(3),
                     await sut.GetDailyDocumentMetricsAsync(3),
                     await sut.GetDailySearchMetricsAsync(3),
                     await sut.GetDailyWorkflowRunMetricsAsync(3)
                 })
        {
            series.Select(day => (day.Date, day.Count)).Should().Equal(
                (new DateTime(2026, 3, 7), 2), (new DateTime(2026, 3, 8), 1), (new DateTime(2026, 3, 9), 2));
        }
    }

    [Fact]
    public async Task The_days_of_a_theme_end_with_the_users_today()
    {
        using var db = _dbFactory.CreateContext();
        var now = new DateTimeOffset(2026, 12, 24, 0, 4, 0, TimeSpan.Zero); // December 23, 16:04
        var cluster = new ConversationThemeClusterEntity
        {
            Label = "Release",
            FirstSeenAt = now.UtcDateTime,
            LastActiveAt = now.UtcDateTime,
            MaterializedAt = now.UtcDateTime
        };
        foreach (var day in new[] { 23, 24 })
        {
            cluster.DailyMetrics.Add(new ConversationThemeDailyMetricEntity
            {
                Date = new DateTime(2026, 12, day),
                ActiveConversationCount = day,
                MaterializedAt = now.UtcDateTime
            });
        }

        db.ConversationThemeClusters.Add(cluster);
        await db.SaveChangesAsync();

        var overview = await new AnalyticsService(db, new FixedClock(now, FixedClock.Pacific))
            .GetConversationThemeTrendOverviewAsync(days: 2);

        overview.Trends.Single().DailySeries.Select(day => (day.Date, day.ActiveConversationCount)).Should().Equal(
            (new DateTime(2026, 12, 22), 0), (new DateTime(2026, 12, 23), 23));
    }
}
