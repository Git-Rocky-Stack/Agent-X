using AgentX.Core.AI;
using AgentX.Core.Configuration;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Models;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Documents;

/// <summary>
/// Covers the recursive splitter that turns a document into the chunks everything
/// downstream embeds and retrieves. Its outputs are the unit of RAG: a chunk that loses
/// its character offsets breaks citation highlighting, and a chunk that quietly exceeds
/// the size budget gets truncated by the embedding model instead of rejected.
/// </summary>
public sealed class ChunkingServiceTests
{
    private static readonly ILogger Silent = new LoggerConfiguration().CreateLogger();

    private static ChunkingService Service() => new(Silent);

    /// <summary>The splitter with the token counter the app gives it.</summary>
    private static ChunkingService CountingService() =>
        new(new TokenCounter(Mock.Of<IRagConfiguration>(c => c.DefaultEmbeddingModel == "all-minilm"), Silent), Silent);

    // -- Parameter validation -------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ChunkText_NonPositiveChunkSize_Throws(int chunkSize)
    {
        var act = () => Service().ChunkText("some text here", chunkSize, 0);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("chunkSize");
    }

    [Fact]
    public void ChunkText_NegativeOverlap_Throws()
    {
        var act = () => Service().ChunkText("some text here", 100, -1);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("chunkOverlap");
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(10, 11)]
    public void ChunkText_OverlapAtOrAboveChunkSize_Throws(int chunkSize, int overlap)
    {
        // Overlap >= size cannot make forward progress; without the guard the grouping
        // loop re-emits the same tail forever.
        var act = () => Service().ChunkText("some text here", chunkSize, overlap);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("chunkOverlap");
    }

    // -- Empty and trivial input ----------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\n\t ")]
    public void ChunkText_BlankInput_ReturnsNoChunks(string text)
    {
        Service().ChunkText(text).Should().BeEmpty();
    }

    [Fact]
    public void ChunkText_ShortText_ProducesASingleChunk()
    {
        var chunks = Service().ChunkText("A short paragraph of text.", 512, 50);

        chunks.Should().ContainSingle();
        chunks[0].Index.Should().Be(0);
        chunks[0].Content.Should().Be("A short paragraph of text.");
        chunks[0].TokenCount.Should().Be(5);
    }

    [Fact]
    public void ChunkText_AttachesSectionTitleAndPageNumberToEveryChunk()
    {
        var chunks = Service().ChunkText(
            Words(60), chunkSize: 20, chunkOverlap: 0,
            sectionTitle: "Chapter 2", pageNumber: 7);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().OnlyContain(c => c.SectionTitle == "Chapter 2" && c.PageNumber == 7);
    }

    [Fact]
    public void ChunkText_IndexesChunksConsecutivelyFromZero()
    {
        var chunks = Service().ChunkText(Words(120), chunkSize: 20, chunkOverlap: 0);

        chunks.Select(c => c.Index).Should().Equal(Enumerable.Range(0, chunks.Count));
    }

    // -- Paragraph / sentence / word splitting --------------------------------

    [Fact]
    public void ChunkText_SplitsOnParagraphBoundariesBeforeAnythingElse()
    {
        var text = "First paragraph.\n\nSecond paragraph.\n\nThird paragraph.";

        var chunks = Service().ChunkText(text, chunkSize: 2, chunkOverlap: 0);

        chunks.Should().HaveCount(3);
        chunks[0].Content.Should().Be("First paragraph.");
        chunks[2].Content.Should().Be("Third paragraph.");
    }

    [Fact]
    public void ChunkText_DropsWhitespaceOnlyParagraphs()
    {
        var text = "Real content here.\n\n   \n\nMore real content.";

        var chunks = Service().ChunkText(text, chunkSize: 3, chunkOverlap: 0);

        chunks.Should().HaveCount(2);
        chunks.Should().OnlyContain(c => c.Content.Trim().Length > 0);
    }

