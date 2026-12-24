using AgentX.Core.AI;
using AgentX.Core.AI.Agents;
using AgentX.Core.AI.Models;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.AI.Agents;

/// <summary>
/// A Multi or Debate reply used to be put together by counting repeated word pairs and calling
/// them a consensus, and by scoring key words to name a "strongest position". Now the agents
/// write, and the model that gives the closing answer reads what they wrote.
/// </summary>
public sealed class MultiAgentOrchestratorTests
{
    private readonly Mock<IAiService> _aiService = new();
    private readonly List<(string Agent, string Prompt, ChatOptions Options)> _calls = [];

    [Fact]
    public async Task Parallel_agents_do_not_see_each_other_and_the_closing_answer_reads_both()
    {
        Answer(call => $"{call.Agent} text");

        var passages = await RunAsync("Plan the launch", OrchestratorStrategy.Parallel);

        passages.Select(passage => (passage.Agent, passage.Round, passage.Text)).Should().Equal(
            (AgentRole.Researcher, 1, "researcher text"),
            (AgentRole.Critic, 1, "critic text"),
            (AgentRole.Synthesizer, 1, "synthesizer text"));
        _calls.Should().HaveCount(3, "the tooltip and the guide tell the user so");
        _calls.Where(call => call.Agent != "synthesizer")
            .Should().NotContain(call => call.Prompt.Contains("text", StringComparison.Ordinal));
        _calls.Should().NotContain(call => !call.Prompt.StartsWith("Plan the launch", StringComparison.Ordinal));
        _calls[^1].Agent.Should().Be("synthesizer");
        _calls[^1].Prompt.Should().Contain("Researcher:\nresearcher text").And.Contain("Critic:\ncritic text");
    }

    [Fact]
    public async Task Debate_agents_answer_the_newest_passages_of_the_others()
    {
        var turns = new Dictionary<string, int>();
        Answer(call =>
        {
            turns[call.Agent] = turns.GetValueOrDefault(call.Agent) + 1;
            return $"{call.Agent} turn {turns[call.Agent]}";
        });

        var passages = await RunAsync("Tabs or spaces?", OrchestratorStrategy.Debate);

        passages.Select(passage => (passage.Agent.Id, passage.Round)).Should().Equal(
            ("researcher", 1), ("critic", 1), ("creative", 1),
            ("researcher", 2), ("critic", 2), ("creative", 2),
            ("synthesizer", 1));
        _calls.Should().HaveCount(7, "the tooltip and the guide tell the user so");

        _calls[0].Prompt.Should().Contain("State your position").And.NotContain("What the others hold");
        _calls[1].Prompt.Should().Contain("Researcher:\nresearcher turn 1").And.NotContain("What you wrote before");
        _calls[4].Prompt.Should()
            .Contain("Researcher:\nresearcher turn 2").And
            .Contain("Creative thinker:\ncreative turn 1").And
            .Contain("What you wrote before:\n\nCritic:\ncritic turn 1").And
            .NotContain("researcher turn 1");
        _calls[6].Prompt.Should()
            .Contain("researcher turn 2").And.Contain("critic turn 2").And.Contain("creative turn 2").And
            .NotContain("turn 1");
    }

    [Fact]
    public async Task A_passage_is_handed_over_before_the_next_one_is_asked_for()
    {
        Answer(call => $"{call.Agent} text");

        await foreach (var passage in Create().RunAsync("task", OrchestratorStrategy.Debate))
        {
            passage.Agent.Should().Be(AgentRole.Researcher);
            break;
        }

        _calls.Should().ContainSingle("the rest is only written when the reader asks for it");
    }

