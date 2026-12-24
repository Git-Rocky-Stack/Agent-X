namespace AgentX.App.ViewModels;

/// <summary>A folder the open conversation can be moved to.</summary>
/// <param name="Folder">The folder as it is stored; null for no folder.</param>
/// <param name="Name">What it is called on screen.</param>
/// <param name="IsChosen">The conversation is in it.</param>
public sealed record FolderChoice(string? Folder, string Name, bool IsChosen)
{
    /// <summary>What a screen reader says for this choice.</summary>
    public override string ToString() => Name;
}

/// <summary>A system prompt the open conversation can follow.</summary>
/// <param name="Prompt">The prompt; null for none.</param>
/// <param name="Name">What it is called on screen.</param>
/// <param name="IsChosen">The conversation follows it.</param>
public sealed record PromptChoice(SystemPromptItem? Prompt, string Name, bool IsChosen)
{
    /// <summary>What a screen reader says for this choice.</summary>
    public override string ToString() => Name;
}
