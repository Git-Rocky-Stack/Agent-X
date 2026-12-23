namespace AgentX.App.ViewModels;

/// <summary>One conversation in the chat's Branches list: the main one, or a branch of it.</summary>
/// <param name="ConversationId">The conversation it opens.</param>
/// <param name="Name">The branch's label, or its conversation's title when it was given none.</param>
/// <param name="Messages">How many messages it has.</param>
/// <param name="Origin">The branch it was made from; empty for the main conversation and its own branches.</param>
public sealed record BranchRow(long ConversationId, string Name, string Messages, string Origin)
{
    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Name;
}
