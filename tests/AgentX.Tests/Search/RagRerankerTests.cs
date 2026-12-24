using AgentX.Core.Search;
using FluentAssertions;
using Serilog.Core;
using Xunit;

namespace AgentX.Tests.Search;

public sealed class RagRerankerTests
{
    private readonly RagReranker _reranker = new(Logger.None);

    [Fact]
    public void Rerank_reports_scores_of_at_most_one_and_keeps_the_order_of_the_boosted_scores()
    {
        // The score of a cited passage is shown and exported as a percentage.
        var chunks = new List<RagContextChunk>
        {
            Chunk(1, 1.0f, "The invoice lists the hardware."),
            Chunk(2, 0.95f, "Notice period and termination fees of the contract."),
            Chunk(3, 0.5f, "An unrelated remark about the weather."),
        };

        var ranked = _reranker.Rerank(chunks, "contract termination notice invoice");

        ranked.Select(c => c.ChunkId).Should().Equal(2, 1, 3);
        ranked.Select(c => c.RelevanceScore).Should().Equal(1.0f, 1.0f, 0.5f);
    }

    private static RagContextChunk Chunk(long id, float score, string text) => new()
    {
        ChunkId = id,
        DocumentId = id,
        ChunkText = text,
        RelevanceScore = score
    };
}
