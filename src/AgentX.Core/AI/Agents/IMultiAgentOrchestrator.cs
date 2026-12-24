namespace AgentX.Core.AI.Agents;

/// <summary>
/// Has several agents write on one message, then lets the model read what they wrote and
/// give the closing answer.
/// </summary>
public interface IMultiAgentOrchestrator
{
    /// <summary>
    /// Works on <paramref name="task"/> and yields each passage once it is written, the closing
    /// answer last. An agent that fails yields a passage without text and the others carry on;
    /// when none of them wrote anything there is no closing answer.
    /// </summary>
    /// <param name="task">The message, with whatever the agents need to understand it.</param>
    /// <param name="strategy">How the agents work together.</param>
    /// <param name="ct">Cancelling it throws <see cref="OperationCanceledException"/>.</param>
    IAsyncEnumerable<AgentPassage> RunAsync(
        string task,
        OrchestratorStrategy strategy,
        CancellationToken ct = default);
}

/// <summary>How the agents work together before the closing answer.</summary>
public enum OrchestratorStrategy
{
    /// <summary>
    /// The researcher and the critic write at the same time, without seeing each other:
    /// three model calls with the closing answer.
    /// </summary>
    Parallel,

    /// <summary>
    /// The researcher, the critic and the creative agent answer each other over two rounds:
    /// seven model calls with the closing answer.
    /// </summary>
    Debate,
}

/// <summary>One agent: what it is asked to do and how freely it writes.</summary>
/// <param name="Id">Stable id; the app picks the words shown to the user by it.</param>
/// <param name="Name">The name the other agents read above its passages.</param>
/// <param name="SystemPrompt">The instructions it writes under.</param>
/// <param name="Temperature">Lower is more focused, higher more varied.</param>
public sealed record AgentRole(string Id, string Name, string SystemPrompt, double Temperature)
{
    public static AgentRole Researcher { get; } = new(
        "researcher",
        "Researcher",
        "You are a meticulous researcher. Gather accurate information, cite sources, and verify claims. Focus on facts and evidence.",
        0.3);

    public static AgentRole Critic { get; } = new(
        "critic",
        "Critic",
        "You are a thoughtful critic. Identify logical fallacies, weak arguments, unsupported claims, and areas needing improvement. Be constructive but thorough.",
        0.5);

    public static AgentRole Creative { get; } = new(
        "creative",
        "Creative thinker",
        "You are a creative thinker. Generate novel ideas, explore unconventional approaches, and think outside the box. Don't be constrained by conventional wisdom.",
        0.9);

    /// <summary>Writes the closing answer from what the others wrote.</summary>
    public static AgentRole Synthesizer { get; } = new(
        "synthesizer",
        "Synthesizer",
        "You write the closing answer after others have worked on the same message. Answer the message yourself: "
        + "keep what they agree on, name what they still dispute and say which side has the better case, and leave out what nothing supports. "
        + "Do not go through their texts one by one; the reader has them.",
        0.5);
}

/// <summary>
/// What one agent wrote in one round.
/// </summary>
/// <param name="Agent">The agent; <see cref="AgentRole.Synthesizer"/> for the closing answer.</param>
/// <param name="Round">One-based round of a debate; 1 when there is only one.</param>
/// <param name="Text">What it wrote, or null when it failed or returned nothing.</param>
public sealed record AgentPassage(AgentRole Agent, int Round, string? Text);
