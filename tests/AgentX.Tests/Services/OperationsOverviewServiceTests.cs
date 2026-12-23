using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Services.Analytics;
using AgentX.Core.Services.Analytics.Models;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Indexing;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Plugins;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Sync.Models;
using AgentX.Core.Services.Workflows;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services;

public sealed class OperationsOverviewServiceTests
{
    private readonly Mock<IAnalyticsService> _analyticsService = new();
    private readonly Mock<IDocumentService> _documentService = new();
    private readonly Mock<IIndexingService> _indexingService = new();
    private readonly Mock<IInboxService> _inboxService = new();
    private readonly Mock<IPluginService> _pluginService = new();
    private readonly Mock<ISyncService> _syncService = new();
    private readonly Mock<IWorkflowService> _workflowService = new();
    private readonly ILogger _logger = Log.ForContext<OperationsOverviewServiceTests>();

    [Fact]
    public async Task GetSnapshotAsync_maps_connector_backlog_and_workflow_cards()
    {
        ArrangeBusyWorkspace();
        var sut = CreateSut();

        var snapshot = await sut.GetSnapshotAsync();

        snapshot.ConversationIntelligence.Count.Should().Be(5);
        snapshot.ConversationIntelligence.Status.Should().Be("Summaries are up to date");
        snapshot.RecentConversationSummaries.Should().ContainSingle();
        snapshot.RecentConversationSummaries[0].Title.Should().Be("Durable memory rollout");

        snapshot.SyncHealth.Status.Should().Be("Changes to send: 2");
        snapshot.RecentSyncPasses.Should().ContainSingle();
        snapshot.RecentSyncPasses[0].Title.Should().Be("Import");

        snapshot.IngestionBacklog.Count.Should().Be(4);
        snapshot.IngestionBacklog.Status.Should().Be("Waiting to be sorted: 4");
        snapshot.IngestionBacklog.Detail.Should().BeEmpty("the Open Inbox key says it");
        snapshot.PendingInboxItems.Should().ContainSingle();
        snapshot.PendingInboxItems[0].Title.Should().Be("Board update.docx");
        snapshot.RecentImportedDocuments.Should().HaveCount(3);
        snapshot.RecentImportedDocuments[0].DocumentId.Should().Be(503);
        snapshot.RecentImportedDocuments[0].HealthStatus.Should().Be("Cannot be searched");
        snapshot.RecentImportedDocuments[1].DocumentId.Should().Be(502);
        snapshot.RecentImportedDocuments[1].HealthStatus.Should().Be("Searchable");
        snapshot.RecentImportedDocuments[2].DocumentId.Should().Be(501);
        snapshot.RecentImportedDocuments[2].HealthStatus.Should().Be("Waiting to be indexed");

        snapshot.Connectors.Status.Should().Be("Connectors enabled: 2");
        snapshot.Connectors.Detail.Should().BeEmpty("the list below names them");
        snapshot.ConnectorPreviews.Should().HaveCount(3);
        snapshot.ConnectorPreviews[0].Title.Should().Be("Calendar Connector");
        snapshot.ConnectorPreviews[0].IsEnabled.Should().BeTrue();
        snapshot.ConnectorPreviews[0].CanEnableFromOperations.Should().BeFalse();
        snapshot.ConnectorPreviews[2].Title.Should().Be("Slack Connector");
        snapshot.ConnectorPreviews[2].Status.Should().Be("Disabled");
        snapshot.ConnectorPreviews[2].CanEnableFromOperations.Should().BeTrue();

        snapshot.WorkflowActivity.Count.Should().Be(7);
        snapshot.WorkflowActivity.Status.Should().Be("No recent run failed");
        snapshot.RecentWorkflowRuns.Should().ContainSingle();
        snapshot.RecentWorkflowRuns[0].Status.Should().Be("Completed");
    }

