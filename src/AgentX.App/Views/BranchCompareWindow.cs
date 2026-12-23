using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Chat.Models;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Xaml;

namespace AgentX.App.Views;

/// <summary>
/// Shows a branch beside the conversation it came from. Like <see cref="QuickChatWindow"/>, the
/// window has no XAML of its own; what it shows is <see cref="BranchCompareView"/>.
/// </summary>
public sealed class BranchCompareWindow : Window
{
    public BranchCompareWindow(
        ConversationBranchTree thread,
        ConversationBranchTree branch,
        string threadTitle,
        string branchTitle)
    {
        var localization = App.GetService<ILocalizationService>();
        var view = new BranchCompareView(new BranchComparisonViewModel(
            App.GetService<IConversationService>(),
            localization,
            (thread.Conversation.Id, threadTitle),
            (branch.Conversation.Id, branchTitle)));
        view.CloseRequested += (_, _) => Close();
        Content = view;
        Title = localization.GetString("BranchCompare_Heading/Text");

        App.GetService<IChromeService>().ConfigureCompanion(this, view.CaptionStrip, 1200, 800, CompanionPlace.Center);
    }
}
