using System.Runtime.CompilerServices;
using System.Text;
using AgentX.Core.AI.Models;
using AgentX.Core.Helpers;
using Serilog;

namespace AgentX.Core.AI.Agents;

/// <inheritdoc cref="IMultiAgentOrchestrator" />
public sealed class MultiAgentOrchestrator : IMultiAgentOrchestrator
{
    private const int DebateRounds = 2;
    private const int PassageMaxTokens = 1_500;
    private const int ClosingAnswerMaxTokens = 2_000;

    // The closing prompt holds the message, the recent conversation and three passages. That is
    // more than the chat's default window of 4,096 tokens and fits in the one asked for here.
    private const int ContextWindow = 8_192;
    private const int QuotedPassageMaxLength = 2_500;

    private const string PassageInstruction =
        "Write for the person who asked, in the language of their message, in no more than 250 words.";

    private static readonly IReadOnlyList<AgentRole> ParallelAgents = [AgentRole.Researcher, AgentRole.Critic];

    private static readonly IReadOnlyList<AgentRole> DebateAgents =
        [AgentRole.Researcher, AgentRole.Critic, AgentRole.Creative];

    private readonly IAiService _aiService;
    private readonly ILogger _log;

    public MultiAgentOrchestrator(IAiService aiService, ILogger logger)
    {
        _aiService = aiService ?? throw new ArgumentNullException(nameof(aiService));
        _log = logger?.ForContext<MultiAgentOrchestrator>() ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AgentPassage> RunAsync(
        string task,
        OrchestratorStrategy strategy,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        // The newest passage of every agent that has written one, oldest first.
        var written = new List<AgentPassage>();

        var passages = strategy == OrchestratorStrategy.Debate
            ? DebateAsync(task, written, ct)
            : WriteSideBySideAsync(task, ct);
        await foreach (var passage in passages)
        {
            if (passage.Text is not null)
            {
                written.RemoveAll(earlier => earlier.Agent == passage.Agent);
                written.Add(passage);
            }

            yield return passage;
        }

        if (written.Count == 0)
        {
            _log.Warning("No agent wrote anything; there is no closing answer");
            yield break;
        }

        yield return await WriteAsync(
            AgentRole.Synthesizer,
            round: 1,
            BuildClosingPrompt(task, written),
            ClosingAnswerMaxTokens,
            ct);
    }

    private async IAsyncEnumerable<AgentPassage> WriteSideBySideAsync(
        string task,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var prompt = $"{task}\n\n{PassageInstruction}";
        var running = ParallelAgents
            .Select(agent => WriteAsync(agent, round: 1, prompt, PassageMaxTokens, ct))
            .ToList();
        foreach (var passage in running)
        {
            yield return await passage;
        }
    }

    /// <summary>
    /// Every agent reads the newest passage of each of the others, which <paramref name="written"/>
    /// holds while the caller adds to it.
    /// </summary>
    private async IAsyncEnumerable<AgentPassage> DebateAsync(
        string task,
        IReadOnlyList<AgentPassage> written,
        [EnumeratorCancellation] CancellationToken ct)
    {
        for (var round = 1; round <= DebateRounds; round++)
        {
            foreach (var agent in DebateAgents)
            {
                yield return await WriteAsync(
                    agent, round, BuildDebatePrompt(task, agent, written), PassageMaxTokens, ct);
            }
        }
    }

    private async Task<AgentPassage> WriteAsync(
        AgentRole agent,
        int round,
        string prompt,
        int maxTokens,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var text = await _aiService.ChatAsync(
                [ChatMessage.User(prompt)],
                agent.SystemPrompt,
                new ChatOptions { Temperature = agent.Temperature, MaxTokens = maxTokens, ContextWindow = ContextWindow },
                ct);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return new AgentPassage(agent, round, text.Trim());
            }

            _log.Warning("Agent {Agent} returned nothing in round {Round}", agent.Id, round);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // A timeout inside a provider is an OperationCanceledException too. Without the
            // caller's own token being cancelled it is this agent's failure.
            _log.Warning(ex, "Agent {Agent} failed in round {Round}", agent.Id, round);
        }

        return new AgentPassage(agent, round, Text: null);
    }

    private static string BuildDebatePrompt(string task, AgentRole agent, IReadOnlyList<AgentPassage> written)
    {
        var prompt = new StringBuilder(task);
        prompt.Append("\n\nYou are debating this with others. Your part: ").Append(agent.Name).Append('.');

        var others = written.Where(passage => passage.Agent != agent).ToList();
        if (others.Count > 0)
        {
            prompt.Append("\n\nWhat the others hold:");
            AppendPassages(prompt, others);
        }

        if (written.FirstOrDefault(passage => passage.Agent == agent) is { } own)
        {
            prompt.Append("\n\nWhat you wrote before:");
            AppendPassages(prompt, [own]);
        }

        prompt.Append(others.Count > 0
            ? "\n\nAnswer them: say what you accept, what you dispute, and why."
            : "\n\nState your position and what it rests on.");
        return prompt.Append(' ').Append(PassageInstruction).ToString();
    }

    private static string BuildClosingPrompt(string task, IReadOnlyList<AgentPassage> written)
    {
        var prompt = new StringBuilder(task);
        prompt.Append("\n\nWhat the others wrote:");
        AppendPassages(prompt, written);
        return prompt
            .Append("\n\nNow give the closing answer to the person who asked, in the language of their message.")
            .ToString();
    }

    private static void AppendPassages(StringBuilder prompt, IEnumerable<AgentPassage> passages)
    {
        foreach (var passage in passages)
        {
            prompt
                .Append("\n\n")
                .Append(passage.Agent.Name)
                .Append(":\n")
                .Append(Excerpt.Cut(passage.Text!, QuotedPassageMaxLength));
        }
    }
}