    [Fact]
    public async Task GetSnapshotAsync_reports_what_each_status_means()
    {
        // Operations and the dashboard used to compare this text ("Needs Attention", "Failed",
        // "Not configured"), which breaks once it is translated; they read these kinds instead.
        ArrangeBusyWorkspace();

        var snapshot = await CreateSut().GetSnapshotAsync();

        snapshot.ConversationIntelligence.StatusKind.Should().Be(OperationsStatusKind.SummariesCurrent);
        snapshot.SyncHealth.StatusKind.Should().Be(OperationsStatusKind.SyncChangesPending);
        snapshot.IngestionBacklog.StatusKind.Should().Be(OperationsStatusKind.BacklogWaiting);
        snapshot.WorkflowActivity.StatusKind.Should().Be(OperationsStatusKind.WorkflowRunsFine);
        snapshot.Connectors.StatusKind.Should().Be(OperationsStatusKind.ConnectorsEnabled);
        snapshot.RecentSyncPasses[0].StatusKind.Should().Be(OperationsStatusKind.SyncPassSucceeded);
        snapshot.RecentWorkflowRuns[0].StatusKind.Should().Be(OperationsStatusKind.RunCompleted);
        snapshot.RecentWorkflowRuns[0].NeedsReview.Should().BeFalse();
        snapshot.ConnectorPreviews[2].StatusKind.Should().Be(OperationsStatusKind.ConnectorDisabled);
        snapshot.RecentImportedDocuments.Select(preview => preview.Health).Should().Equal(
            OperationsDocumentHealth.NeedsAttention,
            OperationsDocumentHealth.Searchable,
            OperationsDocumentHealth.Processing);
        snapshot.RecentImportedDocuments[0].CanRetryIndexingFromOperations.Should().BeTrue();
        snapshot.RecentImportedDocuments[1].CanRetryIndexingFromOperations.Should().BeFalse();
    }

    [Fact]
    public async Task GetSnapshotAsync_words_details_with_plain_punctuation()
    {
        ArrangeBusyWorkspace();

        var snapshot = await CreateSut().GetSnapshotAsync();

        snapshot.ConversationIntelligence.Detail.Should().Be("Conversations with a summary: 5");
        snapshot.RecentConversationSummaries[0].When.Should().Be("10m ago");
        snapshot.RecentSyncPasses[0].Detail.Should().Be("Changes: 12, took 2.8 s");
        snapshot.PendingInboxItems[0].Detail.Should().StartWith("Email Connector, Document, suggested for Leadership, ");
        snapshot.RecentImportedDocuments[0].Detail.Should().Be("Embedding request failed.");
        snapshot.RecentImportedDocuments[1].Detail.Should().StartWith("Calendar Connector, ");
        snapshot.RecentImportedDocuments[2].Detail.Should().Be("Email Connector, Email");
        snapshot.WorkflowActivity.Detail.Should().Be("Runs: 7, success rate: 86%, average time: 42 s");
        snapshot.ConnectorPreviews[0].Detail.Should().Be("Connector: Indexes meeting events and follow-up tasks.");
        AllTexts(snapshot).Should().NotContain(text => text.Contains('|'));
    }

    [Theory]
    [InlineData(OperationsStatusKind.NotRead, StatusTone.Warning)]
    [InlineData(OperationsStatusKind.SummariesWaiting, StatusTone.Warning)]
    [InlineData(OperationsStatusKind.SummariesCurrent, StatusTone.Success)]
    [InlineData(OperationsStatusKind.SummariesNone, StatusTone.Neutral)]
    [InlineData(OperationsStatusKind.SummaryRefreshError, StatusTone.Danger)]
    [InlineData(OperationsStatusKind.SyncNotConfigured, StatusTone.Neutral)]
    [InlineData(OperationsStatusKind.SyncRunning, StatusTone.Info)]
    [InlineData(OperationsStatusKind.SyncError, StatusTone.Danger)]
    [InlineData(OperationsStatusKind.SyncConflict, StatusTone.Warning)]
    [InlineData(OperationsStatusKind.SyncStandingBy, StatusTone.Success)]
    [InlineData(OperationsStatusKind.BacklogClear, StatusTone.Success)]
    [InlineData(OperationsStatusKind.WorkflowRunsToReview, StatusTone.Warning)]
    [InlineData(OperationsStatusKind.WorkflowsNotRun, StatusTone.Neutral)]
    [InlineData(OperationsStatusKind.RunFailed, StatusTone.Danger)]
    [InlineData(OperationsStatusKind.NoPluginsEnabled, StatusTone.Neutral)]
    [InlineData(OperationsStatusKind.ConnectorDisabled, StatusTone.Neutral)]
    public void Lamps_are_green_when_healthy_amber_when_waiting_red_at_fault_and_dark_when_off(
        OperationsStatusKind kind, StatusTone tone)
    {
        // The lamp follows the kind, so the wording (here one that names no tone) cannot change it.
        StatusToneResolver.Resolve(OperationsStatusTones.TokenFor(kind, "x")).Should().Be(tone);
    }

