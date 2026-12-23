using AgentX.App.ViewModels;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Localization;

namespace AgentX.App.Services;

/// <summary>Says what a preview run did, in the same words on the Smart Inbox and on Operations.</summary>
public static class InboxPreviewText
{
    public static Outcome Describe(InboxPreviewRun run, ILocalizationService localization) => run switch
    {
        { HadNothingToDo: true } => Outcome.Done(localization.GetString("Inbox_PreviewsNone")),
        { Generated: 0 } => Outcome.Failed(localization.GetString("Inbox_PreviewsFailed")),
        { NotGenerated: 0 } => Outcome.Done(localization.GetString("Inbox_PreviewsGenerated", run.Generated)),
        _ => Outcome.Partly(
            localization.GetString("Inbox_PreviewsSomeMissing"),
            localization.GetString("Inbox_PreviewsPartly", run.Generated, run.NotGenerated)),
    };
}
