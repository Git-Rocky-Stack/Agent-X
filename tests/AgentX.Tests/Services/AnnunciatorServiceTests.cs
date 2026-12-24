using AgentX.App.Services;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Analytics;
using AgentX.Core.Services.Analytics.Models;
using AgentX.Core.Services.Backup;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Sync.Models;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AgentX.Tests.Services;

/// <summary>What the lamps of the instrument strip are told about the app.</summary>
public sealed class AnnunciatorServiceTests
{
    private readonly Mock<IAnalyticsService> _analytics = new();

    [Theory]
    [InlineData("failed", true)]
    [InlineData("completed", false)]
    [InlineData("cancelled", false)]
    public async Task Only_a_run_that_failed_is_reported_as_failed(string status, bool expected)
    {
        LatestRunIs(status);

        var state = await PollAsync();

        state.JobsLastRunFailed.Should().Be(expected);
    }

    private void LatestRunIs(string status) =>
        _analytics
            .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkflowIntelligenceOverview { RecentRuns = [new WorkflowRecentRunMetric { Status = status, StartedAt = DateTime.UtcNow }] });

    private async Task<AnnunciatorState> PollAsync()
    {
        var inbox = new Mock<IInboxService>();
        var sync = new Mock<ISyncService>();
        sync.SetupGet(service => service.Status).Returns(new SyncStatus());
        var backup = new Mock<IBackupService>();
        backup.Setup(service => service.GetBackupHistoryAsync()).ReturnsAsync(Array.Empty<BackupEntity>());
        await using var services = new ServiceCollection()
            .AddSingleton(inbox.Object)
            .AddSingleton(sync.Object)
            .AddSingleton(backup.Object)
            .AddSingleton(_analytics.Object)
            .BuildServiceProvider();

        using var annunciator = new AnnunciatorService(services);
        var polled = new TaskCompletionSource<AnnunciatorState>();
        annunciator.StateChanged += (_, state) => polled.TrySetResult(state);
        annunciator.StartPolling(initialDelayMs: 0);
        return await polled.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