    [Fact]
    public async Task An_area_that_could_not_be_read_says_so()
    {
        // A failed read used to come back as an empty area: "Durable recall inactive", "Queue clear".
        ArrangeBusyWorkspace();
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is locked"));
        _inboxService.Setup(service => service.GetPendingCountAsync()).ThrowsAsync(new InvalidOperationException("database is locked"));
        _pluginService.Setup(service => service.GetInstalledPluginsAsync()).ThrowsAsync(new InvalidOperationException("database is locked"));

        var snapshot = await CreateSut().GetSnapshotAsync();

        foreach (var card in new[] { snapshot.ConversationIntelligence, snapshot.IngestionBacklog, snapshot.Connectors })
        {
            card.StatusKind.Should().Be(OperationsStatusKind.NotRead);
            card.Status.Should().Be("Could not be read");
            card.Detail.Should().BeEmpty();
        }

        snapshot.SyncHealth.StatusKind.Should().Be(OperationsStatusKind.SyncChangesPending, "the other areas are read all the same");
    }

    [Fact]
    public async Task The_areas_are_read_one_after_the_other()
    {
        // The services share one database context, which runs one query at a time.
        ArrangeBusyWorkspace();
        var firstRead = new TaskCompletionSource<ConversationIntelligenceOverview>();
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(firstRead.Task);

        var snapshot = CreateSut().GetSnapshotAsync();

        _inboxService.Verify(service => service.GetPendingCountAsync(), Times.Never);
        firstRead.SetResult(new ConversationIntelligenceOverview());
        (await snapshot).IngestionBacklog.Count.Should().Be(4);
    }

    [Fact]
    public async Task A_failed_sync_is_a_fault_that_needs_attention()
    {
        // The lamp stayed dark and the page counted nothing.
        ArrangeBusyWorkspace();
        _syncService.SetupGet(service => service.Status)
            .Returns(new SyncStatus { SyncState = SyncState.Error, ErrorMessage = "The network path was not found." });

        var snapshot = await CreateSut().GetSnapshotAsync();

        snapshot.SyncHealth.Status.Should().Be("The last sync failed");
        snapshot.SyncHealth.Detail.Should().Be("Check that the sync folder can be reached, then sync again.");
        snapshot.SyncHealth.StatusToneToken.Should().Be("failed");
        snapshot.SyncNeedsAttention.Should().BeTrue();
    }

    [Theory]
    [InlineData(12, 9, 0, 3, false)]
    [InlineData(12, 9, 2, 1, false)] // two are on their way and need nobody
    [InlineData(12, 9, 5, 0, false)] // the queue may hold a document that is being indexed again
    [InlineData(0, 0, 0, 0, true)]
    public async Task Documents_nobody_is_indexing_are_counted(
        long documents, int indexed, int queued, int unindexed, bool isEmpty)
    {
        ArrangeBusyWorkspace();
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(documents);
        _indexingService.Setup(service => service.GetIndexedDocumentCountAsync()).ReturnsAsync(indexed);
        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(queued);

        var snapshot = await CreateSut().GetSnapshotAsync();

        snapshot.UnindexedDocuments.Should().Be(unindexed);
        snapshot.VaultIsEmpty.Should().Be(isEmpty);
    }

