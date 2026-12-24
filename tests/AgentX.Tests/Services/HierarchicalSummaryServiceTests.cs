using System.Text.RegularExpressions;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Configuration;
using AgentX.Core.Documents;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Settings;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services;

public sealed class HierarchicalSummaryServiceTests
{
    private static readonly ILogger Silent = new LoggerConfiguration().CreateLogger();

    private readonly Mock<IAiService> _aiService = new();
    private readonly AppSettings _settings = new();

    /// <summary>Every request, in order: the prompt and its options.</summary>
    private readonly List<(string Prompt, ChatOptions Options)> _requests = [];

    [Fact]
    public async Task BuildSummaryAsync_of_a_text_that_fits_in_one_section_uses_its_summary_as_it_is()
    {
        var sut = NewService(prompt => IsKeyPointRequest(prompt) ? "1. First key point\n2. Second key point" : "The summary");

        var result = await sut.BuildSummaryAsync("Quarterly Review", ["Section alpha content", "Section beta content"]);

        result.DocumentTitle.Should().Be("Quarterly Review");
        result.DocumentSummary.Should().Be("The summary");
        result.SectionSummaries.Should().Equal("The summary");
        result.KeyPoints.Should().Equal("First key point", "Second key point");
        result.WasSectionLimitApplied.Should().BeFalse();
        _requests.Should().HaveCount(2);
        _requests.Should().OnlyContain(request =>
            request.Prompt.Contains("Section alpha content") && request.Prompt.Contains("Section beta content"));
    }

    [Fact]
    public async Task BuildSummaryAsync_reads_every_part_of_a_long_document()
    {
        // The guide promises that nothing is skipped.
        var passages = Passages(100);
        var sut = NewService(prompt => IsKeyPointRequest(prompt) ? "1. A point" : "A summary.");

        var result = await sut.BuildSummaryAsync("A long report", passages);

        var read = _requests.SelectMany(request => Markers(request.Prompt)).ToHashSet();
        read.Should().HaveCount(100);
        result.SectionsIncluded.Should().Be(result.TotalSections).And.BeGreaterThan(1);
        result.WasSectionLimitApplied.Should().BeFalse();
        result.KeyPoints.Should().Equal("A point");
    }

    [Theory]
    [InlineData(8192, 8192)]
    [InlineData(4096, 8192)]
    [InlineData(32_768, 2048)]
    public async Task BuildSummaryAsync_no_request_is_larger_than_the_context_window(int contextWindow, int localContextSize)
    {
        // The summaries of many sections are too long to combine in one request as well. A
        // model that gets more than its window holds drops the beginning without a word.
        _settings.ContextWindow = contextWindow;
        _settings.LocalContextSize = localContextSize;
        var window = Math.Min(contextWindow, localContextSize);
        var sut = NewService(prompt => IsKeyPointRequest(prompt)
            ? "1. A point"
            : string.Join(' ', Enumerable.Repeat("word", window / 8)));

        var result = await sut.BuildSummaryAsync("A long report", Passages(100));

        _requests.Should().OnlyContain(request =>
            TokenEstimator.Estimate(request.Prompt, TokenEstimator.DefaultCharsPerToken) + request.Options.MaxTokens <= window
            && request.Options.ContextWindow == window);
        result.DocumentSummary.Should().NotBeEmpty();
    }

    [Fact]
    public async Task BuildSummaryAsync_of_a_huge_document_covers_it_from_start_to_end_with_a_bounded_number_of_requests()
    {
        var sut = NewService(prompt => IsKeyPointRequest(prompt)
            ? "1. A point"
            : string.Join(' ', Enumerable.Repeat("word", 1_000)));

        var result = await sut.BuildSummaryAsync("A log file", Passages(2_000));

        _requests.Count.Should().BeLessThan(70);
        result.WasSectionLimitApplied.Should().BeTrue();

        var read = _requests.SelectMany(request => Markers(request.Prompt)).Distinct().Order().ToList();
        read[0].Should().Be(0);
        read[^1].Should().Be(1_999);
        read.Zip(read.Skip(1), (a, b) => b - a).Max().Should().BeLessThan(100, "no large part is left out");
    }

    [Fact]
    public async Task BuildSummaryAsync_without_text_asks_nothing()
    {
        var sut = NewService(_ => throw new InvalidOperationException("no request expected"));

        var result = await sut.BuildSummaryAsync("Empty", ["", "  "]);

        result.DocumentSummary.Should().BeEmpty();
        result.TotalSections.Should().Be(0);
    }

    [Fact]
    public async Task BuildSummaryAsync_keeps_numbers_that_start_a_key_point()
    {
        var sut = NewService(prompt => IsKeyPointRequest(prompt)
            ? "1. 2024 revenue grew 15%\n2) 3.5% inflation hit margins\n- 10 stores opened\n* Costs fell\n42 is the answer"
            : "Only section summary");

        var result = await sut.BuildSummaryAsync("Annual Report", ["The only section"]);

        result.KeyPoints.Should().Equal(
            "2024 revenue grew 15%",
            "3.5% inflation hit margins",
            "10 stores opened",
            "Costs fell",
            "42 is the answer");
    }

    private HierarchicalSummaryService NewService(Func<string, string> answer)
    {
        _aiService
            .Setup(service => service.ChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string?>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ChatMessage> messages, string? _, ChatOptions? options, CancellationToken _) =>
            {
                var prompt = messages.Single().Content;
                _requests.Add((prompt, options!));
                return answer(prompt);
            });

        var settings = new Mock<ISettingsService>();
        settings.Setup(service => service.GetSettingsAsync()).ReturnsAsync(_settings);

        var counter = new TokenCounter(Mock.Of<IRagConfiguration>(c => c.DefaultEmbeddingModel == "all-minilm"), Silent);
        return new HierarchicalSummaryService(
            _aiService.Object, new ChunkingService(counter, Silent), settings.Object, Silent);
    }

    private static bool IsKeyPointRequest(string prompt) => prompt.StartsWith("Extract the key points", StringComparison.Ordinal);

    /// <summary>Passages of about 2,000 characters, each with its number.</summary>
    private static List<string> Passages(int count) =>
        Enumerable.Range(0, count)
            .Select(i => $"[passage {i}] " + string.Join(' ', Enumerable.Repeat("some ordinary text.", 100)))
            .ToList();

    private static IEnumerable<int> Markers(string prompt) =>
        Regex.Matches(prompt, @"\[passage (\d+)\]").Select(match => int.Parse(match.Groups[1].Value));
}
