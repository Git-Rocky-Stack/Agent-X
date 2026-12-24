using System.Text.RegularExpressions;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Processors;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Documents;

public sealed class DocumentFileTypeFilterTests
{
    [Fact]
    public void Resolve_Code_IsEveryExtensionTheCodeProcessorReads()
    {
        var expected = new CodeFileProcessor().SupportedExtensions.Select(e => e.TrimStart('.').ToLowerInvariant());

        DocumentFileTypeFilter.Resolve(DocumentFileTypeFilter.Code).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Resolve_Image_IsEveryExtensionTheImageProcessorReads()
    {
        var expected = new ImageProcessor().SupportedExtensions.Select(e => e.TrimStart('.').ToLowerInvariant());

        DocumentFileTypeFilter.Resolve(DocumentFileTypeFilter.Image).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Resolve_Word_IsEveryExtensionTheWordProcessorReads()
    {
        var expected = new DocxProcessor().SupportedExtensions.Select(e => e.TrimStart('.').ToLowerInvariant());

        DocumentFileTypeFilter.Resolve(DocumentFileTypeFilter.Word).Should().BeEquivalentTo(expected);
    }

    [Theory]
    [InlineData("pdf", "pdf")]
    [InlineData(".PDF", "pdf")]
    [InlineData(" Docx ", "docx")]
    public void Resolve_ASingleType_MatchesThatTypeOnly(string filter, string expected)
    {
        DocumentFileTypeFilter.Resolve(filter).Should().Equal(expected);
    }

    [Theory]
    [InlineData(DocumentFileTypeFilter.Word, "docx")]
    [InlineData(DocumentFileTypeFilter.Text, "txt")]
    [InlineData(DocumentFileTypeFilter.Text, "md")]
    [InlineData(DocumentFileTypeFilter.Text, "mdx")]
    [InlineData(DocumentFileTypeFilter.Audio, "mp3")]
    public void Resolve_AFamily_HoldsItsTypes(string filter, string expected)
    {
        DocumentFileTypeFilter.Resolve(filter).Should().Contain(expected);
    }

    [Fact]
    public void FileTypeKeys_StandForEveryKindTheFilterUnderstands()
    {
        // The keys carry their filter in Tag, and light up when the filter has that value; the
        // names must stay in step with the filter or a key silently matches nothing.
        var xaml = File.ReadAllText(Path.Combine(RepositoryFiles.Source, "AgentX.App", "Controls", "FileTypeKeys.xaml"));
        var keys = Regex.Matches(xaml, @"<RadioButton\b[^>]*>").Select(match => match.Value).ToList();
        var tags = keys.Select(key => Regex.Match(key, @"\bTag=""(?<tag>[^""]*)""").Groups["tag"].Value).ToList();

        tags.Should().Equal(
            "", "pdf", DocumentFileTypeFilter.Word, DocumentFileTypeFilter.Text, DocumentFileTypeFilter.Code,
            DocumentFileTypeFilter.Image, DocumentFileTypeFilter.Audio, "web", "CalendarEvent", "EmailMessage");
        keys.Zip(tags).Where(key => key.Second.Length > 0).Should().OnlyContain(
            key => key.First.Contains($"IsLit(Filter, '{key.Second}')"),
            "a key lights for the same value it filters by");
    }
}