    [Theory]
    [InlineData(". ")]
    [InlineData("! ")]
    [InlineData("? ")]
    public void ChunkText_OversizedParagraph_SplitsAtSentenceBoundaries(string separator)
    {
        // One paragraph of three sentences, each 5 words, with a 6-token budget: too big
        // for one chunk, so the sentence splitter has to run.
        var text = $"one two three four five{separator}six seven eight nine ten{separator}"
                 + "eleven twelve thirteen fourteen fifteen.";

        var chunks = Service().ChunkText(text, chunkSize: 6, chunkOverlap: 0);

        chunks.Should().HaveCount(3);
        chunks[0].Content.Should().StartWith("one two three");
        chunks[2].Content.Should().Contain("fifteen");
    }

    [Fact]
    public void ChunkText_SentenceEndingBeforeNewline_IsABoundaryToo()
    {
        var text = "one two three four five.\nsix seven eight nine ten.\neleven twelve thirteen fourteen.";

        var chunks = Service().ChunkText(text, chunkSize: 6, chunkOverlap: 0);

        chunks.Should().HaveCount(3);
    }

    [Fact]
    public void ChunkText_SentenceLongerThanTheBudget_SplitsAtWordBoundaries()
    {
        // A single 30-word sentence with no internal punctuation: paragraphs cannot help,
        // sentences cannot help, so the word splitter is the only path that fits.
        var chunks = Service().ChunkText(Words(30), chunkSize: 10, chunkOverlap: 0);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().OnlyContain(c => c.TokenCount <= 10);
    }

