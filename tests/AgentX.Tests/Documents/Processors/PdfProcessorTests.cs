using System.Text;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Processors;
using FluentAssertions;
using Serilog;
using Xunit;

namespace AgentX.Tests.Documents.Processors;

/// <summary>
/// Tests for <see cref="PdfProcessor"/> against small PDFs written byte by byte, so no font
/// or rendering support is needed to produce them. Covers the page markers the chunker
/// depends on and the failure reporting that replaced "import as empty success".
/// </summary>
public sealed class PdfProcessorTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly PdfProcessor _processor = new();

    public PdfProcessorTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "agentx-pdfprocessor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDirectory, recursive: true); } catch (IOException) { }
    }

    // Page markers

    [Fact]
    public async Task ProcessAsync_MultiPagePdf_SeparatesPagesWithFormFeeds()
    {
        // The chunker only records page numbers when pages are separated by '\f'; the
        // processor used to join pages with a newline, so PageNumber was never populated.
        var path = WritePdf("two-pages.pdf", ShowText("Hello page one"), ShowText("Hello page two"));

        var document = await _processor.ProcessAsync(path);

        document.PageCount.Should().Be(2);
        document.ExtractedText.Should().Be("Hello page one\fHello page two");
    }

    [Fact]
    public async Task ProcessAsync_ChunksCarryTheirPageNumbers_IncludingAfterAnEmptyPage()
    {
        var path = WritePdf("gap.pdf", ShowText("First page words"), string.Empty, ShowText("Third page words"));

        var document = await _processor.ProcessAsync(path);
        var chunks = new ChunkingService(new LoggerConfiguration().CreateLogger()).ChunkDocument(document, 512, 50);

        chunks.Select(c => c.PageNumber).Should().Equal(1, 3);
    }

    // Failures are reported, not imported as empty documents

    [Fact]
    public async Task ProcessAsync_CorruptFile_ThrowsAnExtractionFailure()
    {
        var path = Path.Combine(_tempDirectory, "corrupt.pdf");
        await File.WriteAllTextAsync(path, "%PDF-1.4\nthis is not really a pdf");

        var act = () => _processor.ProcessAsync(path);

        (await act.Should().ThrowAsync<DocumentExtractionException>())
            .Which.Message.Should().Contain("corrupt.pdf");
    }

    [Fact]
    public async Task ProcessAsync_PdfWithoutATextLayer_ThrowsAnExtractionFailure()
    {
        var path = WritePdf("scan.pdf", string.Empty, string.Empty);

        var act = () => _processor.ProcessAsync(path);

        await act.Should().ThrowAsync<DocumentExtractionException>().WithMessage("*no extractable text layer*");
    }

    [Fact]
    public async Task ProcessAsync_TextThatCannotBeDecoded_ThrowsInsteadOfIndexingGarbage()
    {
        // Two-byte glyph numbers of a font that does not say which characters they stand for.
        var path = WritePdf(
            "cid.pdf",
            GlyphFont(unicodeMap: null),
            "BT /F1 12 Tf 72 720 Td <000100020003000400050006000700080009> Tj ET");

        var act = () => _processor.ProcessAsync(path);

        await act.Should().ThrowAsync<DocumentExtractionException>().WithMessage("*cannot decode*");
    }

    // The fonts that office programs and browsers write

    [Fact]
    public async Task ProcessAsync_FontWithAUnicodeMap_ReadsTheText()
    {
        // Edge, Chrome and Word store glyph numbers and a map to the characters. The reader did
        // not apply the map, so every PDF saved from them was recorded as Failed.
        var path = WritePdf(
            "browser.pdf",
            GlyphFont(UnicodeMap),
            "BT /F1 12 Tf 72 720 Td <00010002000300040005> Tj ET");

        var document = await _processor.ProcessAsync(path);

        document.ExtractedText.Should().Be("Miete");
        document.WordCount.Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_WordsPlacedOnePerCommand_KeepsTheSpacesAndTheLines()
    {
        // Many programs write no space characters and move the pen instead.
        var path = WritePdf(
            "placed.pdf",
            "BT /F1 12 Tf 72 720 Td (Break) Tj 60 0 Td (option) Tj -60 -16 Td (Rent) Tj ET");

        var document = await _processor.ProcessAsync(path);

        document.ExtractedText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Should().Equal("Break", "option", "Rent");
    }

    [Theory]
    [InlineData("Plain readable sentence, with punctuation!", false)]
    [InlineData("\u0000\u0001\u0000\u0002\u0000\u0003\u0000\u0004", true)]
    [InlineData("Mostly fine text\u0001", false)]
    [InlineData("\uE000\uE001\uE002 ab", true)]
    public void LooksUndecodable_FlagsControlAndPrivateUseHeavyText(string text, bool expected)
    {
        PdfProcessor.LooksUndecodable(text).Should().Be(expected);
    }

    // Helpers

    private static string ShowText(string text) => $"BT /F1 12 Tf 72 720 Td ({text}) Tj ET";

    /// <summary>Glyphs 1 to 5 stand for the letters of "Miete".</summary>
    private const string UnicodeMap =
        "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /Sample def /CMapType 2 def\n" +
        "1 begincodespacerange <0000> <FFFF> endcodespacerange\n" +
        "5 beginbfchar <0001> <004D> <0002> <0069> <0003> <0065> <0004> <0074> <0005> <0065> endbfchar\n" +
        "endcmap end end";

    /// <summary>
    /// The objects 3 to 6: a composite font whose strings hold glyph numbers, with or without the
    /// map from those numbers to characters.
    /// </summary>
    private static string[] GlyphFont(string? unicodeMap) =>
    [
        "<< /Type /Font /Subtype /Type0 /BaseFont /Sample /Encoding /Identity-H /DescendantFonts [4 0 R]" +
            (unicodeMap is null ? " >>" : " /ToUnicode 6 0 R >>"),
        "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Sample /DW 500 /FontDescriptor 5 0 R " +
            "/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> >>",
        "<< /Type /FontDescriptor /FontName /Sample /Flags 4 /FontBBox [0 -200 1000 800] /ItalicAngle 0 " +
            "/Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 >>",
        Stream(unicodeMap ?? string.Empty),
    ];

    private static string Stream(string content) =>
        $"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}\nendstream";

    private string WritePdf(string name, params string[] pageStreams) =>
        WritePdf(name, ["<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"], pageStreams);

    /// <summary>
    /// Writes a minimal PDF with one content stream per page and a valid xref table. The font
    /// objects are numbered from 3; the first of them is the font of every page.
    /// </summary>
    private string WritePdf(string name, string[] fontObjects, params string[] pageStreams)
    {
        var bodies = new Dictionary<int, string>
        {
            [1] = "<< /Type /Catalog /Pages 2 0 R >>",
        };

        var nextObject = 3;
        foreach (var fontObject in fontObjects)
        {
            bodies[nextObject++] = fontObject;
        }

        var pageObjects = new List<int>();
        foreach (var stream in pageStreams)
        {
            var pageObject = nextObject++;
            var contentObject = nextObject++;
            pageObjects.Add(pageObject);
            bodies[pageObject] =
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] " +
                $"/Resources << /Font << /F1 3 0 R >> >> /Contents {contentObject} 0 R >>";
            bodies[contentObject] = Stream(stream);
        }

        bodies[2] = $"<< /Type /Pages /Kids [{string.Join(" ", pageObjects.Select(n => $"{n} 0 R"))}] /Count {pageObjects.Count} >>";

        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new int[nextObject];
        for (var number = 1; number < nextObject; number++)
        {
            offsets[number] = Encoding.ASCII.GetByteCount(pdf.ToString());
            pdf.Append($"{number} 0 obj\n{bodies[number]}\nendobj\n");
        }

        var xrefOffset = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append($"xref\n0 {nextObject}\n");
        pdf.Append("0000000000 65535 f \n");
        for (var number = 1; number < nextObject; number++)
        {
            pdf.Append($"{offsets[number]:D10} 00000 n \n");
        }

        pdf.Append($"trailer\n<< /Size {nextObject} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");

        var path = Path.Combine(_tempDirectory, name);
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(pdf.ToString()));
        return path;
    }
}
