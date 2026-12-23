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
}
