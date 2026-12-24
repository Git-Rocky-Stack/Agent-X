using AgentX.Core.Documents;
using AgentX.Core.Documents.Processors;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Documents.Processors;

/// <summary>
/// Tests for <see cref="DocxProcessor"/>: the formats it claims, the text it reads and how
/// unreadable files are reported.
/// </summary>
public sealed class DocxProcessorTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly DocxProcessor _processor = new();

    public DocxProcessorTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "agentx-docxprocessor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDirectory, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void SupportedExtensions_DoNotIncludeTheLegacyBinaryWordFormat()
    {
        // The OpenXml SDK cannot open legacy binary Word files; claiming them produced imports
        // that failed only after the user had picked the file.
        _processor.SupportedExtensions.Should().BeEquivalentTo(new[] { ".docx" });
        _processor.CanProcess("report.doc").Should().BeFalse();
    }

    [Fact]
    public async Task ProcessAsync_CorruptFile_ThrowsAnExtractionFailure()
    {
        var path = Path.Combine(_tempDirectory, "broken.docx");
        await File.WriteAllTextAsync(path, "not a zip package");

        var act = () => _processor.ProcessAsync(path);

        (await act.Should().ThrowAsync<DocumentExtractionException>())
            .Which.Message.Should().Contain("broken.docx");
    }

    [Fact]
    public async Task ProcessAsync_LeavesOutTextDeletedWithTrackChanges()
    {
        // Word shows neither once the changes are accepted; a price somebody struck out must
        // not come back as an answer.
        var text = await ReadAsync("""
            <w:p>
              <w:r><w:t xml:space="preserve">The price is </w:t></w:r>
              <w:del w:id="1" w:author="A"><w:r><w:delText>900</w:delText></w:r></w:del>
              <w:ins w:id="2" w:author="A"><w:r><w:t>750</w:t></w:r></w:ins>
              <w:moveFrom w:id="3" w:author="A"><w:r><w:t> (moved away)</w:t></w:r></w:moveFrom>
              <w:r><w:t> euros.</w:t></w:r>
            </w:p>
            """);

        text.Should().Be("The price is 750 euros.");
    }

    [Fact]
    public async Task ProcessAsync_ReadsTheResultOfAFieldAndNotItsCode()
    {
        var text = await ReadAsync("""
            <w:p>
              <w:r><w:t xml:space="preserve">See </w:t></w:r>
              <w:r><w:fldChar w:fldCharType="begin"/></w:r>
              <w:r><w:instrText xml:space="preserve"> HYPERLINK "https://example.com" \h </w:instrText></w:r>
              <w:r><w:fldChar w:fldCharType="separate"/></w:r>
              <w:r><w:t>the manual</w:t></w:r>
              <w:r><w:fldChar w:fldCharType="end"/></w:r>
            </w:p>
            """);

        text.Should().Be("See the manual");
    }

    [Fact]
    public async Task ProcessAsync_KeepsWordsApartThatATabOrLineBreakSeparates()
    {
        var text = await ReadAsync("""
            <w:p>
              <w:r><w:t>Name</w:t><w:tab/><w:t>Total</w:t><w:br/><w:t>Miller</w:t><w:cr/><w:t>co</w:t><w:noBreakHyphen/><w:t>op</w:t></w:r>
            </w:p>
            """);

        text.Should().Be("Name\tTotal\nMiller\nco-op");
    }

    [Fact]
    public async Task ProcessAsync_ReadsATextBoxOnce()
    {
        // Word stores a text box twice, for newer and older versions, inside a paragraph of the
        // body, next to numbers that place it on the page.
        var text = await ReadAsync("""
            <w:p>
              <w:r><w:t xml:space="preserve">Before the box. </w:t></w:r>
              <w:r>
                <mc:AlternateContent>
                  <mc:Choice Requires="wps">
                    <w:drawing>
                      <wp:anchor>
                        <wp:positionH relativeFrom="column"><wp:posOffset>1234567</wp:posOffset></wp:positionH>
                        <a:graphic><a:graphicData uri="http://schemas.microsoft.com/office/word/2010/wordprocessingShape">
                          <wps:wsp><wps:txbx><w:txbxContent><w:p><w:r><w:t>Inside the box.</w:t></w:r></w:p></w:txbxContent></wps:txbx></wps:wsp>
                        </a:graphicData></a:graphic>
                      </wp:anchor>
                    </w:drawing>
                  </mc:Choice>
                  <mc:Fallback>
                    <w:pict><v:shape><v:textbox><w:txbxContent><w:p><w:r><w:t>Inside the box.</w:t></w:r></w:p></w:txbxContent></v:textbox></v:shape></w:pict>
                  </mc:Fallback>
                </mc:AlternateContent>
              </w:r>
              <w:r><w:t>After the box.</w:t></w:r>
            </w:p>
            """);

        text.ReplaceLineEndings("\n").Should().Be("Before the box. After the box.\nInside the box.");
    }

    /// <summary>The text the processor reads from a document with this body.</summary>
    private async Task<string> ReadAsync(string bodyXml)
    {
        var path = Path.Combine(_tempDirectory, "document.docx");
        using (var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document))
        {
            var part = package.AddMainDocumentPart();
            part.Document = new Document($"""
                <w:document
                    xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                    xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                    xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
                    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                    xmlns:wps="http://schemas.microsoft.com/office/word/2010/wordprocessingShape"
                    xmlns:v="urn:schemas-microsoft-com:vml">
                  <w:body>{bodyXml}</w:body>
                </w:document>
                """);
        }

        return (await _processor.ProcessAsync(path)).ExtractedText;
    }
}
