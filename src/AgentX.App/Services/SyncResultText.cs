using AgentX.App.ViewModels;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync.Models;

namespace AgentX.App.Services;

/// <summary>
/// What a sync pass did, and what went wrong in it, in the user's language. Collaborative Sync and
/// Operations both run a pass and report it in the same words. The reasons stand in the log.
/// </summary>
public static class SyncResultText
{
    public static Outcome Describe(SyncRunResult result, ILocalizationService localization)
    {
        var details = Problems(result, localization);
        details.Add(localization.GetString("Sync_OutcomeSent", result.ExportedChanges));
        details.Add(result.PeerFilesFound == 0
            ? localization.GetString("Sync_OutcomeNothingNew")
            : localization.GetString("Sync_OutcomeReceived", result.ChangesApplied));

        if (result.ConflictsResolved > 0)
        {
            details.Add(localization.GetString("Sync_OutcomeSkipped", result.ConflictsResolved));
        }

        var detail = string.Join(' ', details);
        return result.HasProblems
            ? Outcome.Partly(localization.GetString("Sync_OutcomeWithProblems"), detail)
            : Outcome.Done(localization.GetString("Sync_OutcomeComplete"), detail);
    }

    public static Outcome TimedOut(ILocalizationService localization) =>
        Outcome.Stopped(localization.GetString("Sync_TimedOut"));

    public static Outcome Failed(ILocalizationService localization) =>
        Outcome.Failed(localization.GetString("Sync_Failed"));

    /// <summary>One sentence per kind of problem.</summary>
    private static List<string> Problems(SyncRunResult result, ILocalizationService localization)
    {
        var problems = new List<string>();

        if (result.PeerFilesPendingRetry > 0)
        {
            problems.Add(localization.GetString("Sync_ProblemPendingRetry", result.PeerFilesPendingRetry));
        }

        if (result.PeerFilesUnreadable > 0)
        {
            problems.Add(localization.GetString("Sync_ProblemUnreadable", result.PeerFilesUnreadable));
        }

        if (result.ChangesRejected > 0)
        {
            problems.Add(localization.GetString("Sync_ProblemRejected", result.ChangesRejected));
        }

        return problems;
    }
}
