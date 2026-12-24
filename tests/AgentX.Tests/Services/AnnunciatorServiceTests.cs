using System.Threading.Channels;
using AgentX.App.Services;
using AgentX.Core.Data.Entities;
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

    [Fact]
    public async Task A_new_backup_reaches_the_lamp_without_waiting_for_the_next_cycle()
    {
        var file = Path.GetTempFileName();
        try
        {
            var history = new List<BackupEntity>();
            var backups = new Mock<IBackupService>();
            backups.Setup(service => service.GetBackupHistoryAsync()).ReturnsAsync(() => history.ToList());
            await using var services = CreateServices(backups.Object);
            using var annunciator = new AnnunciatorService(services);
            var states = Channel.CreateUnbounded<AnnunciatorState>();
            annunciator.StateChanged += (_, state) => states.Writer.TryWrite(state);

            annunciator.StartPolling(intervalMs: 600_000);
            var before = await states.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
            var made = new DateTime(2026, 12, 24, 8, 0, 0, DateTimeKind.Utc);
            history.Add(new BackupEntity { FileName = "a", FilePath = file, BackupType = "manual", CreatedAt = made });
            backups.Raise(service => service.BackupsChanged += null, EventArgs.Empty);
            var after = await states.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));

            before.LastBackupUtc.Should().BeNull();
            after.LastBackupUtc.Should().Be(made);
        }
        finally
        {
            File.Delete(file);
        }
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

    private ServiceProvider CreateServices(IBackupService backups) => new ServiceCollection()
        .AddSingleton(Mock.Of<IInboxService>())
        .AddSingleton(Mock.Of<ISyncService>())
        .AddSingleton(backups)
        .AddSingleton(_analytics.Object)
        .BuildServiceProvider();

    /// <summary>The first snapshot the service raises.</summary>
    private async Task<AnnunciatorState> PollOnceAsync()
    {
        await using var services = CreateServices(Mock.Of<IBackupService>());
        using var annunciator = new AnnunciatorService(services);
        var snapshot = new TaskCompletionSource<AnnunciatorState>(TaskCreationOptions.RunContinuationsAsynchronously);
        annunciator.StateChanged += (_, state) => snapshot.TrySetResult(state);

        annunciator.StartPolling(intervalMs: 60_000);

        return await snapshot.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
