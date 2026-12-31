using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// A document, annotation, collection or conversation that is removed without a record stays on the
/// person's other computers and can come back from them. Every file that removes one has to stage
/// the record too.
/// </summary>
public sealed class EveryDeletionIsRecordedTests
{
    [Theory]
    [InlineData("Documents", "StageDocumentAsync")]
    [InlineData("Annotations", "StageAnnotationsAsync")]
    [InlineData("Collections", "StageCollectionAsync")]
    [InlineData("Conversations", "StageConversationAsync")]
    public void AFileThatRemovesASyncedItem_StagesItsRecord(string set, string stage)
    {
        var removal = new Regex($@"\b_?db\.{set}\.Remove(Range)?\(", RegexOptions.IgnoreCase);
        var removing = Directory
            .EnumerateFiles(Path.Combine(RepositoryFiles.Source, "AgentX.Core"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path)))
            .Where(file => removal.IsMatch(file.Text))
            .ToList();

        removing.Should().NotBeEmpty("the test has to find the code it guards");
        removing.Where(file => !file.Text.Contains($"DeletionLog.{stage}(", StringComparison.Ordinal))
            .Select(file => file.Name)
            .Should().BeEmpty();
    }
}
