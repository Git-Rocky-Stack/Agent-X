using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Search;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Search;

/// <summary>
/// The compressor asks the model for the sentences of a passage that matter. What comes back
/// replaces the passage in the prompt and in the list of sources, so it has to be the passage's own
/// text, whatever the model wrote.
/// </summary>
public sealed class ContextualCompressorTests
{
    private const string Question = "Can we leave the lease early, and what does it cost?";

    private const string Passage =
        "23. Sharing\n\nThe Tenant may sublet the first floor as a whole.\n\n24. Break option\n\n" +
        "The Tenant may end this Lease on 30 June 2027 by giving the Landlord at least six\nmonths written notice. " +
        "The Tenant pays the Landlord a sum equal to three months rent, which is 12,600 euros.";

    private readonly Mock<IAiService> _ai = new();

    [Fact]
    public async Task ExtractFromThePassage_ReplacesIt()
    {
        // The line break inside the sentence is the PDF's; the model writes a space there.
        const string extract = "The Tenant may end this Lease on 30 June 2027 by giving the Landlord at least six months written notice.";
        ModelAnswers($$"""{"relevant": true, "extracted": "{{extract}}"}""");

        (await CompressAsync()).Should().Equal(extract);
    }

    [Fact]
    public async Task SentencesFromDifferentPlaces_ReplaceThePassage()
    {
        const string extract = "The Tenant may sublet the first floor as a whole. ... which is 12,600 euros.";
        ModelAnswers($$"""{"relevant": true, "extracted": "{{extract}}"}""");

        (await CompressAsync()).Should().Equal(extract);
    }

    [Theory]
    [InlineData(Question)]
    [InlineData("The Tenant can leave whenever it likes.")]
    [InlineData("The Tenant may sublet the first floor as a whole. There is no fee.")]
    [InlineData("...")]
    public async Task TextThatIsNotInThePassage_KeepsThePassage(string extract)
    {
        // The built-in model returned the question as the extract. The lease clause was gone from
        // the prompt, and the answer was that the documents do not say.
        ModelAnswers($$"""{"relevant": true, "extracted": "{{extract}}"}""");

        (await CompressAsync()).Should().Equal(Passage);
    }

    [Fact]
    public async Task PassageThatIsNotRelevant_IsLeftOut()
    {
        ModelAnswers("""{"relevant": false}""");

        (await CompressAsync()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("I cannot help with that.")]
    [InlineData("""{"relevant": true}""")]
    public async Task AnswerWithoutAnExtract_KeepsThePassage(string answer)
    {
        ModelAnswers(answer);

        (await CompressAsync()).Should().Equal(Passage);
    }

    private void ModelAnswers(string answer) => _ai
        .Setup(a => a.ChatAsync(It.IsAny<List<ChatMessage>>(), It.IsAny<string?>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(answer);

    private async Task<IEnumerable<string>> CompressAsync()
    {
        var compressor = new ContextualCompressor(_ai.Object, new LoggerConfiguration().CreateLogger());
        var chunks = await compressor.CompressAsync([new RagContextChunk { ChunkId = 1, ChunkText = Passage }], Question);
        return chunks.Select(c => c.ChunkText);
    }
}
