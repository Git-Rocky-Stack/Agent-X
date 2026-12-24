namespace AgentX.App.ViewModels;

/// <summary>A stored system prompt.</summary>
/// <param name="Id">Its row, to count how often it is used.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Content">The instructions it gives the model.</param>
public sealed record SystemPromptItem(long Id, string Name, string Content);
