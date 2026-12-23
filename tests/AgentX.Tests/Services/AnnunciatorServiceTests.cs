using AgentX.App.Services;
using AgentX.Core.Services.Analytics;
using AgentX.Core.Services.Analytics.Models;
using AgentX.Core.Services.Backup;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Sync;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AgentX.Tests.Services;

public sealed class AnnunciatorServiceTests
{
    private readonly Mock<IAnalyticsService> _analytics = new();

    [Theory]
    [InlineData("failed", "Step 2 failed", true)]
    [InlineData("cancelled", null, false)]
    [InlineData("cancelled", "stopped halfway", false)]
    [InlineData("completed", null, false)]
    public async Task Only_a_failed_run_is_reported_as_a_fault(string status, string? error, bool failed)
    {
        SetupLatestRun(status, error);

        var state = await PollOnceAsync();

        state.JobsLastRunFailed.Should().Be(failed);
        state.JobsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task Runs_that_were_never_read_are_reported_as_not_read()
    {
        _analytics
            .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is locked"));

        (await PollOnceAsync()).JobsLastRunFailed.Should().BeNull();
    }

    private void SetupLatestRun(string status, string? error) => _analytics
        .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(new WorkflowIntelligenceOverview
        {
            TotalRuns = 1,
            RecentRuns =
            [
                new WorkflowRecentRunMetric { Status = status, HasErrorPreview = error is not null, PreviewText = error ?? string.Empty }
            ]
        });

    /// <summary>The first snapshot the service raises.</summary>
    private async Task<AnnunciatorState> PollOnceAsync()
    {
        await using var services = new ServiceCollection()
            .AddSingleton(Mock.Of<IInboxService>())
            .AddSingleton(Mock.Of<ISyncService>())
            .AddSingleton(Mock.Of<IBackupService>())
            .AddSingleton(_analytics.Object)
            .BuildServiceProvider();
        using var annunciator = new AnnunciatorService(services);
        var snapshot = new TaskCompletionSource<AnnunciatorState>(TaskCreationOptions.RunContinuationsAsynchronously);
        annunciator.StateChanged += (_, state) => snapshot.TrySetResult(state);

        annunciator.StartPolling(intervalMs: 60_000, initialDelayMs: 0);

        return await snapshot.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
