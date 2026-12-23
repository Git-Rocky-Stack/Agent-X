using AgentX.Core.Services.Localization;

namespace AgentX.App.Services;

/// <summary>What the key of a next step does on Operations. Everywhere else it opens the page.</summary>
public enum NextStepKind
{
    Navigate,
    RefreshConversationSummaries,
    RunManualSync,
    GenerateInboxPreviews,
    RetryImportedDocumentIndexing,
    EnableConnector
}

/// <summary>One thing to do next.</summary>
/// <param name="CommandText">The key's label where it does the work: "Refresh Summaries".</param>
/// <param name="OpenText">The key's label where it only opens the page: "Open Analytics".</param>
/// <param name="Intent">What the page is asked to do on arrival, one of <see cref="NavigationIntents"/>.</param>
public sealed record NextStep(
    string Title,
    string Detail,
    string CommandText,
    string OpenText,
    string Route,
    NextStepKind Kind = NextStepKind.Navigate,
    long TargetId = 0,
    long SecondaryTargetId = 0,
    string? Intent = null);

/// <summary>
/// Reads the next steps from an operations snapshot. Operations and the Dashboard both list them, so
/// the order and the words are decided here once.
/// </summary>
public static class NextStepList
{
    /// <summary>First what is at fault or waiting, then what could still be set up.</summary>
    public static IReadOnlyList<NextStep> From(OperationsOverviewSnapshot snapshot, ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(localization);

        return [.. Waiting(snapshot, localization), .. Offers(snapshot, localization)];
    }

    /// <summary>Tells the page behind a step which item to open.</summary>
    public static void StageTarget(this IOperationsDrillInService drillIn, NextStep step, string sourceLabel)
    {
        switch (step.Route)
        {
            case "Inbox" when step.TargetId > 0:
                drillIn.StageInboxRequest(new OperationsInboxDrillInRequest(step.TargetId, sourceLabel));
                break;

            case "KnowledgeVault" when step.TargetId > 0:
                drillIn.StageDocumentRequest(new OperationsDocumentDrillInRequest(step.TargetId, sourceLabel));
                break;

            case "PluginManager" when step.TargetId > 0:
                drillIn.StagePluginRequest(new OperationsPluginDrillInRequest(step.TargetId, sourceLabel));
                break;

            case "Workflows" when step.TargetId > 0 && step.SecondaryTargetId > 0:
                drillIn.StageWorkflowRunRequest(
                    new OperationsWorkflowRunDrillInRequest(step.TargetId, step.SecondaryTargetId, sourceLabel));
                break;
        }
    }

    private static IEnumerable<NextStep> Waiting(OperationsOverviewSnapshot snapshot, ILocalizationService localization)
    {
        if (snapshot.SyncNeedsAttention)
        {
            yield return new NextStep(
                localization.GetString("Ops_FixRunSyncTitle"),
                localization.GetString("Ops_FixRunSyncDetail"),
                localization.GetString("Ops_FixRunSyncNow"),
                localization.GetString("Dash_ActionOpenSync"),
                "SyncSettings",
                NextStepKind.RunManualSync);
        }

        if (snapshot.RunToReview is { } run)
        {
            var review = localization.GetString("Dash_ActionReviewRun");
            yield return new NextStep(
                localization.GetString("Dash_ActionReviewRunTitle", run.Title),
                localization.GetString("Dash_ActionReviewRunDetail"),
                review,
                review,
                "Workflows",
                TargetId: run.WorkflowId,
                SecondaryTargetId: run.RunId);
        }

        if (snapshot.DocumentToIndex is { } document)
        {
            yield return new NextStep(
                localization.GetString("Ops_FixRetryIndexingTitle", document.Title),
                localization.GetString("Ops_FixRetryIndexingDetail"),
                localization.GetString("Ops_FixRetryIndex"),
                localization.GetString("Dash_ActionReviewDocument"),
                "KnowledgeVault",
                NextStepKind.RetryImportedDocumentIndexing,
                document.DocumentId);
        }

        if (snapshot.IngestionBacklog.Count > 0)
        {
            var openInbox = localization.GetString("Dash_ActionOpenInbox");
            yield return new NextStep(
                localization.GetString("Dash_ActionTriageTitle"),
                localization.GetString("Ops_BacklogWaiting", snapshot.IngestionBacklog.Count),
                openInbox,
                openInbox,
                "Inbox",
                TargetId: snapshot.PendingInboxItems.Count > 0 ? snapshot.PendingInboxItems[0].ItemId : 0);

            if (snapshot.InboxItemsWithoutPreview > 0)
            {
                yield return new NextStep(
                    localization.GetString("Ops_FixPreviewsTitle"),
                    localization.GetString("Ops_FixPreviewsDetail"),
                    localization.GetString("Ops_FixGeneratePreviews"),
                    openInbox,
                    "Inbox",
                    NextStepKind.GenerateInboxPreviews);
            }
        }

        if (snapshot.SummariesNeedAttention)
        {
            yield return new NextStep(
                localization.GetString("Dash_ActionRecallTitle"),
                localization.GetString("Dash_ActionRecallDetail"),
                localization.GetString("Ops_FixRefreshSummaries"),
                localization.GetString("Dash_ActionOpenAnalytics"),
                "Analytics",
                NextStepKind.RefreshConversationSummaries);
        }
    }

    private static IEnumerable<NextStep> Offers(OperationsOverviewSnapshot snapshot, ILocalizationService localization)
    {
        if (snapshot.ConnectorToEnable is { } connector)
        {
            yield return new NextStep(
                localization.GetString("Ops_FixEnableConnectorTitle", connector.Title),
                localization.GetString("Ops_FixEnableConnectorDetail"),
                localization.GetString("Ops_FixEnableConnector"),
                localization.GetString("Dash_ActionOpenConnector"),
                "PluginManager",
                NextStepKind.EnableConnector,
                connector.PluginId);
        }
        else if (snapshot.Connectors.StatusKind == OperationsStatusKind.NoPluginsInstalled)
        {
            var openPlugins = localization.GetString("Dash_ActionOpenPlugins");
            yield return new NextStep(
                localization.GetString("Dash_ActionConnectTitle"),
                localization.GetString("Dash_ActionConnectDetail"),
                openPlugins,
                openPlugins,
                "PluginManager");
        }

        if (snapshot.SyncIsOff)
        {
            var openSync = localization.GetString("Dash_ActionOpenSync");
            yield return new NextStep(
                localization.GetString("Dash_ActionSyncTitle"),
                localization.GetString("Dash_ActionSyncDetail"),
                openSync,
                openSync,
                "SyncSettings");
        }

        if (snapshot.WorkflowActivity.StatusKind == OperationsStatusKind.WorkflowsNone)
        {
            var openWorkflows = localization.GetString("Dash_ActionOpenWorkflows");
            yield return new NextStep(
                localization.GetString("Dash_ActionWorkflowTitle"),
                localization.GetString("Dash_ActionWorkflowDetail"),
                openWorkflows,
                openWorkflows,
                "Workflows");
        }
    }
}
