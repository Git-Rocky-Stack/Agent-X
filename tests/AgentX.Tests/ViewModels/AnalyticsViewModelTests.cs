using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Analytics;
using AgentX.Core.Services.Analytics.Models;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Intelligence;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class AnalyticsViewModelTests
{
    private readonly Mock<IAnalyticsService> _analyticsService = new();
    private readonly Mock<IConversationRecallService> _conversationRecallService = new();
    private readonly Mock<IConversationSummaryService> _conversationSummaryService = new();
    private readonly Mock<IConversationThemeClusterService> _conversationThemeClusterService = new();
    private readonly Mock<IConversationThemeTrendService> _conversationThemeTrendService = new();
    private readonly Mock<IOperationsDrillInService> _operationsDrillInService = new();
    private readonly ILogger _logger = Log.ForContext<AnalyticsViewModelTests>();

    private AnalyticsViewModel CreateViewModel(AgentX.Core.Services.Localization.ILocalizationService? localization = null) =>
        new(
            _analyticsService.Object,
            _conversationRecallService.Object,
            _conversationSummaryService.Object,
            _conversationThemeClusterService.Object,
            _conversationThemeTrendService.Object,
            _logger,
            localization ?? ReswLocalization.For(),
            _operationsDrillInService.Object);

    private void SetupDefaultLoadDataDependencies()
    {
        _conversationSummaryService
            .Setup(service => service.RefreshStaleSummariesAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        _conversationRecallService
            .Setup(service => service.RefreshRecentConversationEmbeddingsAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        _conversationThemeClusterService
            .Setup(service => service.RefreshStaleClustersAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        _conversationThemeTrendService
            .Setup(service => service.RefreshRecentClusterTrendsAsync(4, 30, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        _analyticsService
            .Setup(service => service.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AnalyticsSummary());
        _analyticsService
            .Setup(service => service.GetDailyConversationMetricsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<DailyMetric>());
        _analyticsService
            .Setup(service => service.GetDailyDocumentMetricsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<DailyMetric>());
        _analyticsService
            .Setup(service => service.GetDailySearchMetricsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<DailyMetric>());
        _analyticsService
            .Setup(service => service.GetModelUsageAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ModelUsageMetric>());
        _analyticsService
            .Setup(service => service.GetFileTypeDistributionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FileTypeMetric>());
        _analyticsService
            .Setup(service => service.GetPerformanceMetricsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PerformanceMetrics());
        _analyticsService
            .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkflowIntelligenceOverview());
        _analyticsService
            .Setup(service => service.GetDailyWorkflowRunMetricsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<DailyMetric>());
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationIntelligenceOverview());
        _analyticsService
            .Setup(service => service.GetConversationRecallOverviewAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationRecallOverview());
        _analyticsService
            .Setup(service => service.GetConversationThemeOverviewAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationThemeOverview());
        _analyticsService
            .Setup(service => service.GetConversationThemeTrendOverviewAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationThemeTrendOverview());
    }

    [Fact]
    public async Task LoadDataAsync_refreshes_conversation_summaries_and_maps_recent_items()
    {
        SetupDefaultLoadDataDependencies();

        _conversationSummaryService
            .Setup(service => service.RefreshStaleSummariesAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);
        _conversationRecallService
            .Setup(service => service.RefreshRecentConversationEmbeddingsAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(3);
        _conversationThemeClusterService
            .Setup(service => service.RefreshStaleClustersAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);
        _conversationThemeTrendService
            .Setup(service => service.RefreshRecentClusterTrendsAsync(4, 30, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);

        _analyticsService
            .Setup(service => service.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AnalyticsSummary
            {
                TotalConversations = 4,
                TotalMessages = 12,
                TotalTokensUsed = 2400,
                TotalDocuments = 3,
                DocumentsIndexedCount = 2,
                DocumentsPendingCount = 1
            });

        _analyticsService
            .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkflowIntelligenceOverview
            {
                TotalRuns = 3,
                SuccessfulRuns = 2,
                FailedOrCancelledRuns = 1,
                SuccessRate = 66.7,
                AverageRunDurationMs = 45000,
                ActiveWorkflowsRecently = 2
            });
        _analyticsService
            .Setup(service => service.GetDailyWorkflowRunMetricsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new DailyMetric { Date = DateTime.UtcNow.Date.AddDays(-1), Count = 1 },
                new DailyMetric { Date = DateTime.UtcNow.Date, Count = 2 }
            ]);
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationIntelligenceOverview
            {
                SummarizedConversations = 2,
                CurrentSnapshots = 3,
                StaleConversations = 1,
                PendingRefreshes = 1,
                RecentSummaries =
                [
                    new ConversationSummaryMetric
                    {
                        ConversationId = 42,
                        Title = "Persistent memory rollout",
                        PreviewText = "The team is moving durable summaries into analytics.",
                        KeyPoints = ["Durable summaries land first.", "Analytics is the inspection surface."],
                        GeneratedAt = DateTime.UtcNow.AddMinutes(-20),
                        CoveredMessageCount = 6,
                        PendingMessageCount = 0,
                        IsStale = false
                    }
                ]
            });
        _analyticsService
            .Setup(service => service.GetConversationRecallOverviewAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationRecallOverview
            {
                EmbeddedMessages = 8,
                PendingMessageEmbeddings = 2,
                RecallReadyConversations = 3,
                LastEmbeddedAt = DateTime.UtcNow.AddMinutes(-5)
            });
        _analyticsService
            .Setup(service => service.GetConversationThemeOverviewAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationThemeOverview
            {
                ActiveThemeClusters = 2,
                ClusteredConversations = 3,
                NewThemes7d = 1,
                LastMaterializedAt = DateTime.UtcNow.AddMinutes(-3),
                Clusters =
                [
                    new ConversationThemeClusterMetric
                    {
                        ClusterId = 9,
                        Label = "Analytics dashboard",
                        PreviewText = "Analytics and recall health are converging.",
                        KeyPoints = ["Analytics dashboard", "Recall health"],
                        ConversationCount = 3,
                        ActiveConversationCount7d = 3,
                        ActiveConversationCount30d = 3,
                        LastActiveAt = DateTime.UtcNow.AddMinutes(-4),
                        MaterializedAt = DateTime.UtcNow.AddMinutes(-3),
                        RecentConversationTitles = ["Persistent memory rollout", "Analytics roadmap"]
                    }
                ]
            });
        _analyticsService
            .Setup(service => service.GetConversationThemeTrendOverviewAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationThemeTrendOverview
            {
                TrendingThemes = 1,
                NewThemeEntries7d = 2,
                MostActiveThemeLabel = "Analytics dashboard",
                LastTrendRefresh = DateTime.UtcNow.AddMinutes(-1),
                Trends =
                [
                    new ConversationThemeTrendMetric
                    {
                        ClusterId = 9,
                        Label = "Analytics dashboard",
                        PreviewText = "Activity is accelerating around analytics and recall.",
                        Recent7DayActivity = 5,
                        Previous7DayActivity = 2,
                        Recent7DayNewEntries = 2,
                        LastActiveAt = DateTime.UtcNow.AddMinutes(-4),
                        DailySeries = Enumerable.Range(0, 30)
                            .Select(offset => new ConversationThemeDailyPoint
                            {
                                Date = DateTime.UtcNow.Date.AddDays(offset - 29),
                                ActiveConversationCount = offset >= 25 ? 1 : 0,
                                NewConversationCount = offset == 28 ? 1 : 0,
                                SnapshotRefreshCount = offset >= 27 ? 1 : 0
                            })
                            .ToList()
                    }
                ]
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();

        _conversationSummaryService.Verify(
            service => service.RefreshStaleSummariesAsync(4, It.IsAny<CancellationToken>()),
            Times.Once);
        _conversationRecallService.Verify(
            service => service.RefreshRecentConversationEmbeddingsAsync(4, It.IsAny<CancellationToken>()),
            Times.Once);
        _conversationThemeClusterService.Verify(
            service => service.RefreshStaleClustersAsync(4, It.IsAny<CancellationToken>()),
            Times.Once);
        _conversationThemeTrendService.Verify(
            service => service.RefreshRecentClusterTrendsAsync(4, 30, It.IsAny<CancellationToken>()),
            Times.Once);

        viewModel.HasError.Should().BeFalse();
        viewModel.HasConversationSummaries.Should().BeTrue();
        viewModel.SummarizedConversations.Should().Be("2");
        viewModel.StaleConversationSummaries.Should().Be("1");
        viewModel.PendingSummaryRefreshes.Should().Be("1");
        viewModel.RecentConversationSummaries.Should().ContainSingle();
        viewModel.RecentConversationSummaries[0].Title.Should().Be("Persistent memory rollout");
        viewModel.RecentConversationSummaries[0].KeyPoints.Should().Contain("Analytics is the inspection surface.");
        viewModel.RecentConversationSummaries[0].StatusLabel.Should().Be("Up to date");
        viewModel.RecentConversationSummaries[0].CoverageLabel.Should().Be("Messages covered: 6");

        viewModel.HasSearchableMessages.Should().BeTrue();
        viewModel.RecallCoverage.Should().Be("Searchable messages: 8 of 10");

        viewModel.HasThemes.Should().BeTrue();
        viewModel.ThemeCount.Should().Be("2");
        viewModel.ThemedConversations.Should().Be("3");
        viewModel.NewThemes.Should().Be("1");
        viewModel.Themes.Should().ContainSingle();
        viewModel.Themes[0].Name.Should().Be("Analytics dashboard");
        viewModel.Themes[0].DetailLabel.Should().Be("Conversations: 3, active in 7 days: 3");
        viewModel.Themes[0].ConversationsLabel.Should().Be("Latest: Persistent memory rollout, Analytics roadmap");
        viewModel.Themes[0].Strip!.Total.Should().Be("5");
        viewModel.Themes[0].Strip!.Days.Should().HaveCount(30);
    }

    [Fact]
    public async Task RunConversationRecallAsync_maps_recall_results()
    {
        SetupDefaultLoadDataDependencies();

        _conversationRecallService
            .Setup(service => service.RefreshRecentConversationEmbeddingsAsync(6, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _conversationRecallService
            .Setup(service => service.SearchRelevantMessagesAsync(
                "dashboard analytics",
                6,
                0.68f,
                null,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new AgentX.Core.Services.Chat.Models.ConversationRecallResult
                {
                    ConversationId = 7,
                    MessageId = 71,
                    ConversationTitle = "Analytics roadmap",
                    Role = "assistant",
                    ContentPreview = "The dashboard should surface analytics and recall health together.",
                    Timestamp = DateTime.UtcNow.AddMinutes(-10),
                    Similarity = 0.91f
                }
            ]);
        _analyticsService
            .Setup(service => service.GetConversationRecallOverviewAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationRecallOverview
            {
                EmbeddedMessages = 9,
                PendingMessageEmbeddings = 1,
                RecallReadyConversations = 4,
                LastEmbeddedAt = DateTime.UtcNow.AddMinutes(-2)
            });

        var viewModel = CreateViewModel();
        viewModel.RecallQuery = "dashboard analytics";

        await viewModel.RunConversationRecallCommand.ExecuteAsync(null);

        viewModel.ConversationRecallResults.Should().ContainSingle();
        viewModel.ConversationRecallResults[0].ConversationId.Should().Be(7);
        viewModel.ConversationRecallResults[0].ConversationTitle.Should().Be("Analytics roadmap");
        viewModel.ConversationRecallResults[0].SourceLabel.Should().StartWith("Assistant, ");
        viewModel.RecallStatusMessage.Should().BeEmpty("the results speak for themselves");
        viewModel.RecallCoverage.Should().Be("Searchable messages: 9 of 10");
    }

    [Fact]
    public async Task LoadDataAsync_shows_the_stored_figures_before_the_summaries_are_refreshed()
    {
        SetupDefaultLoadDataDependencies();
        _analyticsService.Setup(service => service.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AnalyticsSummary { TotalConversations = 4, TotalDocuments = 12, DocumentsIndexedCount = 9 });
        var refresh = new TaskCompletionSource<int>();
        _conversationSummaryService
            .Setup(service => service.RefreshStaleSummariesAsync(4, It.IsAny<CancellationToken>()))
            .Returns(refresh.Task);
        var viewModel = CreateViewModel();

        var loading = viewModel.LoadDataAsync();

        // The model is still at work, and the page already has its figures.
        viewModel.IsLoading.Should().BeFalse();
        viewModel.IsRefreshingConversations.Should().BeTrue();
        viewModel.TotalConversations.Should().Be("4");
        viewModel.DocumentsIndexed.Should().Be("Indexed: 9 of 12");
        viewModel.RefreshCommand.CanExecute(null).Should().BeFalse();

        refresh.SetResult(0);
        await loading;

        viewModel.IsRefreshingConversations.Should().BeFalse();
        viewModel.RefreshCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Coming_back_while_the_summaries_are_refreshed_does_not_start_a_second_refresh()
    {
        var refresh = new TaskCompletionSource<int>();
        _conversationSummaryService
            .Setup(service => service.RefreshStaleSummariesAsync(4, It.IsAny<CancellationToken>()))
            .Returns(refresh.Task);
        var viewModel = CreateViewModel();

        var firstVisit = viewModel.LoadDataAsync();
        await viewModel.LoadDataAsync().WaitAsync(TimeSpan.FromSeconds(5));

        _conversationSummaryService.Verify(
            service => service.RefreshStaleSummariesAsync(4, It.IsAny<CancellationToken>()), Times.Once);
        viewModel.IsRefreshingConversations.Should().BeTrue();

        refresh.SetResult(0);
        await firstVisit;
        viewModel.IsRefreshingConversations.Should().BeFalse();
    }

    [Fact]
    public async Task LoadDataAsync_maps_workflow_intelligence_section()
    {
        SetupDefaultLoadDataDependencies();

        _analyticsService
            .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkflowIntelligenceOverview
            {
                TotalRuns = 4,
                SuccessfulRuns = 3,
                FailedOrCancelledRuns = 1,
                SuccessRate = 75.0,
                AverageRunDurationMs = 45000,
                ActiveWorkflowsRecently = 2,
                TopWorkflows =
                [
                    new WorkflowTopWorkflowMetric
                    {
                        WorkflowId = 7,
                        WorkflowName = "Research Brief",
                        Category = "Research",
                        RunCount = 3,
                        SuccessfulRuns = 2,
                        FailedOrCancelledRuns = 1,
                        SuccessRate = 66.7,
                        LastRunAt = DateTime.UtcNow.AddHours(-2)
                    }
                ],
                RecentRuns =
                [
                    new WorkflowRecentRunMetric
                    {
                        WorkflowRunId = 77,
                        WorkflowId = 7,
                        WorkflowName = "Research Brief",
                        Status = "failed",
                        StartedAt = DateTime.UtcNow.AddHours(-1),
                        DurationMs = 30000,
                        PreviewText = "Summarizer timed out during drafting.",
                        HasErrorPreview = true
                    }
                ]
            });
        _analyticsService
            .Setup(service => service.GetDailyWorkflowRunMetricsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new DailyMetric { Date = DateTime.UtcNow.Date.AddDays(-1), Count = 1 },
                new DailyMetric { Date = DateTime.UtcNow.Date, Count = 2 }
            ]);

        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();

        viewModel.WorkflowRunsTotal.Should().Be("4");
        viewModel.WorkflowSuccessRate.Should().Be("75%");
        viewModel.WorkflowAverageRunDuration.Should().Be("45 s");
        viewModel.WorkflowsUsedRecently.Should().Be("2");
        viewModel.HasWorkflowRuns.Should().BeTrue();
        viewModel.TopWorkflows.Should().ContainSingle();
        viewModel.TopWorkflows[0].WorkflowName.Should().Be("Research Brief");
        viewModel.TopWorkflows[0].UseLabel.Should().Be("Runs: 3, succeeded: 67%");
        viewModel.RecentWorkflowRuns.Should().ContainSingle();
        viewModel.RecentWorkflowRuns[0].StatusLabel.Should().Be("Failed");
        viewModel.RecentWorkflowRuns[0].TimeLabel.Should().EndWith(", 30 s");
        viewModel.RecentWorkflowRuns[0].PreviewText.Should().Contain("timed out");
    }

    [Fact]
    public async Task LoadDataAsync_consumes_pending_operations_conversation_request_and_focuses_summary()
    {
        SetupDefaultLoadDataDependencies();

        _operationsDrillInService
            .Setup(service => service.ConsumePendingConversationRequest())
            .Returns(new OperationsConversationDrillInRequest(9, "Opened conversation summary \"Analytics roadmap\" from Operations"));
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationIntelligenceOverview
            {
                SummarizedConversations = 2,
                CurrentSnapshots = 2,
                RecentSummaries =
                [
                    new ConversationSummaryMetric
                    {
                        ConversationId = 4,
                        Title = "Persistent memory rollout",
                        PreviewText = "Durable summaries are now visible in chat and analytics.",
                        KeyPoints = ["Persistent memory", "Analytics surface"],
                        GeneratedAt = DateTime.UtcNow.AddMinutes(-30),
                        CoveredMessageCount = 5
                    },
                    new ConversationSummaryMetric
                    {
                        ConversationId = 9,
                        Title = "Analytics roadmap",
                        PreviewText = "Operations should deep-link the relevant summary card.",
                        KeyPoints = ["Operations drill-in", "Focused summary"],
                        GeneratedAt = DateTime.UtcNow.AddMinutes(-10),
                        CoveredMessageCount = 6
                    }
                ]
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();

        viewModel.RecentConversationSummaries.Should().HaveCount(2);
        viewModel.FocusedConversationSummaryId.Should().Be(9);
        viewModel.FocusedConversationSourceLabel.Should().Contain("Analytics roadmap");
        viewModel.RecentConversationSummaries[0].ConversationId.Should().Be(9);
        viewModel.RecentConversationSummaries[1].ConversationId.Should().Be(4);
    }

    [Fact]
    public async Task DismissFocusedConversationLandingCommand_clears_the_landing()
    {
        SetupDefaultLoadDataDependencies();

        _operationsDrillInService
            .Setup(service => service.ConsumePendingConversationRequest())
            .Returns(new OperationsConversationDrillInRequest(9, "Opened conversation summary \"Analytics roadmap\" from Operations"));
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationIntelligenceOverview
            {
                SummarizedConversations = 2,
                CurrentSnapshots = 2,
                RecentSummaries =
                [
                    new ConversationSummaryMetric
                    {
                        ConversationId = 4,
                        Title = "Persistent memory rollout",
                        PreviewText = "Durable summaries are now visible in chat and analytics.",
                        KeyPoints = ["Persistent memory", "Analytics surface"],
                        GeneratedAt = DateTime.UtcNow.AddMinutes(-30),
                        CoveredMessageCount = 5
                    },
                    new ConversationSummaryMetric
                    {
                        ConversationId = 9,
                        Title = "Analytics roadmap",
                        PreviewText = "Operations should deep-link the relevant summary card.",
                        KeyPoints = ["Operations drill-in", "Focused summary"],
                        GeneratedAt = DateTime.UtcNow.AddMinutes(-10),
                        CoveredMessageCount = 6
                    }
                ]
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();
        viewModel.DismissFocusedConversationLandingCommand.Execute(null);

        viewModel.FocusedConversationSummaryId.Should().Be(0);
        viewModel.FocusedConversationSourceLabel.Should().BeEmpty();
        viewModel.RefreshFocusedConversationSummaryCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task RefreshCommand_preserves_focused_conversation_landing_until_dismissed()
    {
        SetupDefaultLoadDataDependencies();

        _operationsDrillInService
            .SetupSequence(service => service.ConsumePendingConversationRequest())
            .Returns(new OperationsConversationDrillInRequest(9, "Opened conversation summary \"Analytics roadmap\" from Operations"))
            .Returns((OperationsConversationDrillInRequest?)null);
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationIntelligenceOverview
            {
                SummarizedConversations = 2,
                CurrentSnapshots = 2,
                RecentSummaries =
                [
                    new ConversationSummaryMetric
                    {
                        ConversationId = 4,
                        Title = "Persistent memory rollout",
                        PreviewText = "Durable summaries are now visible in chat and analytics.",
                        KeyPoints = ["Persistent memory", "Analytics surface"],
                        GeneratedAt = DateTime.UtcNow.AddMinutes(-30),
                        CoveredMessageCount = 5
                    },
                    new ConversationSummaryMetric
                    {
                        ConversationId = 9,
                        Title = "Analytics roadmap",
                        PreviewText = "Operations should deep-link the relevant summary card.",
                        KeyPoints = ["Operations drill-in", "Focused summary"],
                        GeneratedAt = DateTime.UtcNow.AddMinutes(-10),
                        CoveredMessageCount = 6
                    }
                ]
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.FocusedConversationSummaryId.Should().Be(9);
        viewModel.FocusedConversationSourceLabel.Should().Contain("Analytics roadmap");
        viewModel.RecentConversationSummaries[0].ConversationId.Should().Be(9);
    }

    [Fact]
    public async Task RefreshFocusedConversationSummaryCommand_resolves_focused_summary_after_successful_refresh()
    {
        SetupDefaultLoadDataDependencies();

        _operationsDrillInService
            .SetupSequence(service => service.ConsumePendingConversationRequest())
            .Returns(new OperationsConversationDrillInRequest(9, "Opened conversation summary \"Analytics roadmap\" from Operations"))
            .Returns((OperationsConversationDrillInRequest?)null);
        var staleOverview = new ConversationIntelligenceOverview
        {
            SummarizedConversations = 2,
            CurrentSnapshots = 2,
            StaleConversations = 1,
            PendingRefreshes = 1,
            RecentSummaries =
            [
                new ConversationSummaryMetric
                {
                    ConversationId = 4,
                    Title = "Persistent memory rollout",
                    PreviewText = "Durable summaries are now visible in chat and analytics.",
                    KeyPoints = ["Persistent memory", "Analytics surface"],
                    GeneratedAt = DateTime.UtcNow.AddMinutes(-30),
                    CoveredMessageCount = 5
                },
                new ConversationSummaryMetric
                {
                    ConversationId = 9,
                    Title = "Analytics roadmap",
                    PreviewText = "Operations should deep-link the relevant summary card.",
                    KeyPoints = ["Operations drill-in", "Focused summary"],
                    GeneratedAt = DateTime.UtcNow.AddMinutes(-10),
                    CoveredMessageCount = 6,
                    PendingMessageCount = 2,
                    IsStale = true
                }
            ]
        };
        var refreshedOverview = new ConversationIntelligenceOverview
        {
            SummarizedConversations = 2,
            CurrentSnapshots = 3,
            RecentSummaries =
            [
                new ConversationSummaryMetric
                {
                    ConversationId = 4,
                    Title = "Persistent memory rollout",
                    PreviewText = "Durable summaries are now visible in chat and analytics.",
                    KeyPoints = ["Persistent memory", "Analytics surface"],
                    GeneratedAt = DateTime.UtcNow.AddMinutes(-30),
                    CoveredMessageCount = 5
                },
                new ConversationSummaryMetric
                {
                    ConversationId = 9,
                    Title = "Analytics roadmap",
                    PreviewText = "The durable summary was refreshed from the latest thread tail.",
                    KeyPoints = ["Operations drill-in", "Refreshed summary"],
                    GeneratedAt = DateTime.UtcNow.AddMinutes(-1),
                    CoveredMessageCount = 8
                }
            ]
        };

        // The page reads this more than once, so the answer follows the refresh, not a count.
        var isRefreshed = false;
        _conversationSummaryService
            .Setup(service => service.RefreshConversationSummaryAsync(9, It.IsAny<CancellationToken>()))
            .Callback(() => isRefreshed = true)
            .ReturnsAsync(true);
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => isRefreshed ? refreshedOverview : staleOverview);

        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();
        await viewModel.RefreshFocusedConversationSummaryCommand.ExecuteAsync(null);

        _conversationSummaryService.Verify(
            service => service.RefreshConversationSummaryAsync(9, It.IsAny<CancellationToken>()),
            Times.Once);
        viewModel.FocusedConversationSummaryId.Should().Be(0);
        viewModel.FocusedConversationSourceLabel.Should().BeEmpty();
        viewModel.SummaryResultMessage.Should().Be("Summary updated: Analytics roadmap");
        viewModel.SummaryResultStatus.Should().Be("success");
    }

    [Fact]
    public async Task LoadDataAsync_leaves_out_every_section_with_nothing_in_it()
    {
        SetupDefaultLoadDataDependencies();
        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();

        viewModel.HasError.Should().BeFalse();
        viewModel.HasTotals.Should().BeTrue("a count of nothing is still a count");
        viewModel.HasActivity.Should().BeFalse();
        viewModel.HasWorkflowRuns.Should().BeFalse();
        viewModel.HasPerformanceData.Should().BeFalse();
        viewModel.ModelUsage.Should().BeEmpty();
        viewModel.FileTypes.Should().BeEmpty();
        viewModel.HasConversationSummaries.Should().BeFalse();
        viewModel.HasThemes.Should().BeFalse();
        viewModel.HasSearchableMessages.Should().BeFalse();
    }

    [Fact]
    public async Task LoadDataAsync_leaves_out_a_section_that_cannot_be_read_and_says_so()
    {
        SetupDefaultLoadDataDependencies();
        _analyticsService.Setup(service => service.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is locked"));
        _analyticsService.Setup(service => service.GetPerformanceMetricsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PerformanceMetrics { AverageResponseTimeMs = 1500 });
        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();

        viewModel.HasError.Should().BeTrue();
        viewModel.HasTotals.Should().BeFalse("zeros nobody counted would read as facts");
        viewModel.HasPerformanceData.Should().BeTrue("one failed section does not take the others with it");
        viewModel.PerfAverage.Should().Be("1.5 s");
    }

    [Fact]
    public async Task LoadDataAsync_puts_each_activity_strip_in_words()
    {
        SetupDefaultLoadDataDependencies();
        _analyticsService
            .Setup(service => service.GetDailyConversationMetricsAsync(30, It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new DailyMetric { Date = new DateTime(2026, 4, 21), Count = 3 },
                new DailyMetric { Date = new DateTime(2026, 4, 22), Count = 0 },
                new DailyMetric { Date = new DateTime(2026, 4, 23), Count = 2 }
            ]);
        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();

        viewModel.HasActivity.Should().BeTrue();
        viewModel.Activity.Select(strip => strip.Name)
            .Should().Equal("Conversations", "Documents imported", "Searches", "Workflow runs");
        var conversations = viewModel.Activity[0];
        conversations.Total.Should().Be("5");
        conversations.Peak.Should().Be("Busiest day: 3");
        conversations.Summary.Should().Be("Conversations, last 30 days: 5. Busiest day: Apr 21, 3.");
        conversations.Days.Select(day => day.Tooltip).Should().Equal("Apr 21: 3", "Apr 22: 0", "Apr 23: 2");
        viewModel.Activity[2].Peak.Should().BeEmpty();
        viewModel.Activity[2].Summary.Should().Be("Searches, last 30 days: none.");
        viewModel.FirstActivityDay.Should().Be("Apr 21");
        viewModel.LastActivityDay.Should().Be("Apr 23");
    }

    [Fact]
    public async Task LoadDataAsync_lists_the_largest_document_types_and_adds_up_the_rest()
    {
        SetupDefaultLoadDataDependencies();
        _analyticsService
            .Setup(service => service.GetFileTypeDistributionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { ("pdf", 6), ("md", 5), ("txt", 4), ("docx", 2), ("png", 1), ("cs", 1), ("csv", 1) }
                .Select(type => new FileTypeMetric
                {
                    FileType = type.Item1,
                    Count = type.Item2,
                    TotalSizeBytes = 1024,
                    Percentage = type.Item2 * 5
                }).ToList());
        var viewModel = CreateViewModel();

        await viewModel.LoadDataAsync();

        viewModel.FileTypes.Select(type => type.Name).Should().Equal("PDF", "MD", "TXT", "DOCX", "PNG", "Other");
        viewModel.FileTypes[^1].Detail.Should().StartWith("Files: 2, 2");
        viewModel.FileTypes[^1].PercentageLabel.Should().Be("10%");
        viewModel.FileTypes.Sum(type => type.Percentage).Should().Be(100);
    }

    [Fact]
    public async Task LoadDataAsync_shows_labels_in_the_users_language()
    {
        SetupDefaultLoadDataDependencies();
        _analyticsService
            .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkflowIntelligenceOverview
            {
                TotalRuns = 1,
                RecentRuns =
                [
                    new WorkflowRecentRunMetric
                    {
                        WorkflowRunId = 5,
                        WorkflowId = 1,
                        WorkflowName = "Digest",
                        Status = "completed",
                        StartedAt = DateTime.UtcNow.AddHours(-3),
                        DurationMs = 1500
                    }
                ]
            });
        var german = ReswLocalization.For("de");
        var viewModel = CreateViewModel(german);

        await viewModel.LoadDataAsync();

        viewModel.WorkflowSuccessRate.Should().Be(german.GetString("Ana_NotAvailable")).And.NotBe("N/A");
        viewModel.PerfTokensPerSecond.Should().Be(german.GetString("Ana_NotAvailable"));
        viewModel.RecentWorkflowRuns.Should().ContainSingle();
        viewModel.RecentWorkflowRuns[0].StatusLabel.Should().Be(german.GetString("Ana_RunStatusCompleted"));
        viewModel.RecentWorkflowRuns[0].TimeLabel.Should()
            .EndWith($", {FormatHelper.FormatDuration(1500)}");
    }
}
