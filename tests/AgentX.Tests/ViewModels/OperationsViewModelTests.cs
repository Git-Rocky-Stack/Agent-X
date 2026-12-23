using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Localization;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class OperationsViewModelTests
{
    private readonly Mock<IOperationsActionService> _operationsActionService = new();
    private readonly Mock<IOperationsDrillInService> _operationsDrillInService = new();
    private readonly Mock<IOperationsOverviewService> _operationsOverviewService = new();

    [Fact]
    public async Task LoadAsync_maps_snapshot_and_builds_summary()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 5,
                    Status = "Durable recall current",
                    StatusKind = OperationsStatusKind.SummariesCurrent,
                    Detail = "6 stored snapshots | latest 10 minutes ago"
                },
                RecentConversationSummaries =
                [
                    new OperationsConversationPreview
                    {
                        ConversationId = 42,
                        Title = "Durable memory rollout",
                        Status = "Current",
                        StatusKind = OperationsStatusKind.SummaryCurrent,
                        Detail = "Persistent summary coverage is catching the latest recall state."
                    }
                ],
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Syncing the full workspace."
                },
                RecentSyncPasses =
                [
                    new OperationsSyncPreview
                    {
                        Title = "Import sync",
                        Status = "Success",
                        StatusKind = OperationsStatusKind.SyncPassSucceeded,
                        Detail = "12 changes | 3s | 9 minutes ago"
                    }
                ],
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "Queue clear",
                    StatusKind = OperationsStatusKind.BacklogClear,
                    Detail = "Connector and watch-folder imports will surface here."
                },
                PendingInboxItems =
                [
                    new OperationsInboxPreview
                    {
                        Title = "Board update.docx",
                        Detail = "Document | suggest Leadership | 12 minutes ago"
                    }
                ],
                RecentImportedDocuments =
                [
                    new OperationsImportedDocumentPreview
                    {
                        DocumentId = 501,
                        Title = "Sprint planning email",
                        HealthStatus = "Searchable",
                        Health = OperationsDocumentHealth.Searchable,
                        Detail = "Email Message | vaulted 28 minutes ago"
                    }
                ],
                WorkflowActivity = new OperationsCardSnapshot
                {
                    Count = 7,
                    Status = "86% success rate",
                    StatusKind = OperationsStatusKind.WorkflowRunsFine,
                    Detail = "Top workflow: Research Briefing | 4 runs"
                },
                RecentWorkflowRuns =
                [
                    new OperationsWorkflowRunPreview
                    {
                        Title = "Research Briefing",
                        Status = "Completed",
                        StatusKind = OperationsStatusKind.RunCompleted,
                        Detail = "Executive summary and key findings generated successfully."
                    }
                ],
                Connectors = new OperationsCardSnapshot
                {
                    Count = 2,
                    Status = "2 connectors enabled",
                    StatusKind = OperationsStatusKind.ConnectorsEnabled,
                    Detail = "Email Connector | Calendar Connector"
                },
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = true,
                        CanEnableFromOperations = false,
                        Title = "Email Connector",
                        Status = "Enabled",
                        StatusKind = OperationsStatusKind.ConnectorEnabled,
                        Detail = "Connector | Brings inbox mail into Agent-X for triage and search."
                    }
                ]
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.SummaryHeadline.Should().Be("Nothing needs attention");
        viewModel.SummaryDetail.Should().BeEmpty();
        viewModel.ConversationIntelligence.Count.Should().Be(5);
        viewModel.RecentConversationSummaries.Should().ContainSingle();
        viewModel.RecentImportedDocuments.Should().ContainSingle();
        viewModel.RecentImportedDocuments.Single().HealthStatus.Should().Be("Searchable");
        viewModel.RecentWorkflowRuns.Should().ContainSingle();
        viewModel.Connectors.Status.Should().Be("2 connectors enabled");
        viewModel.ConnectorPreviews.Should().ContainSingle();
        viewModel.NextSteps.Should().BeEmpty("nothing needs a fix");
        viewModel.HasSnapshot.Should().BeTrue();
        viewModel.HasError.Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_flags_attention_when_backlog_or_sync_need_work()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 4,
                    Status = "1 refresh pending",
                    StatusKind = OperationsStatusKind.SummariesWaiting,
                    Detail = "4 stored snapshots"
                },
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Collaborative sync is off",
                    StatusKind = OperationsStatusKind.SyncNotConfigured,
                    Detail = "Configure a shared folder."
                },
                InboxItemsWithoutPreview = 3,
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 3,
                    Status = "3 items awaiting triage",
                    StatusKind = OperationsStatusKind.BacklogWaiting,
                    Detail = "Open Smart Inbox to triage imports."
                },
                WorkflowActivity = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "Ready to automate",
                    StatusKind = OperationsStatusKind.WorkflowsNone,
                    Detail = "Create or launch a workflow."
                },
                Connectors = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "No plugins installed",
                    StatusKind = OperationsStatusKind.NoPluginsInstalled,
                    Detail = "Install or enable plugins."
                }
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.SummaryHeadline.Should().Be("Needs attention: 2");
        viewModel.SummaryDetail.Should().Be("Conversation Summaries, Smart Inbox", "sync that was never set up is no fault");
        viewModel.NextSteps.Select(action => action.Kind)
            .Should().Equal(
                NextStepKind.Navigate,
                NextStepKind.GenerateInboxPreviews,
                NextStepKind.RefreshConversationSummaries,
                NextStepKind.Navigate,
                NextStepKind.Navigate,
                NextStepKind.Navigate);
        viewModel.NextSteps.Select(action => action.Route).Should().Equal(
            ["Inbox", "Inbox", "Analytics", "PluginManager", "SyncSettings", "Workflows"],
            "what could still be set up comes after what is waiting");
    }

    [Fact]
    public async Task LoadAsync_reads_the_kinds_so_translated_text_keeps_the_attention_logic()
    {
        // The snapshot text is in the user's language. Attention, the guided actions, Sync Now
        // and the badge colors used to key off English words in it.
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 4,
                    Status = "1 Aktualisierung ausstehend",
                    StatusKind = OperationsStatusKind.SummariesWaiting
                },
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Collaborative Sync ist aus",
                    StatusKind = OperationsStatusKind.SyncNotConfigured
                },
                IngestionBacklog = new OperationsCardSnapshot { Count = 0, StatusKind = OperationsStatusKind.BacklogClear },
                RecentImportedDocuments =
                [
                    new OperationsImportedDocumentPreview
                    {
                        DocumentId = 501,
                        Title = "Sprint.eml",
                        HealthStatus = "Handlungsbedarf",
                        Health = OperationsDocumentHealth.NeedsAttention
                    }
                ],
                RecentWorkflowRuns =
                [
                    new OperationsWorkflowRunPreview
                    {
                        WorkflowId = 3,
                        RunId = 9,
                        Title = "Recherche",
                        Status = "Fehlgeschlagen",
                        StatusKind = OperationsStatusKind.RunFailed
                    }
                ],
                WorkflowActivity = new OperationsCardSnapshot { Count = 1, StatusKind = OperationsStatusKind.WorkflowRunsFine },
                Connectors = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "Keine Plugins installiert",
                    StatusKind = OperationsStatusKind.NoPluginsInstalled
                }
            });
        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.SummaryHeadline.Should().Be("Needs attention: 3");
        viewModel.NextSteps.Select(action => action.Kind).Should().Equal(
            NextStepKind.Navigate,
            NextStepKind.RetryImportedDocumentIndexing,
            NextStepKind.RefreshConversationSummaries,
            NextStepKind.Navigate,
            NextStepKind.Navigate);
        viewModel.NextSteps[0].Route.Should().Be("Workflows", "a failed run comes first");
        viewModel.ConversationIntelligence.StatusToneToken.Should().Be("pending");
        viewModel.SyncHealth.StatusToneToken.Should().Be("idle");
    }

    [Fact]
    public async Task LoadAsync_builds_guided_actions_for_direct_fixes_and_setup()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 4,
                    Status = "1 refresh pending",
                    StatusKind = OperationsStatusKind.SummariesWaiting,
                    Detail = "4 stored snapshots"
                },
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Collaborative sync is off",
                    StatusKind = OperationsStatusKind.SyncNotConfigured,
                    Detail = "Configure a shared folder."
                },
                InboxItemsWithoutPreview = 3,
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 3,
                    Status = "3 items awaiting triage",
                    StatusKind = OperationsStatusKind.BacklogWaiting,
                    Detail = "Open Smart Inbox to triage imports."
                },
                RecentImportedDocuments =
                [
                    new OperationsImportedDocumentPreview
                    {
                        DocumentId = 501,
                        Title = "Sprint planning email",
                        HealthStatus = "Needs Attention",
                        Health = OperationsDocumentHealth.NeedsAttention,
                        Detail = "Email Message | Embedding request failed."
                    }
                ],
                WorkflowActivity = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "Ready to automate",
                    StatusKind = OperationsStatusKind.WorkflowsNone,
                    Detail = "Create or launch a workflow."
                },
                Connectors = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 plugin installed",
                    StatusKind = OperationsStatusKind.NoPluginsEnabled,
                    Detail = "Open Plugin Manager to enable connectors."
                },
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = false,
                        CanEnableFromOperations = true,
                        Title = "Email Connector",
                        Status = "Disabled",
                        StatusKind = OperationsStatusKind.ConnectorDisabled,
                        Detail = "Connector | Brings inbox mail into Agent-X."
                    }
                ]
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.NextSteps.Select(action => action.Kind).Should().Equal(
            NextStepKind.RetryImportedDocumentIndexing,
            NextStepKind.Navigate,
            NextStepKind.GenerateInboxPreviews,
            NextStepKind.RefreshConversationSummaries,
            NextStepKind.EnableConnector,
            NextStepKind.Navigate,
            NextStepKind.Navigate);
        viewModel.NextSteps[0].TargetId.Should().Be(501);
        viewModel.NextSteps[1].Title.Should().Be("Sort the Smart Inbox");
        viewModel.NextSteps[4].TargetId.Should().Be(301);
        viewModel.NextSteps[5].Route.Should().Be("SyncSettings");
        viewModel.NextSteps[6].Route.Should().Be("Workflows", "there are none yet");
        viewModel.HasNextSteps.Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_flags_attention_for_imported_documents_but_not_for_disabled_connectors()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 4,
                    Status = "Durable recall current",
                    StatusKind = OperationsStatusKind.SummariesCurrent,
                    Detail = "4 stored snapshots"
                },
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Ready"
                },
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "Queue clear",
                    StatusKind = OperationsStatusKind.BacklogClear,
                    Detail = "No pending items."
                },
                WorkflowActivity = new OperationsCardSnapshot
                {
                    Count = 2,
                    Status = "2 runs recorded",
                    StatusKind = OperationsStatusKind.WorkflowRunsFine,
                    Detail = "Top workflow: Research Briefing"
                },
                Connectors = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 plugin installed",
                    StatusKind = OperationsStatusKind.NoPluginsEnabled,
                    Detail = "Open Plugin Manager to enable connectors."
                },
                RecentImportedDocuments =
                [
                    new OperationsImportedDocumentPreview
                    {
                        DocumentId = 501,
                        Title = "Sprint planning email",
                        HealthStatus = "Needs Attention",
                        Health = OperationsDocumentHealth.NeedsAttention,
                        Detail = "Email Message | Embedding request failed."
                    }
                ],
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = false,
                        CanEnableFromOperations = true,
                        Title = "Email Connector",
                        Status = "Disabled",
                        StatusKind = OperationsStatusKind.ConnectorDisabled,
                        Detail = "Connector | Brings inbox mail into Agent-X."
                    }
                ]
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.SummaryHeadline.Should().Be("Needs attention: 1");
        viewModel.SummaryDetail.Should().Be("Smart Inbox", "a connector the user switched off is no fault");
    }

    [Fact]
    public async Task LoadAsync_flags_attention_for_failed_workflow_runs()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 4,
                    Status = "Durable recall current",
                    StatusKind = OperationsStatusKind.SummariesCurrent,
                    Detail = "4 stored snapshots"
                },
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Ready"
                },
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "Queue clear",
                    StatusKind = OperationsStatusKind.BacklogClear,
                    Detail = "No pending items."
                },
                WorkflowActivity = new OperationsCardSnapshot
                {
                    Count = 9,
                    Status = "78% success rate",
                    StatusKind = OperationsStatusKind.WorkflowRunsFine,
                    Detail = "Top workflow: Research Briefing"
                },
                RecentWorkflowRuns =
                [
                    new OperationsWorkflowRunPreview
                    {
                        WorkflowId = 42,
                        RunId = 77,
                        Title = "Research Briefing",
                        Status = "Failed",
                        StatusKind = OperationsStatusKind.RunFailed,
                        Detail = "Step 2 failed while drafting the synthesis."
                    }
                ],
                Connectors = new OperationsCardSnapshot
                {
                    Count = 2,
                    Status = "2 connectors enabled",
                    StatusKind = OperationsStatusKind.ConnectorsEnabled,
                    Detail = "Email Connector | Calendar Connector"
                }
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.SummaryHeadline.Should().Be("Needs attention: 1");
        viewModel.SummaryDetail.Should().Be("Workflows");
    }

    [Fact]
    public async Task LoadAsync_names_every_area_that_needs_attention()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 4,
                    Status = "1 refresh pending",
                    StatusKind = OperationsStatusKind.SummariesWaiting,
                    Detail = "4 stored snapshots"
                },
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Collaborative sync is off",
                    StatusKind = OperationsStatusKind.SyncNotConfigured,
                    Detail = "Configure a shared folder."
                },
                InboxItemsWithoutPreview = 3,
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 3,
                    Status = "3 items awaiting triage",
                    StatusKind = OperationsStatusKind.BacklogWaiting,
                    Detail = "Open Smart Inbox to triage imports."
                },
                RecentImportedDocuments =
                [
                    new OperationsImportedDocumentPreview
                    {
                        DocumentId = 501,
                        Title = "Sprint planning email",
                        HealthStatus = "Needs Attention",
                        Health = OperationsDocumentHealth.NeedsAttention,
                        Detail = "Email Message | Embedding request failed."
                    }
                ],
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = false,
                        CanEnableFromOperations = true,
                        Title = "Email Connector",
                        Status = "Disabled",
                        StatusKind = OperationsStatusKind.ConnectorDisabled,
                        Detail = "Connector | Brings inbox mail into Agent-X."
                    }
                ],
                WorkflowActivity = new OperationsCardSnapshot
                {
                    Count = 9,
                    Status = "78% success rate",
                    StatusKind = OperationsStatusKind.WorkflowRunsFine,
                    Detail = "Top workflow: Research Briefing"
                },
                RecentWorkflowRuns =
                [
                    new OperationsWorkflowRunPreview
                    {
                        WorkflowId = 42,
                        RunId = 77,
                        Title = "Research Briefing",
                        Status = "Failed",
                        StatusKind = OperationsStatusKind.RunFailed,
                        Detail = "Step 2 failed while drafting the synthesis."
                    }
                ],
                Connectors = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 plugin installed",
                    StatusKind = OperationsStatusKind.NoPluginsEnabled,
                    Detail = "Open Plugin Manager to enable connectors."
                }
            });

        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.SummaryHeadline.Should().Be("Needs attention: 3");
        viewModel.SummaryDetail.Should().Be("Conversation Summaries, Smart Inbox, Workflows");
    }

    [Fact]
    public void Claims_nothing_before_the_first_load()
    {
        var viewModel = CreateViewModel();

        viewModel.SummaryHeadline.Should().BeEmpty();
        viewModel.SummaryDetail.Should().BeEmpty();
        viewModel.HasSnapshot.Should().BeFalse();
        viewModel.NextSteps.Should().BeEmpty();
    }

    [Fact]
    public async Task Shows_a_load_failure_in_the_users_language()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));
        var viewModel = CreateViewModel(ReswLocalization.For("de"));
        await viewModel.LoadAsync();

        viewModel.ErrorMessage.Should().StartWith("Der Status konnte nicht gelesen werden.");
        viewModel.ErrorMessage.Should().NotContain("boom", "the reason goes to the log");
        viewModel.SummaryHeadline.Should().BeEmpty();
        viewModel.HasSnapshot.Should().BeFalse("the areas were not read, so the page shows none of them");
        viewModel.NextSteps.Should().BeEmpty();
    }

    [Fact]
    public async Task LoadAsync_shows_no_areas_when_service_fails()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.HasError.Should().BeTrue();
        viewModel.SummaryHeadline.Should().BeEmpty("the error above says it");
        viewModel.HasSnapshot.Should().BeFalse();
        viewModel.RecentConversationSummaries.Should().BeEmpty();
        viewModel.RecentWorkflowRuns.Should().BeEmpty();
    }

    [Fact]
    public void Navigation_commands_route_to_expected_pages()
    {
        var viewModel = CreateViewModel();
        var navigations = new List<string>();
        viewModel.NavigateRequested = (page, _) => navigations.Add(page);

        viewModel.NavigateToAnalyticsCommand.Execute(null);
        viewModel.NavigateToSyncSettingsCommand.Execute(null);
        viewModel.NavigateToInboxCommand.Execute(null);
        viewModel.NavigateToKnowledgeVaultCommand.Execute(null);
        viewModel.NavigateToWorkflowsCommand.Execute(null);
        viewModel.NavigateToPluginManagerCommand.Execute(null);

        navigations.Should().Equal("Analytics", "SyncSettings", "Inbox", "KnowledgeVault", "Workflows", "PluginManager");
    }

    [Fact]
    public void Drill_in_preview_commands_stage_requests_and_navigate()
    {
        var viewModel = CreateViewModel();
        var navigations = new List<string>();
        viewModel.NavigateRequested = (page, _) => navigations.Add(page);

        viewModel.OpenInboxPreviewCommand.Execute(new OperationsInboxPreview
        {
            ItemId = 22,
            Title = "Board update.docx"
        });
        viewModel.OpenImportedDocumentPreviewCommand.Execute(new OperationsImportedDocumentPreview
        {
            DocumentId = 501,
            Title = "Sprint planning email"
        });
        viewModel.OpenWorkflowRunPreviewCommand.Execute(new OperationsWorkflowRunPreview
        {
            WorkflowId = 42,
            RunId = 77,
            Title = "Research Briefing"
        });
        viewModel.OpenSyncPreviewCommand.Execute(new OperationsSyncPreview
        {
            SyncLogId = 9,
            Title = "Import sync"
        });
        viewModel.OpenConversationPreviewCommand.Execute(new OperationsConversationPreview
        {
            ConversationId = 42,
            Title = "Durable memory rollout"
        });
        viewModel.OpenConnectorPreviewCommand.Execute(new OperationsConnectorPreview
        {
            PluginId = 301,
            Title = "Email Connector"
        });

        _operationsDrillInService.Verify(service => service.StageInboxRequest(
            It.Is<OperationsInboxDrillInRequest>(request =>
                request.ItemId == 22 &&
                request.SourceLabel.Contains("Board update.docx"))), Times.Once);
        _operationsDrillInService.Verify(service => service.StageDocumentRequest(
            It.Is<OperationsDocumentDrillInRequest>(request =>
                request.DocumentId == 501 &&
                request.SourceLabel.Contains("Sprint planning email"))), Times.Once);
        _operationsDrillInService.Verify(service => service.StageWorkflowRunRequest(
            It.Is<OperationsWorkflowRunDrillInRequest>(request =>
                request.WorkflowId == 42 &&
                request.RunId == 77 &&
                request.SourceLabel.Contains("Research Briefing"))), Times.Once);
        _operationsDrillInService.Verify(service => service.StageSyncRequest(
            It.Is<OperationsSyncDrillInRequest>(request =>
                request.SyncLogId == 9 &&
                request.SourceLabel.Contains("Import sync"))), Times.Once);
        _operationsDrillInService.Verify(service => service.StageConversationRequest(
            It.Is<OperationsConversationDrillInRequest>(request =>
                request.ConversationId == 42 &&
                request.SourceLabel.Contains("Durable memory rollout"))), Times.Once);
        _operationsDrillInService.Verify(service => service.StagePluginRequest(
            It.Is<OperationsPluginDrillInRequest>(request =>
                request.PluginId == 301 &&
                request.SourceLabel.Contains("Email Connector"))), Times.Once);

        navigations.Should().Equal("Inbox", "KnowledgeVault", "Workflows", "SyncSettings", "Analytics", "PluginManager");
    }

    [Fact]
    public async Task RefreshConversationSummariesAsync_runs_action_and_reloads_snapshot()
    {
        _operationsOverviewService.SetupSequence(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 3,
                    Status = "1 refresh pending",
                    StatusKind = OperationsStatusKind.SummariesWaiting,
                    Detail = "3 stored snapshots"
                },
                SyncHealth = new OperationsCardSnapshot { Status = "Standing by", StatusKind = OperationsStatusKind.SyncStandingBy, Detail = "Ready" },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot()
            })
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 4,
                    Status = "Durable recall current",
                    StatusKind = OperationsStatusKind.SummariesCurrent,
                    Detail = "4 stored snapshots"
                },
                SyncHealth = new OperationsCardSnapshot { Status = "Standing by", StatusKind = OperationsStatusKind.SyncStandingBy, Detail = "Ready" },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot()
            });
        _operationsActionService.Setup(service => service.RefreshConversationSummariesAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsActionResult(true, "Refreshed 1 conversation summary."));

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        await viewModel.RunNextStepCommand.ExecuteAsync(
            ActionOf(NextStepKind.RefreshConversationSummaries));

        viewModel.ConversationIntelligence.Status.Should().Be("Durable recall current");
        viewModel.HasActionMessage.Should().BeTrue();
        viewModel.ActionMessage.Should().Contain("Refreshed 1 conversation summary");
    }

    [Fact]
    public async Task A_sync_that_is_not_configured_is_set_up_not_run()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Collaborative sync is off",
                    StatusKind = OperationsStatusKind.SyncNotConfigured,
                    Detail = "Configure a shared folder."
                },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot()
            });

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.NextSteps.Should().NotContain(
            action => action.Kind == NextStepKind.RunManualSync);
    }

    [Fact]
    public async Task GenerateInboxPreviewsAsync_runs_action_and_reloads_snapshot()
    {
        _operationsOverviewService.SetupSequence(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Ready"
                },
                InboxItemsWithoutPreview = 3,
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 3,
                    Status = "3 items awaiting triage",
                    StatusKind = OperationsStatusKind.BacklogWaiting,
                    Detail = "Open Smart Inbox to triage imports."
                },
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot()
            })
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Ready"
                },
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 item awaiting triage",
                    StatusKind = OperationsStatusKind.BacklogWaiting,
                    Detail = "Open Smart Inbox to triage imports."
                },
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot()
            });
        _operationsActionService.Setup(service => service.GenerateInboxPreviewsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsActionResult(true, "Generated AI previews for pending inbox items."));

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        await viewModel.RunNextStepCommand.ExecuteAsync(
            ActionOf(NextStepKind.GenerateInboxPreviews));

        viewModel.IngestionBacklog.Count.Should().Be(1);
        viewModel.HasActionMessage.Should().BeTrue();
        viewModel.ActionMessage.Should().Contain("Generated AI previews");
    }

    [Fact]
    public async Task EnableConnectorAsync_runs_action_and_reloads_snapshot()
    {
        _operationsOverviewService.SetupSequence(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Ready"
                },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "1 plugin installed",
                    StatusKind = OperationsStatusKind.NoPluginsEnabled,
                    Detail = "Open Plugin Manager to enable connectors and extensions."
                },
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = false,
                        CanEnableFromOperations = true,
                        Title = "Email Connector",
                        Status = "Disabled",
                        StatusKind = OperationsStatusKind.ConnectorDisabled,
                        Detail = "Connector | Brings inbox mail into Agent-X for triage and search."
                    }
                ]
            })
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Ready"
                },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 connector enabled",
                    StatusKind = OperationsStatusKind.ConnectorsEnabled,
                    Detail = "Email Connector"
                },
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = true,
                        CanEnableFromOperations = false,
                        Title = "Email Connector",
                        Status = "Enabled",
                        StatusKind = OperationsStatusKind.ConnectorEnabled,
                        Detail = "Connector | Brings inbox mail into Agent-X for triage and search."
                    }
                ]
            });
        _operationsActionService.Setup(service => service.EnableConnectorAsync(301, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsActionResult(true, "Enabled Email Connector."));

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        var preview = viewModel.ConnectorPreviews.Single();
        viewModel.EnableConnectorCommand.CanExecute(preview).Should().BeTrue();

        await viewModel.EnableConnectorCommand.ExecuteAsync(preview);

        viewModel.Connectors.Status.Should().Be("1 connector enabled");
        viewModel.HasActionMessage.Should().BeTrue();
        viewModel.ActionMessage.Should().Be("Enabled Email Connector.");
        viewModel.ConnectorPreviews.Single().IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task RunNextStepAsync_dispatches_enable_connector_fix()
    {
        _operationsOverviewService.SetupSequence(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot { Status = "Standing by", StatusKind = OperationsStatusKind.SyncStandingBy, Detail = "Ready" },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 plugin installed",
                    StatusKind = OperationsStatusKind.NoPluginsEnabled,
                    Detail = "Open Plugin Manager to enable connectors."
                },
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = false,
                        CanEnableFromOperations = true,
                        Title = "Email Connector",
                        Status = "Disabled",
                        StatusKind = OperationsStatusKind.ConnectorDisabled,
                        Detail = "Connector | Brings inbox mail into Agent-X."
                    }
                ]
            })
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot { Status = "Standing by", StatusKind = OperationsStatusKind.SyncStandingBy, Detail = "Ready" },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 connector enabled",
                    StatusKind = OperationsStatusKind.ConnectorsEnabled,
                    Detail = "Email Connector"
                },
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = true,
                        CanEnableFromOperations = false,
                        Title = "Email Connector",
                        Status = "Enabled",
                        StatusKind = OperationsStatusKind.ConnectorEnabled,
                        Detail = "Connector | Brings inbox mail into Agent-X."
                    }
                ]
            });
        _operationsActionService.Setup(service => service.EnableConnectorAsync(301, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsActionResult(true, "Enabled Email Connector."));

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        var action = viewModel.NextSteps.Single(item => item.Kind == NextStepKind.EnableConnector);
        await viewModel.RunNextStepCommand.ExecuteAsync(action);

        _operationsActionService.Verify(service => service.EnableConnectorAsync(301, It.IsAny<CancellationToken>()), Times.Once);
        viewModel.ActionMessage.Should().Be("Enabled Email Connector.");
    }

    [Fact]
    public async Task RetryImportedDocumentIndexingAsync_runs_action_and_reloads_snapshot()
    {
        _operationsOverviewService.SetupSequence(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot { Status = "Standing by", StatusKind = OperationsStatusKind.SyncStandingBy, Detail = "Ready" },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot(),
                RecentImportedDocuments =
                [
                    new OperationsImportedDocumentPreview
                    {
                        DocumentId = 501,
                        Title = "Sprint planning email",
                        HealthStatus = "Needs Attention",
                        Health = OperationsDocumentHealth.NeedsAttention,
                        Detail = "Email Message | Embedding request failed."
                    }
                ]
            })
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot { Status = "Standing by", StatusKind = OperationsStatusKind.SyncStandingBy, Detail = "Ready" },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot(),
                RecentImportedDocuments =
                [
                    new OperationsImportedDocumentPreview
                    {
                        DocumentId = 501,
                        Title = "Sprint planning email",
                        HealthStatus = "Processing",
                        Health = OperationsDocumentHealth.Processing,
                        Detail = "Email Message | queued for indexing"
                    }
                ]
            });
        _operationsActionService.Setup(service => service.ReindexImportedDocumentAsync(501, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsActionResult(true, "Queued imported document for re-indexing."));

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        var preview = viewModel.RecentImportedDocuments.Single();
        viewModel.RetryImportedDocumentIndexingCommand.CanExecute(preview).Should().BeTrue();

        await viewModel.RetryImportedDocumentIndexingCommand.ExecuteAsync(preview);

        viewModel.RecentImportedDocuments.Single().HealthStatus.Should().Be("Processing");
        viewModel.HasActionMessage.Should().BeTrue();
        viewModel.ActionMessage.Should().Be("Queued imported document for re-indexing.");
        _operationsActionService.Verify(service => service.ReindexImportedDocumentAsync(501, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RetryImportedDocumentIndexingCommand_is_disabled_for_searchable_document()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot { Status = "Standing by", StatusKind = OperationsStatusKind.SyncStandingBy, Detail = "Ready" },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot(),
                RecentImportedDocuments =
                [
                    new OperationsImportedDocumentPreview
                    {
                        DocumentId = 501,
                        Title = "Sprint planning email",
                        HealthStatus = "Searchable",
                        Health = OperationsDocumentHealth.Searchable,
                        Detail = "Email Message | searchable now"
                    }
                ]
            });

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.RetryImportedDocumentIndexingCommand.CanExecute(viewModel.RecentImportedDocuments.Single()).Should().BeFalse();
    }

    [Fact]
    public async Task EnableConnectorCommand_is_disabled_for_enabled_preview()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Ready"
                },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 connector enabled",
                    StatusKind = OperationsStatusKind.ConnectorsEnabled,
                    Detail = "Email Connector"
                },
                ConnectorPreviews =
                [
                    new OperationsConnectorPreview
                    {
                        PluginId = 301,
                        IsEnabled = true,
                        CanEnableFromOperations = false,
                        Title = "Email Connector",
                        Status = "Enabled",
                        StatusKind = OperationsStatusKind.ConnectorEnabled,
                        Detail = "Connector | Brings inbox mail into Agent-X for triage and search."
                    }
                ]
            });

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.EnableConnectorCommand.CanExecute(viewModel.ConnectorPreviews.Single()).Should().BeFalse();
    }

    [Fact]
    public async Task RunNextStepAsync_stages_failed_workflow_run_before_navigation()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot
                {
                    Count = 5,
                    Status = "Durable recall current",
                    StatusKind = OperationsStatusKind.SummariesCurrent,
                    Detail = "Healthy"
                },
                SyncHealth = new OperationsCardSnapshot
                {
                    Status = "Standing by",
                    StatusKind = OperationsStatusKind.SyncStandingBy,
                    Detail = "Ready"
                },
                IngestionBacklog = new OperationsCardSnapshot
                {
                    Count = 0,
                    Status = "Queue clear",
                    StatusKind = OperationsStatusKind.BacklogClear,
                    Detail = "Ready"
                },
                WorkflowActivity = new OperationsCardSnapshot
                {
                    Count = 7,
                    Status = "86% success rate",
                    StatusKind = OperationsStatusKind.WorkflowRunsFine,
                    Detail = "Top workflow: Research Briefing"
                },
                RecentWorkflowRuns =
                [
                    new OperationsWorkflowRunPreview
                    {
                        WorkflowId = 41,
                        RunId = 88,
                        Title = "Research Briefing",
                        Status = "Failed",
                        StatusKind = OperationsStatusKind.RunFailed,
                        Detail = "Model timed out while producing executive summary."
                    }
                ],
                Connectors = new OperationsCardSnapshot
                {
                    Count = 1,
                    Status = "1 connector enabled",
                    StatusKind = OperationsStatusKind.ConnectorsEnabled,
                    Detail = "Email Connector"
                }
            });

        var viewModel = CreateViewModel();
        var navigations = new List<string>();
        viewModel.NavigateRequested = (page, _) => navigations.Add(page);

        await viewModel.LoadAsync();

        var action = viewModel.NextSteps.Single(item => item.Route == "Workflows");
        await viewModel.RunNextStepCommand.ExecuteAsync(action);

        _operationsDrillInService.Verify(service => service.StageWorkflowRunRequest(
            It.Is<OperationsWorkflowRunDrillInRequest>(request =>
                request.WorkflowId == 41 &&
                request.RunId == 88 &&
                request.SourceLabel == "Opened from Operations: Workflow run: Research Briefing")), Times.Once);
        navigations.Should().Equal("Workflows");
    }

    [Fact]
    public async Task RunManualSyncAsync_shows_an_error_when_the_action_throws()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot
            {
                ConversationIntelligence = new OperationsCardSnapshot(),
                SyncHealth = new OperationsCardSnapshot { Status = "Standing by", StatusKind = OperationsStatusKind.SyncStandingBy, Detail = "Ready" },
                IngestionBacklog = new OperationsCardSnapshot(),
                WorkflowActivity = new OperationsCardSnapshot(),
                Connectors = new OperationsCardSnapshot()
            });
        _operationsActionService.Setup(service => service.RunManualSyncAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Sync folder is offline"));

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        await viewModel.RunNextStepCommand.ExecuteAsync(
            ActionOf(NextStepKind.RunManualSync));

        viewModel.HasActionError.Should().BeTrue();
        viewModel.ActionErrorMessage.Should().Be("Sync failed. Check that the sync folder can be reached, then try again.");
        viewModel.RunNextStepCommand.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task RefreshConversationSummariesAsync_names_the_action_that_failed()
    {
        _operationsOverviewService.Setup(service => service.GetSnapshotAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationsOverviewSnapshot());
        _operationsActionService.Setup(service => service.RefreshConversationSummariesAsync(
                It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Summary store is locked"));

        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        await viewModel.RunNextStepCommand.ExecuteAsync(
            ActionOf(NextStepKind.RefreshConversationSummaries));

        viewModel.HasActionError.Should().BeTrue();
        viewModel.ActionErrorMessage.Should().Be(
            "No summaries were written. Check that a model is running, then try again.");
    }

    private static NextStep ActionOf(NextStepKind kind) =>
        new("Title", "Detail", "Command", "Command", "Operations", kind);

    private OperationsViewModel CreateViewModel(ILocalizationService? localization = null) =>
        new(
            _operationsActionService.Object,
            _operationsDrillInService.Object,
            _operationsOverviewService.Object,
            localization ?? ReswLocalization.For(),
            Log.ForContext<OperationsViewModelTests>());
}
