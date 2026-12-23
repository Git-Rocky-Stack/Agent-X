using System.Text.RegularExpressions;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Processors;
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

    [Theory]
    [InlineData("pdf", "pdf")]
    [InlineData(".PDF", "pdf")]
    [InlineData(" Docx ", "docx")]
    public void Resolve_ASingleType_MatchesThatTypeOnly(string filter, string expected)
    {
        DocumentFileTypeFilter.Resolve(filter).Should().Equal(expected);
    }

    [Fact]
    public void VaultTypeKeys_UseTheCategoriesTheFilterUnderstands()
    {
        // The keys carry their filter in Tag, and light up when the filter has that value; the
        // category names must stay in step with the filter or a key silently matches nothing.
        var xaml = File.ReadAllText(Path.Combine(ResolveSourceRoot(), "AgentX.App", "Views", "KnowledgeVaultPage.xaml"));
        var keys = Regex.Matches(xaml, @"<RadioButton\b[^>]*GroupName=""VaultFileType""[^>]*>").Select(match => match.Value).ToList();
        var tags = keys.Select(key => Regex.Match(key, @"\bTag=""(?<tag>[^""]*)""").Groups["tag"].Value).ToList();

        tags.Should().Contain(DocumentFileTypeFilter.Code).And.Contain(DocumentFileTypeFilter.Image);
        keys.Zip(tags).Where(key => key.Second.Length > 0).Should().OnlyContain(
            key => key.First.Contains($"IsLit(ViewModel.FileTypeFilter, '{key.Second}')"),
            "a key lights for the same value it filters by");
    }

    private static string ResolveSourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src");
            if (Directory.Exists(Path.Combine(candidate, "AgentX.App")) &&
                Directory.Exists(Path.Combine(candidate, "AgentX.Core")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the src directory from " + AppContext.BaseDirectory);
    }
}
