using AgentX.Core.Services.Analytics.Models;
using AgentX.Core.Services.Localization;

namespace AgentX.App.Services;

/// <summary>How the state of a conversation's summary reads, on every page that lists summaries.</summary>
public static class SummaryStatusText
{
    public static (string Text, OperationsStatusKind Kind) Describe(
        ConversationSummaryMetric summary, ILocalizationService localization) => summary switch
        {
            { HasRefreshError: true } =>
                (localization.GetString("Ops_SummaryRefreshError"), OperationsStatusKind.SummaryRefreshError),
            { PendingMessageCount: > 0 } =>
                (localization.GetString("Ops_SummaryPending", summary.PendingMessageCount), OperationsStatusKind.SummaryPending),
            { IsStale: true } =>
                (localization.GetString("Ops_SummaryStale"), OperationsStatusKind.SummaryStale),
            _ => (localization.GetString("Ops_SummaryCurrent"), OperationsStatusKind.SummaryCurrent)
        };
}
