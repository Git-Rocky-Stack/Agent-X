using AgentX.Core.Search;
using FluentAssertions;
using Serilog;
using Xunit;

namespace AgentX.Tests.Search;

/// <summary>A source shows the text of the page it names.</summary>
public sealed class CitationServiceTests
{
    private readonly CitationService _service = new(new LoggerConfiguration().CreateLogger());

    [Fact]
    public void Excerpt_IsThePassageThatWasFound_NotTheTextBeforeIt()
    {
        // The model reads the neighbouring passages too. The excerpt used to begin with them, so a
        // source for page 4 showed the text of page 3.
        var chunk = new RagContextChunk
        {
            FileName = "lease.pdf",
            PageNumber = 4,
            ChunkText = "Page three.\n\nPage four.\n\nPage five.",
            SourceText = "Page four.",
        };

        var citation = _service.ExtractCitations("It says so [1].", [chunk]).Single();

        citation.PageNumber.Should().Be(4);
        citation.Excerpt.Should().Be("Page four.");
    }

    [Fact]
    public void Excerpt_IsTheWholeText_WhenNothingWasAdded()
    {
        var chunk = new RagContextChunk { FileName = "note.md", ChunkText = "Only this." };

        _service.ExtractCitations("Yes [1], yes [1], no [2].", [chunk])
            .Should().ContainSingle().Which.Excerpt.Should().Be("Only this.");
    }
}
