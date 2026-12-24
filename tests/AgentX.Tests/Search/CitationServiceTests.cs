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

    private const string LeasePage =
        "19. Energy and water\nThe Tenant pays for the electricity, gas and water it uses, as shown by the separate "
        + "meters. The meters are read by both parties together on the first and on the last day of the term.\n"
        + "24. Break option\nThe Tenant may end this Lease on 30 June 2027 by giving the Landlord at least six months "
        + "written notice. When it does so, the Tenant pays the Landlord a sum equal to three months rent, which is "
        + "12,600 euros. The notice has no effect if any rent is unpaid on that date.";

    [Theory]
    [InlineData("The Tenant may end the Lease on 30 June 2027 with six months written notice [1].", "...Break option The Tenant may end this Lease on 30 June 2027")]
    [InlineData("The notice is six months. Leaving costs three months' rent, 12,600 euros [1].", "...When it does so, the Tenant pays")]
    public void Excerpt_OfALongPassage_BeginsWithTheSentenceThatSupportsTheAnswer(string answer, string beginning)
    {
        // It used to be the top of the page, so a source for the break option showed the clause on energy.
        var chunk = new RagContextChunk { FileName = "lease.pdf", PageNumber = 4, ChunkText = LeasePage };

        var excerpt = _service.ExtractCitations(answer, [chunk]).Single().Excerpt;

        excerpt.Should().StartWith(beginning);
        excerpt.Length.Should().BeLessThanOrEqualTo(206, "200 characters and the dots on both sides");
    }

    [Fact]
    public void Excerpt_OfALongPassage_IsItsBeginning_WhenNoSentenceSupportsTheAnswer()
    {
        var chunk = new RagContextChunk { FileName = "lease.pdf", PageNumber = 4, ChunkText = LeasePage };

        _service.ExtractCitations("Yes [1].", [chunk]).Single().Excerpt.Should().StartWith("19. Energy and water The Tenant");
    }

    [Fact]
    public void Excerpt_IsTheWholeText_WhenNothingWasAdded()
    {
        var chunk = new RagContextChunk { FileName = "note.md", ChunkText = "Only this." };

        _service.ExtractCitations("Yes [1], yes [1], no [2].", [chunk])
            .Should().ContainSingle().Which.Excerpt.Should().Be("Only this.");
    }
}