    [Theory]
    [InlineData(OrchestratorStrategy.Parallel)]
    [InlineData(OrchestratorStrategy.Debate)]
    public async Task An_agent_that_fails_leaves_its_place_empty_and_the_others_carry_on(OrchestratorStrategy strategy)
    {
        Answer(call => call.Agent == "critic"
            ? throw new HttpRequestException("(529): overloaded_error")
            : $"{call.Agent} text");

        var passages = await RunAsync("task", strategy);

        passages.Where(passage => passage.Text is null).Select(passage => passage.Agent).Distinct()
            .Should().Equal(AgentRole.Critic);
        passages[^1].Should().Be(new AgentPassage(AgentRole.Synthesizer, 1, "synthesizer text"));
        _calls[^1].Prompt.Should().NotContain("Critic:");
    }

    [Fact]
    public async Task A_provider_timeout_is_a_failed_agent_not_a_stopped_run()
    {
        Answer(call => call.Agent == "researcher"
            ? throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout")
            : "An answer.");

        var passages = await RunAsync("task", OrchestratorStrategy.Parallel);

        passages.Select(passage => passage.Text).Should().Equal(null, "An answer.", "An answer.");
    }

    [Theory]
    [InlineData(OrchestratorStrategy.Parallel, 2)]
    [InlineData(OrchestratorStrategy.Debate, 6)]
    public async Task Without_any_passage_there_is_no_closing_answer(OrchestratorStrategy strategy, int places)
    {
        Answer(_ => "  ");

        var passages = await RunAsync("task", strategy);

        passages.Should().HaveCount(places).And.NotContain(passage => passage.Text != null);
        _calls.Should().NotContain(call => call.Agent == "synthesizer");
    }

    [Theory]
    [InlineData(OrchestratorStrategy.Parallel)]
    [InlineData(OrchestratorStrategy.Debate)]
    public async Task Stopping_ends_the_run(OrchestratorStrategy strategy)
    {
        using var stop = new CancellationTokenSource();
        Answer(call =>
        {
            if (call.Agent == "critic")
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }

            return $"{call.Agent} text";
        });
        var received = new List<string>();

        var act = async () =>
        {
            await foreach (var passage in Create().RunAsync("task", strategy, stop.Token))
            {
                received.Add(passage.Agent.Id);
            }
        };

        await act.Should().ThrowAsync<OperationCanceledException>();
        received.Should().Equal(["researcher"], "what was written before the stop was handed over");
        _calls.Should().HaveCount(2, "no further agent is started");
    }

    [Fact]
    public async Task The_closing_prompt_fits_in_the_window_it_asks_for()
    {
        Answer(_ => string.Join(' ', Enumerable.Repeat("word", 5_000)));

        await RunAsync(new string('m', 8_000), OrchestratorStrategy.Debate);

        var closing = _calls[^1];
        var promptTokens = closing.Prompt.Length / 4;
        (promptTokens + closing.Options.MaxTokens).Should().BeLessThan(closing.Options.ContextWindow);
    }

    private MultiAgentOrchestrator Create() => new(_aiService.Object, Log.Logger);

    private async Task<List<AgentPassage>> RunAsync(string task, OrchestratorStrategy strategy)
    {
        var passages = new List<AgentPassage>();
        await foreach (var passage in Create().RunAsync(task, strategy))
        {
            passages.Add(passage);
        }

        return passages;
    }

    /// <summary>Records every model call by the agent it is for and answers it.</summary>
    private void Answer(Func<(string Agent, string Prompt), string> answer)
    {
        AgentRole[] agents = [AgentRole.Researcher, AgentRole.Critic, AgentRole.Creative, AgentRole.Synthesizer];
        _aiService
            .Setup(service => service.ChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string?>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (IReadOnlyList<ChatMessage> messages, string? systemPrompt, ChatOptions? options, CancellationToken _) =>
            {
                var agent = agents.Single(role => role.SystemPrompt == systemPrompt).Id;
                var prompt = messages.Should().ContainSingle().Subject.Content;
                _calls.Add((agent, prompt, options!));
                await Task.CompletedTask;
                return answer((agent, prompt));
            });
    }
}
