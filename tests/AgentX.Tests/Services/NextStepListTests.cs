using AgentX.App.Services;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services;

/// <summary>The one list of next steps that Operations and the Dashboard share: the same steps in the same order.</summary>
public class NextStepListTests
{
    [Fact]
    public void Faults_come_first_then_what_waits_then_what_could_be_set_up()
    {
        var snapshot = new OperationsOverviewSnapshot
        {
            SyncHealth = new OperationsCardSnapshot { StatusKind = OperationsStatusKind.SyncError },
            UnindexedDocuments = 3,
            ConversationIntelligence = new OperationsCardSnapshot { Count = 4, StatusKind = OperationsStatusKind.SummariesWaiting },
            IngestionBacklog = new OperationsCardSnapshot { Count = 3, StatusKind = OperationsStatusKind.BacklogWaiting },
            Connectors = new OperationsCardSnapshot { StatusKind = OperationsStatusKind.NoPluginsInstalled },
            WorkflowActivity = new OperationsCardSnapshot { StatusKind = OperationsStatusKind.WorkflowsNone },
        };

        Routes(snapshot).Should().Equal(
            "SyncSettings", "KnowledgeVault", "Inbox", "Analytics", "PluginManager", "Workflows");
        NextStepList.Waiting(snapshot, ReswLocalization.For()).Select(step => step.Route).Should().Equal(
            ["SyncSettings", "KnowledgeVault", "Inbox", "Analytics"], "Operations lists work, not offers");
    }

    [Fact]
    public void An_empty_vault_is_an_offer_to_import()
    {
        var steps = NextStepList.WaitingAndOffers(
            new OperationsOverviewSnapshot { VaultIsEmpty = true }, ReswLocalization.For());

        steps[0].Title.Should().Be("Import documents");
        NextStepList.Waiting(new OperationsOverviewSnapshot { VaultIsEmpty = true }, ReswLocalization.For())
            .Should().BeEmpty();
    }

    [Fact]
    public void A_document_that_can_be_retried_is_not_counted_a_second_time()
    {
        var failed = new OperationsImportedDocumentPreview
        {
            DocumentId = 501,
            Title = "Sprint planning email",
            Health = OperationsDocumentHealth.NeedsAttention,
        };

        Kinds(new OperationsOverviewSnapshot { RecentImportedDocuments = [failed], UnindexedDocuments = 1 })
            .Should().Equal(NextStepKind.RetryImportedDocumentIndexing);
        Kinds(new OperationsOverviewSnapshot { RecentImportedDocuments = [failed], UnindexedDocuments = 2 })
            .Should().Equal(NextStepKind.RetryImportedDocumentIndexing, NextStepKind.Navigate);
    }

    [Fact]
    public void Previews_are_offered_only_while_an_item_has_none()
    {
        var waiting = new OperationsCardSnapshot { Count = 3, StatusKind = OperationsStatusKind.BacklogWaiting };

        Kinds(new OperationsOverviewSnapshot { IngestionBacklog = waiting })
            .Should().NotContain(NextStepKind.GenerateInboxPreviews);
        Kinds(new OperationsOverviewSnapshot { IngestionBacklog = waiting, InboxItemsWithoutPreview = 1 })
            .Should().Contain(NextStepKind.GenerateInboxPreviews);
    }

    [Fact]
    public void An_area_that_was_not_read_suggests_nothing()
    {
        var notRead = new OperationsCardSnapshot { StatusKind = OperationsStatusKind.NotRead };

        Routes(new OperationsOverviewSnapshot
        {
            ConversationIntelligence = notRead,
            SyncHealth = notRead,
            IngestionBacklog = notRead,
            WorkflowActivity = notRead,
            Connectors = notRead,
        }).Should().BeEmpty();
    }

    private static IEnumerable<string> Routes(OperationsOverviewSnapshot snapshot) =>
        NextStepList.WaitingAndOffers(snapshot, ReswLocalization.For()).Select(step => step.Route);

    private static IEnumerable<NextStepKind> Kinds(OperationsOverviewSnapshot snapshot) =>
        NextStepList.WaitingAndOffers(snapshot, ReswLocalization.For()).Select(step => step.Kind);
}
