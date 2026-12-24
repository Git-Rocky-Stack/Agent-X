using AgentX.Core.AI.Agents;
using AgentX.Core.Services.Localization;

namespace AgentX.App.Services;

/// <summary>
/// How the passages of a Multi or Debate reply read in the chat: each under the name of its
/// part, a debate in rounds, the closing answer last.
/// </summary>
public static class AgentPassageText
{
    /// <summary>
    /// <paramref name="passage"/> as Markdown. <paramref name="opensRound"/> puts the number of
    /// its round above it.
    /// </summary>
    public static string Section(AgentPassage passage, bool opensRound, ILocalizationService localization)
    {
        var round = opensRound ? $"## {localization.GetString("Chat_AgentRound", passage.Round)}\n\n" : string.Empty;
        var text = passage.Text ?? localization.GetString("Chat_AgentWroteNothing");
        return $"{round}### {NameOf(passage.Agent, localization)}\n\n{text}";
    }

    private static string NameOf(AgentRole agent, ILocalizationService localization) => agent.Id switch
    {
        "researcher" => localization.GetString("Chat_AgentFacts"),
        "critic" => localization.GetString("Chat_AgentObjections"),
        "creative" => localization.GetString("Chat_AgentIdeas"),
        _ => localization.GetString("Chat_AgentClosingAnswer"),
    };
}
