using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Localization;

namespace AgentX.App.Services;

/// <summary>Says what a preview run did, in the same words on the Smart Inbox and on Operations.</summary>
public static class InboxPreviewText
{
    public static (bool IsSuccess, string Message) Describe(InboxPreviewRun run, ILocalizationService localization) => run switch
    {
        { HadNothingToDo: true } => (true, localization.GetString("Inbox_PreviewsNone")),
        { Generated: 0 } => (false, localization.GetString("Inbox_PreviewsFailed")),
        { NotGenerated: 0 } => (true, localization.GetString("Inbox_PreviewsGenerated", run.Generated)),
        _ => (false, localization.GetString("Inbox_PreviewsPartly", run.Generated, run.NotGenerated)),
    };
}