    [Fact]
    public async Task Counts_that_cannot_be_read_claim_nothing()
    {
        ArrangeBusyWorkspace();
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(12);
        _indexingService.Setup(service => service.GetIndexedDocumentCountAsync())
            .ThrowsAsync(new InvalidOperationException("index unavailable"));

        var snapshot = await CreateSut().GetSnapshotAsync();

        snapshot.UnindexedDocuments.Should().Be(0);
        snapshot.VaultIsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task An_imported_document_that_left_the_vault_is_not_listed()
    {
        // It used to be listed with a Retry Index key that could only fail.
        ArrangeBusyWorkspace();
        _documentService.Setup(service => service.GetDocumentAsync(503)).ReturnsAsync((DocumentEntity?)null);

        var snapshot = await CreateSut().GetSnapshotAsync();

        snapshot.RecentImportedDocuments.Select(preview => preview.DocumentId).Should().Equal(502, 501);
        snapshot.DocumentToIndex.Should().BeNull();
    }

    [Fact]
    public async Task An_empty_workspace_reports_nothing_set_up()
    {
        ArrangeEmptyWorkspace();

        var snapshot = await CreateSut().GetSnapshotAsync();

        snapshot.SyncHealth.StatusKind.Should().Be(OperationsStatusKind.SyncNotConfigured);
        snapshot.Connectors.StatusKind.Should().Be(OperationsStatusKind.NoPluginsInstalled);
        snapshot.WorkflowActivity.StatusKind.Should().Be(OperationsStatusKind.WorkflowsNone);
        snapshot.ConversationIntelligence.StatusKind.Should().Be(OperationsStatusKind.SummariesNone);
        snapshot.IngestionBacklog.StatusKind.Should().Be(OperationsStatusKind.BacklogClear);

        // An empty list used to hold a stand-in row that looked like an entry and opened nothing.
        snapshot.RecentConversationSummaries.Should().BeEmpty();
        snapshot.RecentSyncPasses.Should().BeEmpty();
        snapshot.PendingInboxItems.Should().BeEmpty();
        snapshot.RecentImportedDocuments.Should().BeEmpty();
        snapshot.RecentWorkflowRuns.Should().BeEmpty();
        snapshot.ConnectorPreviews.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSnapshotAsync_reads_every_text_from_the_resources()
    {
        // Resource lookups come back as their keys, so any English left in code would show.
        ArrangeBusyWorkspace();
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => $"<{key}>");
        localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>()))
            .Returns((string key, object[] args) => $"<{key}>");

        var snapshot = await CreateSut(localization.Object).GetSnapshotAsync();

        snapshot.ConversationIntelligence.Status.Should().Be("<Ops_SummariesCurrent>");
        snapshot.ConversationIntelligence.Detail.Should().Be("<Ops_SummariesWritten>");
        snapshot.SyncHealth.Status.Should().Be("<Ops_SyncChangesPending>");
        snapshot.SyncHealth.Detail.Should().Be("<Ops_SyncScopeFull>");
        snapshot.RecentSyncPasses[0].Title.Should().Be("<Sync_HistoryDirectionImport>");
        snapshot.RecentImportedDocuments[1].HealthStatus.Should().Be("<Ops_HealthSearchable>");
        snapshot.RecentWorkflowRuns[0].Status.Should().Be("<Ops_RunCompleted>");
        snapshot.ConnectorPreviews[2].Status.Should().Be("<Ops_ConnectorDisabled>");

