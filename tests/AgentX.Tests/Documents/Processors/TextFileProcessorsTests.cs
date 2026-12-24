using System.Text;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Processors;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Documents.Processors;

/// <summary>
/// What the processors for text, Markdown and source code files read: the encodings they
/// recognise, and what counts as front matter.
/// </summary>
public sealed class TextFileProcessorsTests : IDisposable
{
    private readonly string _tempDirectory;

    public TextFileProcessorsTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "agentx-textprocessors-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDirectory, recursive: true); } catch (IOException) { }
    }

    public static TheoryData<string> FileNames() => ["notes.txt", "notes.md", "notes.cs"];

    [Theory]
    [MemberData(nameof(FileNames))]
    public async Task ProcessAsync_ReadsAFileInTheCodePageOfWindows(string fileName)
    {
        // Older programs and many exports write one byte per letter. Read as UTF-8, every
        // umlaut and accent became a replacement character and the word was lost to search.
        var ansi = CodePagesEncodingProvider.Instance.GetEncoding(0) ?? CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        byte[] bytes = [0x46, 0xE4, 0x68, 0x72, 0x65]; // Faehre, with an umlaut in Western Europe

        (await ReadAsync(fileName, bytes)).Should().Be(ansi.GetString(bytes)).And.NotContain("\uFFFD");
    }

    [Theory]
    [MemberData(nameof(FileNames))]
    public async Task ProcessAsync_ReadsUnicodeWithAndWithoutAMark(string fileName)
    {
        const string text = "F\u00e4hre \u65e5\u672c";

        foreach (var encoding in new Encoding[]
                 {
                     new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                     new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
                     Encoding.Unicode,
                     Encoding.BigEndianUnicode,
                     Encoding.UTF32,
                 })
        {
            byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];

            (await ReadAsync(fileName, bytes)).Should().Be(text, encoding.WebName);
        }
    }

    [Theory]
    [InlineData("---\ntitle: A\ntags:\n  - one\n- two\n# note\n\nauthor: \"B\"\n---\nThe text.")]
    [InlineData("---\r\ntitle: A\r\ntags:\r\n  - one\r\n\r\n---\r\nThe text.")]
    [InlineData("---  \ntitle: A\n...\nThe text.")]
    public async Task Markdown_LeavesOutFrontMatter(string markdown)
    {
        (await ReadAsync("page.md", Encoding.UTF8.GetBytes(markdown))).Should().Be("The text.");
    }

    [Theory]
    [InlineData("---\nThe first part is prose.\n\n---\nThe second part.", "The first part is prose.")]
    [InlineData("---\nNote: this is prose\nthat goes on here.\n---\nThe second part.", "that goes on here.")]
    [InlineData("---draft---\nThe first part.\n---\nThe second part.", "The first part.")]
    [InlineData("---\nkey: value\n---- not the end\nThe first part.\n---\nThe second part.", "The first part.")]
    public async Task Markdown_KeepsTextBetweenTwoRules(string markdown, string kept)
    {
        // Three dashes are a horizontal rule as well; everything between the first two was
        // dropped from the index.
        (await ReadAsync("page.md", Encoding.UTF8.GetBytes(markdown))).Should().Contain(kept).And.Contain("The second part.");
    }

    [Fact]
    public async Task Markdown_TitleIsTheTextOfTheFirstHeading()
    {
        var path = Path.Combine(_tempDirectory, "page.md");
        await File.WriteAllTextAsync(path, "# The *new* [guide](https://example.com) to `git` & more\n\nText.");

        var document = await new MarkdownProcessor().ProcessAsync(path);

        document.ExtractedTitle.Should().Be("The new guide to git & more");
    }

    private async Task<string> ReadAsync(string fileName, byte[] bytes)
    {
        var path = Path.Combine(_tempDirectory, fileName);
        await File.WriteAllBytesAsync(path, bytes);

        IDocumentProcessor[] processors = [new TextProcessor(), new MarkdownProcessor(), new CodeFileProcessor()];
        return (await processors.First(p => p.CanProcess(path)).ProcessAsync(path)).ExtractedText;
    }
}
