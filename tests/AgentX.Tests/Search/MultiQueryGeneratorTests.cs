using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Search;
using FluentAssertions;
using Moq;
using Serilog.Core;
using Xunit;

namespace AgentX.Tests.Search;

public sealed class MultiQueryGeneratorTests
{
    private readonly Mock<IAiService> _aiService = new();

    [Fact]
    public async Task Bullets_and_numbers_of_the_list_are_removed()
    {
        SetupAnswer("1. first phrasing\n2) second phrasing\n- third phrasing\n* fourth phrasing");

        var queries = await CreateSut().GenerateQueryVariationsAsync("original", count: 4);

        queries.Should().Equal("original", "first phrasing", "second phrasing", "third phrasing", "fourth phrasing");
    }

    [Fact]
    public async Task A_number_that_belongs_to_the_query_stays()
    {
        SetupAnswer("2024 budget overview\n1. 2024 spending plan\n3D printing costs\n.NET release notes");

        var queries = await CreateSut().GenerateQueryVariationsAsync("budget 2024", count: 4);

        queries.Skip(1).Should().Equal("2024 budget overview", "2024 spending plan", "3D printing costs", ".NET release notes");
    }

    [Fact]
    public async Task Without_an_answer_the_query_itself_is_searched()
    {
        _aiService.Setup(Chat).ThrowsAsync(new HttpRequestException("offline"));

        (await CreateSut().GenerateQueryVariationsAsync("original")).Should().Equal("original");
    }

    [Fact]
    public async Task A_stopped_search_does_not_go_on_with_the_original_query()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        _aiService.Setup(Chat).ThrowsAsync(new OperationCanceledException(stop.Token));

        var act = () => CreateSut().GenerateQueryVariationsAsync("original", ct: stop.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static readonly System.Linq.Expressions.Expression<Func<IAiService, Task<string>>> Chat =
        service => service.ChatAsync(
            It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<string?>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>());

    private void SetupAnswer(string answer) => _aiService.Setup(Chat).ReturnsAsync(answer);

    private MultiQueryGenerator CreateSut() => new(_aiService.Object, Logger.None);
}
