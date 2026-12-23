using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync.Models;

namespace AgentX.App.Services;

/// <summary>
/// What a sync pass did, and what went wrong in it, in the user's language. Collaborative Sync and
/// Operations both run a pass and report it in the same words. The reasons stand in the log.
/// </summary>
public static class SyncResultText
{
    public static string Outcome(SyncRunResult result, ILocalizationService localization)
    {
        var sentences = new List<string>
        {
            result.HasProblems
                ? localization.GetString("Sync_OutcomeWithProblems")
                : localization.GetString("Sync_OutcomeComplete"),
            localization.GetString("Sync_OutcomeSent", result.ExportedChanges),
            result.PeerFilesFound == 0
                ? localization.GetString("Sync_OutcomeNothingNew")
                : localization.GetString("Sync_OutcomeReceived", result.ChangesApplied)
        };

        if (result.ConflictsResolved > 0)
        {
            sentences.Add(localization.GetString("Sync_OutcomeSkipped", result.ConflictsResolved));
        }

        return string.Join(' ', sentences);
    }

    /// <summary>One sentence per kind of problem, or an empty text when there was none.</summary>
    public static string Problems(SyncRunResult result, ILocalizationService localization)
    {
        var sentences = new List<string>();

        if (result.PeerFilesPendingRetry > 0)
        {
            sentences.Add(localization.GetString("Sync_ProblemPendingRetry", result.PeerFilesPendingRetry));
        }

        if (result.PeerFilesUnreadable > 0)
        {
            sentences.Add(localization.GetString("Sync_ProblemUnreadable", result.PeerFilesUnreadable));
        }

        if (result.ChangesRejected > 0)
        {
            sentences.Add(localization.GetString("Sync_ProblemRejected", result.ChangesRejected));
        }

        return string.Join(' ', sentences);
    }
}