        // The colors do not depend on the text.
        snapshot.SyncHealth.StatusToneToken.Should().Be("pending");
        snapshot.RecentImportedDocuments[0].HealthToneToken.Should().Be("failed");
        snapshot.RecentWorkflowRuns[0].StatusToneToken.Should().Be("success");
    }

    private static IEnumerable<string> AllTexts(OperationsOverviewSnapshot snapshot)
    {
        foreach (var card in new[]
                 {
                     snapshot.ConversationIntelligence, snapshot.SyncHealth, snapshot.IngestionBacklog,
                     snapshot.WorkflowActivity, snapshot.Connectors,
                 })
        {
            yield return card.Status;
            yield return card.Detail;
        }

        foreach (var p in snapshot.RecentConversationSummaries) { yield return p.Title; yield return p.Status; yield return p.Detail; }
        foreach (var p in snapshot.RecentSyncPasses) { yield return p.Title; yield return p.Status; yield return p.Detail; }
        foreach (var p in snapshot.PendingInboxItems) { yield return p.Title; yield return p.Detail; }
        foreach (var p in snapshot.RecentImportedDocuments) { yield return p.Title; yield return p.HealthStatus; yield return p.Detail; }
        foreach (var p in snapshot.RecentWorkflowRuns) { yield return p.Title; yield return p.Status; yield return p.Detail; }
        foreach (var p in snapshot.ConnectorPreviews) { yield return p.Title; yield return p.Status; yield return p.Detail; }
    }

    /// <summary>A fresh install: nothing summarized, synced, imported, run or installed.</summary>
    private void ArrangeEmptyWorkspace()
    {
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationIntelligenceOverview());
        _analyticsService
            .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkflowIntelligenceOverview());
        _inboxService.Setup(service => service.GetPendingCountAsync()).ReturnsAsync(0);
        _inboxService.Setup(service => service.GetAllItemsAsync(It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(Array.Empty<InboxItemEntity>());
        _syncService.SetupGet(service => service.Status).Returns(new SyncStatus());
        _syncService.Setup(service => service.GetConfigurationAsync()).ReturnsAsync((SyncConfiguration?)null);
        _syncService.Setup(service => service.GetSyncHistoryAsync(3)).ReturnsAsync(Array.Empty<SyncLogEntity>());
        _pluginService.Setup(service => service.GetInstalledPluginsAsync()).ReturnsAsync(Array.Empty<PluginEntity>());
        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(Array.Empty<WorkflowEntity>());
    }

    [Fact]
    public async Task Reading_the_snapshot_leaves_the_ui_thread_free()
    {
        ArrangeBusyWorkspace();
        using var ui = new SingleThreadSynchronizationContext();
        var readOn = new List<int>();
        _inboxService.Setup(service => service.GetPendingCountAsync())
            .Callback(() => readOn.Add(Environment.CurrentManagedThreadId))
            .ReturnsAsync(4);

        await ui.RunAsync(() => CreateSut().GetSnapshotAsync());

        readOn.Should().ContainSingle().Which.Should().NotBe(ui.ThreadId);
    }

    private OperationsOverviewService CreateSut(ILocalizationService? localization = null) =>
        new(
            _analyticsService.Object,
            _documentService.Object,
            _indexingService.Object,
            _inboxService.Object,
            _pluginService.Object,
            _syncService.Object,
            _workflowService.Object,
            localization ?? ReswLocalization.For(),
            _logger);

    /// <summary>A workspace with activity in every area: summaries, sync, inbox, imports, workflows and plugins.</summary>
    private void ArrangeBusyWorkspace()
    {
        _analyticsService
            .Setup(service => service.GetConversationIntelligenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationIntelligenceOverview
            {
                SummarizedConversations = 5,
                CurrentSnapshots = 6,
                RecentSummaries =
                [
                    new ConversationSummaryMetric
                    {
                        ConversationId = 101,
                        Title = "Durable memory rollout",
                        PreviewText = "Persistent summary coverage is catching the latest recall state.",
                        GeneratedAt = DateTime.UtcNow.AddMinutes(-10),
                        CoveredMessageCount = 9
                    }
                ]
            });

        _analyticsService
            .Setup(service => service.GetWorkflowIntelligenceOverviewAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int maxRecentRuns, int _, int _, CancellationToken _) => new WorkflowIntelligenceOverview
            {
                TotalRuns = 7,
                SuccessfulRuns = 6,
                FailedOrCancelledRuns = 1,
                SuccessRate = 85.7,
                AverageRunDurationMs = 42000,
                ActiveWorkflowsRecently = 2,
                TopWorkflows =
                [
                    new WorkflowTopWorkflowMetric
                    {
                        WorkflowId = 1,
                        WorkflowName = "Research Briefing",
                        Category = "Research",
                        RunCount = 4,
                        SuccessfulRuns = 3,
                        FailedOrCancelledRuns = 1,
                        SuccessRate = 75.0,
                        LastRunAt = DateTime.UtcNow.AddHours(-3)
                    }
                ],
                // As the real service does: asked for none, it returns none.
                RecentRuns = maxRecentRuns == 0 ? [] :
                [
                    new WorkflowRecentRunMetric
                    {
                        WorkflowRunId = 77,
                        WorkflowId = 1,
                        WorkflowName = "Research Briefing",
                        Status = "completed",
                        StartedAt = DateTime.UtcNow.AddMinutes(-7),
                        CompletedAt = DateTime.UtcNow.AddMinutes(-5),
                        DurationMs = 42000,
                        PreviewText = "Executive summary and key findings generated successfully."
                    }
                ]
            });

        _inboxService.Setup(service => service.GetPendingCountAsync())
            .ReturnsAsync(4);
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, 3))
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 22,
                    FileName = "Board update.docx",
                    FileType = "Document",
                    SourceType = "email-connector",
                    SuggestedCollectionName = "Leadership",
                    AddedAt = DateTime.UtcNow.AddMinutes(-12)
                }
            ]);
        _inboxService.Setup(service => service.GetAllItemsAsync("accepted", 0, 8))
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 30,
                    DocumentId = 501,
                    FileName = "Sprint planning email",
                    FileType = "EmailMessage",
                    SourceType = "email-connector",
                    AddedAt = DateTime.UtcNow.AddMinutes(-30),
                    ProcessedAt = DateTime.UtcNow.AddMinutes(-28)
                },
                new InboxItemEntity
                {
                    Id = 31,
                    DocumentId = 502,
                    FileName = "Quarterly roadmap meeting",
                    FileType = "CalendarEvent",
                    SourceType = "calendar-connector",
                    AddedAt = DateTime.UtcNow.AddMinutes(-20),
                    ProcessedAt = DateTime.UtcNow.AddMinutes(-18)
                },
                new InboxItemEntity
                {
                    Id = 32,
                    DocumentId = 503,
                    FileName = "Customer escalation thread",
                    FileType = "EmailMessage",
                    SourceType = "email-connector",
                    AddedAt = DateTime.UtcNow.AddMinutes(-16),
                    ProcessedAt = DateTime.UtcNow.AddMinutes(-14)
                }
            ]);

        _documentService.Setup(service => service.GetDocumentAsync(501))
            .ReturnsAsync(new DocumentEntity
            {
                Id = 501,
                FileName = "Sprint planning email",
                IndexingStatus = "pending",
                ChunkCount = 0
            });
        _documentService.Setup(service => service.GetDocumentAsync(502))
            .ReturnsAsync(new DocumentEntity
            {
                Id = 502,
                FileName = "Quarterly roadmap meeting",
                IndexingStatus = "completed",
                ChunkCount = 8,
                LastIndexedAt = DateTime.UtcNow.AddMinutes(-12)
            });
        _documentService.Setup(service => service.GetDocumentAsync(503))
            .ReturnsAsync(new DocumentEntity
            {
                Id = 503,
                FileName = "Customer escalation thread",
                IndexingStatus = "failed",
                ChunkCount = 0,
                IndexingError = "Embedding request failed."
            });

        _syncService.SetupGet(service => service.Status)
            .Returns(new SyncStatus
            {
                SyncState = SyncState.Idle,
                PendingChanges = 2
            });
        _syncService.Setup(service => service.GetConfigurationAsync())
            .ReturnsAsync(new SyncConfiguration
            {
                SyncFolderPath = @"C:\Sync",
                EncryptionKey = "secret",
                SyncScope = SyncScope.All
            });
        _syncService.Setup(service => service.GetSyncHistoryAsync(3))
            .ReturnsAsync(
            [
                new SyncLogEntity
                {
                    Id = 9,
                    Direction = "import",
                    ChangesApplied = 12,
                    ConflictsDetected = 0,
                    DurationMs = 2800,
                    SyncedAt = DateTime.UtcNow.AddMinutes(-9),
                    IsSuccess = true
                }
            ]);

        _pluginService.Setup(service => service.GetInstalledPluginsAsync())
            .ReturnsAsync(
            [
                new PluginEntity
                {
                    Id = 1,
                    PluginId = "com.agentx.email",
                    Name = "Email Connector",
                    PluginType = "DataConnector",
                    Description = "Brings inbox mail into Agent-X for triage and search.",
                    IsEnabled = true
                },
                new PluginEntity
                {
                    Id = 2,
                    PluginId = "com.agentx.calendar",
                    Name = "Calendar Connector",
                    PluginType = "DataConnector",
                    Description = "Indexes meeting events and follow-up tasks.",
                    IsEnabled = true
                },
                new PluginEntity
                {
                    Id = 3,
                    PluginId = "com.agentx.slack",
                    Name = "Slack Connector",
                    PluginType = "DataConnector",
                    Description = "Brings team notifications into the workspace.",
                    IsEnabled = false
                },
                new PluginEntity
                {
                    Id = 4,
                    PluginId = "com.agentx.workflowstep",
                    Name = "Workflow Step Kit",
                    PluginType = "WorkflowStep",
                    IsEnabled = false
                }
            ]);

        _workflowService.Setup(service => service.GetAllWorkflowsAsync(It.IsAny<bool>()))
            .ReturnsAsync(
            [
                new WorkflowEntity { Id = 1, Name = "Research Briefing", IsEnabled = true },
                new WorkflowEntity { Id = 2, Name = "Inbox Cleanup", IsEnabled = true }
            ]);
    }
}
