using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Documents;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services;

public sealed class DocumentImportTextTests
{
    [Theory]
    [InlineData(DocumentImportProblem.FileMissing, "a.pdf: The file is no longer there.")]
    [InlineData(DocumentImportProblem.UnsupportedType, "a.pdf: Agent-X cannot read this type of file.")]
    [InlineData(DocumentImportProblem.Unreadable,
        "a.pdf: The file could not be opened. Check that no other program has it open and that you may read it.")]
    [InlineData(DocumentImportProblem.Other, "a.pdf: It was not imported; the log has the reason.")]
    public void Problem_NamesTheFileAndWhatToDo(DocumentImportProblem problem, string expected) =>
        DocumentImportText.Problem(ReswLocalization.For(), new DocumentImportFailure(Path.Combine("docs", "a.pdf"), problem))
            .Should().Be(expected);

    [Fact]
    public void Describe_OneFileThatDidNotArrive_IsNotCounted() =>
        Describe("a.pdf: gone").Should().Be(Outcome.Failed("a.pdf: gone"));

    [Fact]
    public void Describe_NamesFiveFilesAndLeavesTheRestToTheLog() =>
        Describe("1", "2", "3", "4", "5", "6").Should().Be(
            Outcome.Failed("Not imported\n1\n2\n3\n4\n5\nThe log names the others."));

    [Fact]
    public void WithProblem_AddsToWhatWasSaid()
    {
        DocumentImportText.WithProblem(null, "p").Should().Be(Outcome.Failed("p"));
        DocumentImportText.WithProblem(Outcome.Failed("f"), "p").Should().Be(Outcome.Failed("f\np"));
        DocumentImportText.WithProblem(Outcome.Done("d"), "p").Should().Be(Outcome.Partly("d", "p"));
        DocumentImportText.WithProblem(Outcome.Partly("d", "x"), "p").Should().Be(Outcome.Partly("d", "x\np"));
    }

    private static Outcome Describe(params string[] problems) =>
        DocumentImportText.Describe(ReswLocalization.For(), null, null, 0, "Not imported", problems);
}