    [Fact]
    public void ChunkText_ReassemblesEveryWordOfTheSource()
    {
        var source = Words(75);

        var rebuilt = string.Join(" ", Service().ChunkText(source, chunkSize: 12, chunkOverlap: 0)
            .Select(c => c.Content));

        rebuilt.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Should().Equal(source.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    // -- The token budget -----------------------------------------------------

    /// <summary>Texts that offer few or no places to split.</summary>
    public static TheoryData<string, string> HardToSplitTexts() => new()
    {
        { "long words, one sentence", string.Join(' ', Enumerable.Repeat("internationalization", 400)) },
        { "Chinese without punctuation", string.Concat(Enumerable.Repeat("\u4eba\u5de5\u667a\u80fd\u6587\u4ef6", 300)) },
        { "Chinese sentences", string.Concat(Enumerable.Repeat("\u8fd9\u662f\u4e00\u4e2a\u53e5\u5b50\u3002", 300)) },
        { "Japanese and English", string.Concat(Enumerable.Repeat("\u3053\u308c\u306f Windows \u306e\u30a2\u30d7\u30ea\u3067\u3059\uff01", 200)) },
        { "an encoded blob", string.Concat(Enumerable.Repeat("QWxhZGRpbjpvcGVuIHNlc2FtZQ", 200)) },
        { "very short sentences", string.Join(' ', Enumerable.Repeat("Yes.", 800)) },
        { "very short paragraphs", string.Join("\n\n", Enumerable.Repeat("abcd", 800)) },
        { "Windows line ends", string.Join("\r\n", Enumerable.Repeat("one line of a longer text", 200)) },
        { "a wide gap", "before" + new string('\n', 5_000) + "after" },
    };

    [Theory]
    [MemberData(nameof(HardToSplitTexts))]
    public void ChunkText_StaysWithinTheTokenBudget_AndKeepsAllTheText(string what, string text)
    {
        // What exceeds the budget is cut off by the embedding model without a word, so that
        // part of the document could never be found.
        var chunks = CountingService().ChunkText(text, chunkSize: 100, chunkOverlap: 0);

        chunks.Should().OnlyContain(c => c.TokenCount > 0 && c.TokenCount <= 100, what);
        WithoutWhitespace(string.Concat(chunks.Select(c => c.Content))).Should().Be(WithoutWhitespace(text), what);
    }

    [Theory]
    [MemberData(nameof(HardToSplitTexts))]
    public void ChunkText_EveryChunkIsTheSourceTextBetweenItsOffsets(string what, string text)
    {
        var chunks = CountingService().ChunkText(text, chunkSize: 100, chunkOverlap: 20);

        chunks.Should().OnlyContain(c => c.TokenCount <= 100, what);
        chunks.Should().OnlyContain(c => c.Content == text.Substring(c.StartCharOffset, c.EndCharOffset - c.StartCharOffset), what);
    }

    [Fact]
    public void ChunkText_ChineseSentences_EndTheirChunksAtTheFullStop()
    {
        var text = string.Concat(Enumerable.Repeat("\u8fd9\u662f\u4e00\u4e2a\u53e5\u5b50\u3002", 100));

        var chunks = CountingService().ChunkText(text, chunkSize: 100, chunkOverlap: 0);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().OnlyContain(c => c.Content.EndsWith('\u3002'));
    }

    [Fact]
    public void ChunkText_TextWithoutSpaces_OverlapsToo()
    {
        var text = string.Concat(Enumerable.Range(0, 600).Select(i => (char)(0x4E00 + i)));

        var chunks = CountingService().ChunkText(text, chunkSize: 100, chunkOverlap: 20);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Zip(chunks.Skip(1)).Should().OnlyContain(pair => pair.Second.StartCharOffset < pair.First.EndCharOffset);
    }

    [Fact]
    public void ChunkText_NeverCutsACharacterInHalf()
    {
        var text = string.Concat(Enumerable.Repeat("\U0001F600", 501)).Insert(1_000, "x");

        var chunks = CountingService().ChunkText(text, chunkSize: 25, chunkOverlap: 5);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Where(c => char.IsLowSurrogate(c.Content[0]) || char.IsHighSurrogate(c.Content[^1])).Should().BeEmpty();
    }

    [Theory]
    [InlineData("\r\n\r\n")]
    [InlineData("\n  \n")]
    [InlineData("\r\n\t\r\n\r\n")]
    public void ChunkText_BlankLinesOfEveryKindSeparateParagraphs(string gap)
    {
        var text = $"First paragraph{gap}Second paragraph{gap}Third paragraph";

        var chunks = Service().ChunkText(text, chunkSize: 3, chunkOverlap: 0);

        chunks.Select(c => c.Content).Should().Equal("First paragraph", "Second paragraph", "Third paragraph");
    }

    [Theory]
    [InlineData(".\r\n")]
    [InlineData("!\n")]
    [InlineData("?\t")]
    [InlineData("\u3002")]
    [InlineData("\uff1f")]
    public void ChunkText_OversizedParagraph_SplitsAfterEverySentenceEnd(string end)
    {
        var text = $"one two three{end}four five six{end}seven eight nine";

        var chunks = Service().ChunkText(text, chunkSize: 4, chunkOverlap: 0);

        chunks.Select(c => c.Content).Should().Equal(
            "one two three" + end.TrimEnd(), "four five six" + end.TrimEnd(), "seven eight nine");
    }

    [Fact]
    public void ChunkText_KeepsTheLineBreaksBetweenParagraphs()
    {
        // A heading that runs into the text below it, or two functions on one line, mean
        // something else to the model that reads the chunk.
        var chunks = Service().ChunkText("# Heading\n\nThe text below it.", 512, 0);

        chunks.Should().ContainSingle().Which.Content.Should().Be("# Heading\n\nThe text below it.");
    }

    // -- Offsets --------------------------------------------------------------

    [Fact]
    public void ChunkText_FirstChunkStartsAtTheStartOfTheSource()
    {
        var chunks = Service().ChunkText("First paragraph.\n\nSecond paragraph.", 3, 0);

        chunks[0].StartCharOffset.Should().Be(0);
    }

    [Fact]
    public void ChunkText_OffsetsAdvanceAndStayInsideTheSource()
    {
        var source = "First paragraph.\n\nSecond paragraph.\n\nThird paragraph.";

        var chunks = Service().ChunkText(source, 3, 0);

        chunks.Should().BeInAscendingOrder(c => c.StartCharOffset);
        chunks.Should().OnlyContain(c => c.EndCharOffset <= source.Length);
        chunks.Should().OnlyContain(c => c.StartCharOffset < c.EndCharOffset);
    }

    // -- Overlap --------------------------------------------------------------

    [Fact]
    public void ChunkText_WithOverlap_RepeatsTheTailOfThePreviousChunk()
    {
        var text = "alpha bravo.\n\ncharlie delta.\n\necho foxtrot.\n\ngolf hotel.";

        var overlapped = Service().ChunkText(text, chunkSize: 4, chunkOverlap: 2);
        var plain = Service().ChunkText(text, chunkSize: 4, chunkOverlap: 0);

        overlapped.Count.Should().BeGreaterThan(plain.Count,
            "carrying tokens forward means fewer new tokens fit per chunk");

        // The overlap is the last chunkOverlap tokens of chunk 0; here that is exactly its
        // last two-word segment, so chunk 1 opens with it.
        overlapped[0].Content.Should().EndWith("charlie delta.");
        overlapped[1].Content.Should().StartWith("charlie delta.");
    }

    [Fact]
    public void ChunkText_Overlap_IsATokenSliceNotWholeParagraphs()
    {
        // Three 300-token paragraphs, size 512, overlap 50: whole-paragraph overlap produced
        // chunks of 300, 600 and 600 tokens, embedding every paragraph twice.
        var text = string.Join("\n\n", Enumerable.Range(0, 3).Select(p => Words(300, prefix: $"p{p}w")));

        var chunks = Service().ChunkText(text, chunkSize: 512, chunkOverlap: 50);

        chunks.Should().OnlyContain(c => c.TokenCount <= 512);
        chunks.Select(c => c.TokenCount).Should().Equal(300, 350, 350);
        chunks[1].Content.Should().StartWith("p0w250 ").And.Contain("p1w0");
        chunks[1].Content.Should().NotContain("p0w249 ");
    }

    [Fact]
    public void ChunkText_Overlap_NeverPushesAChunkPastTheSizeLimit()
    {
        // Size 10, overlap 5, eight-word segments: the next segment leaves room for only two
        // overlap words, so only two are carried.
        var text = Words(8, prefix: "a") + ".\n\n" + Words(8, prefix: "b") + ".";

        var chunks = Service().ChunkText(text, chunkSize: 10, chunkOverlap: 5);

        chunks.Should().OnlyContain(c => c.TokenCount <= 10);
        chunks[1].Content.Should().StartWith("a6 a7.");
    }

    [Fact]
    public void ChunkText_PartialOverlap_KeepsSourceOffsets()
    {
        var source = "one two three four five six seven eight.\n\nnine ten eleven twelve thirteen fourteen fifteen sixteen.";

        var chunks = Service().ChunkText(source, chunkSize: 10, chunkOverlap: 2);

        chunks[1].Content.Should().StartWith("seven eight.");
        chunks[1].StartCharOffset.Should().Be(source.IndexOf("seven", StringComparison.Ordinal));
    }

    [Fact]
    public void ChunkText_ZeroOverlap_RepeatsNothing()
    {
        var text = "alpha bravo.\n\ncharlie delta.\n\necho foxtrot.";

        var chunks = Service().ChunkText(text, chunkSize: 4, chunkOverlap: 0);

        chunks[1].Content.Should().NotContain("bravo");
    }

    // -- Token counting -------------------------------------------------------

    [Fact]
    public void ChunkText_WithoutATokenCounter_ApproximatesTokensAsWords()
    {
        var chunks = Service().ChunkText("one two three four", 512, 0);

        chunks[0].TokenCount.Should().Be(4);
    }

    [Fact]
    public void ChunkText_WithATokenCounter_UsesItInsteadOfTheWordApproximation()
    {
        var counter = new Mock<ITokenCounter>();
        counter.Setup(c => c.CountTokens(It.IsAny<string>()))
               .Returns((string t) => t.Length);   // deliberately not word count

        var chunks = new ChunkingService(counter.Object, Silent).ChunkText("one two three four", 512, 0);

        chunks[0].TokenCount.Should().Be("one two three four".Length);
        counter.Verify(c => c.CountTokens(It.IsAny<string>()), Times.AtLeastOnce);
    }

    // -- ChunkDocument --------------------------------------------------------

    [Fact]
    public void ChunkDocument_NullDocument_Throws()
    {
        var act = () => Service().ChunkDocument(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ChunkDocument_NoExtractedText_ReturnsNoChunks(string text)
    {
        Service().ChunkDocument(Doc(text)).Should().BeEmpty();
    }

    [Fact]
    public void ChunkDocument_SinglePage_ChunksAsOneStreamWithNoPageNumber()
    {
        var chunks = Service().ChunkDocument(Doc("alpha bravo charlie.", pageCount: 1), 512, 50);

        chunks.Should().ContainSingle();
        chunks[0].PageNumber.Should().BeNull();
    }

    [Fact]
    public void ChunkDocument_FormFeedsWithMultiplePages_TagsChunksWithOneBasedPageNumbers()
    {
        var doc = Doc("page one text.\fpage two text.\fpage three text.", pageCount: 3);

        var chunks = Service().ChunkDocument(doc, chunkSize: 4, chunkOverlap: 0);

        chunks.Select(c => c.PageNumber).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void ChunkDocument_PagedChunks_CarryAGlobalIndexAndGlobalOffsets()
    {
        var doc = Doc("page one text.\fpage two text.\fpage three text.", pageCount: 3);

        var chunks = Service().ChunkDocument(doc, chunkSize: 4, chunkOverlap: 0);

        chunks.Select(c => c.Index).Should().Equal(0, 1, 2);
        chunks.Should().BeInAscendingOrder(c => c.StartCharOffset);
        chunks[1].StartCharOffset.Should().BeGreaterThan(chunks[0].EndCharOffset - 1,
            "page two's offsets are relative to the whole document, not to page two");
    }

    [Fact]
    public void ChunkDocument_BlankPage_IsSkippedButStillAdvancesTheOffset()
    {
        var doc = Doc("page one text.\f   \fpage three text.", pageCount: 3);

        var chunks = Service().ChunkDocument(doc, chunkSize: 4, chunkOverlap: 0);

        chunks.Select(c => c.PageNumber).Should().Equal(1, 3);
        chunks[1].StartCharOffset.Should().BeGreaterThan("page one text.\f   \f".Length - 1);
    }

    [Fact]
    public void ChunkDocument_FormFeedsButOnlyOnePage_StaysOnTheSingleStreamPath()
    {
        var doc = Doc("page one text.\fpage two text.", pageCount: 1);

        Service().ChunkDocument(doc, 512, 50).Should().OnlyContain(c => c.PageNumber == null);
    }

    // -- Adaptive override ----------------------------------------------------

    [Theory]
    [InlineData(ContentType.Code)]
    [InlineData(ContentType.Table)]
    public void ChunkDocument_AdaptiveAnalyzer_OverridesTheCallerForCodeAndTables(ContentType type)
    {
        var adaptive = Analyzer(type, recommended: 4);

        var chunks = new ChunkingService(null, adaptive.Object, Silent)
            .ChunkDocument(Doc(Words(40)), chunkSize: 40, chunkOverlap: 0);

        chunks.Should().HaveCountGreaterThan(1,
            "a recommended size of 4 must beat the caller's 40 for code and table content");
        chunks.Should().OnlyContain(c => c.TokenCount <= 4);
    }

    [Theory]
    [InlineData(ContentType.Prose)]
    [InlineData(ContentType.List)]
    [InlineData(ContentType.Mixed)]
    public void ChunkDocument_AdaptiveAnalyzer_DefersToTheCallerForEverythingElse(ContentType type)
    {
        var adaptive = Analyzer(type, recommended: 4);

        var chunks = new ChunkingService(null, adaptive.Object, Silent)
            .ChunkDocument(Doc(Words(40)), chunkSize: 40, chunkOverlap: 0);

        chunks.Should().ContainSingle("the caller's chunkSize is the user-tuned setting");
    }

    [Fact]
    public void ChunkDocument_AdaptiveSizeBelowTheCallersOverlap_ClampsTheOverlapInsteadOfThrowing()
    {
        // A saved overlap of 10 is valid for a chunk size of 40, but not for the analyzer's
        // recommended 4; the document must still be chunked.
        var adaptive = Analyzer(ContentType.Code, recommended: 4);

        var chunks = new ChunkingService(null, adaptive.Object, Silent)
            .ChunkDocument(Doc(Words(40)), chunkSize: 40, chunkOverlap: 10);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().OnlyContain(c => c.TokenCount <= 4);
    }

    [Fact]
    public void ChunkDocument_AdaptiveSize_KeepsTheShareOfTheOverlap()
    {
        // Half of every chunk repeats the one before it. Taking the overlap of 20 along to a
        // chunk of 10 would leave room for one new word in each.
        var adaptive = Analyzer(ContentType.Code, recommended: 10);

        var chunks = new ChunkingService(null, adaptive.Object, Silent)
            .ChunkDocument(Doc(Words(100, separator: "\n\n")), chunkSize: 40, chunkOverlap: 20);

        chunks.Should().HaveCount(19).And.OnlyContain(c => c.TokenCount == 10);
    }

    [Fact]
    public void ChunkText_OverlapAlmostAsLargeAsTheChunk_StillMovesOnByHalfAChunk()
    {
        // One long sentence, so the pieces are cut by size alone.
        var chunks = Service().ChunkText(Words(100), chunkSize: 10, chunkOverlap: 9);

        chunks.Should().HaveCountLessThan(25).And.OnlyContain(c => c.TokenCount <= 10);
    }

    [Fact]
    public void ChunkDocument_AdaptiveRecommendationMatchesTheCaller_ChangesNothing()
    {
        var adaptive = Analyzer(ContentType.Code, recommended: 40);

        var chunks = new ChunkingService(null, adaptive.Object, Silent)
            .ChunkDocument(Doc(Words(40)), chunkSize: 40, chunkOverlap: 0);

        chunks.Should().ContainSingle();
    }

    [Fact]
    public void ChunkDocument_AdaptiveAnalyzerThrows_FallsBackToTheCallerInsteadOfFailing()
    {
        var adaptive = new Mock<IAdaptiveChunkingService>();
        adaptive.Setup(a => a.AnalyzeContent(It.IsAny<string>(), It.IsAny<string?>()))
                .Throws(new InvalidOperationException("analyzer exploded"));

        var chunks = new ChunkingService(null, adaptive.Object, Silent)
            .ChunkDocument(Doc(Words(40)), chunkSize: 40, chunkOverlap: 0);

        chunks.Should().ContainSingle("a broken analyzer must not lose the document");
    }

    // -- Constructors ---------------------------------------------------------

    [Fact]
    public void ParameterlessConstructor_Works()
    {
        new ChunkingService().ChunkText("alpha bravo charlie").Should().ContainSingle();
    }

    [Fact]
    public void NullLogger_FallsBackToTheStaticLoggerInsteadOfThrowing()
    {
        new ChunkingService(null!).ChunkText("alpha bravo").Should().ContainSingle();
    }

    // -- Helpers --------------------------------------------------------------

    private static Mock<IAdaptiveChunkingService> Analyzer(ContentType type, int recommended)
    {
        var mock = new Mock<IAdaptiveChunkingService>();
        mock.Setup(a => a.AnalyzeContent(It.IsAny<string>(), It.IsAny<string?>()))
            .Returns(new AdaptiveChunkInfo { ContentType = type, RecommendedChunkSize = recommended });
        return mock;
    }

    private static ProcessedDocument Doc(string text, int pageCount = 1) => new()
    {
        FileName = "sample.txt",
        FilePath = @"C:\docs\sample.txt",
        FileType = ".txt",
        ExtractedText = text,
        PageCount = pageCount,
        WordCount = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length,
    };

    private static string WithoutWhitespace(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>A single sentence of <paramref name="count"/> distinct words, no punctuation.</summary>
    private static string Words(int count, string prefix = "w", string separator = " ") =>
        string.Join(separator, Enumerable.Range(0, count).Select(i => $"{prefix}{i}"));
}
