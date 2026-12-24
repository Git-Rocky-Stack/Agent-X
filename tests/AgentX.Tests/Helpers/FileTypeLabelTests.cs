using AgentX.Core.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

[Collection(nameof(FormatHelperLocalizedTextCollection))]
public sealed class FileTypeLabelTests
{
    [Theory]
    [InlineData("pdf", "PDF")]
    [InlineData(".md", "MD")]
    [InlineData("CalendarEvent", "Calendar event")]
    [InlineData("emailmessage", "Email")]
    [InlineData("WorkflowResult", "Workflow result")]
    [InlineData("swift", "SWIFT")]
    [InlineData("Document", "Document")]
    [InlineData("FieldNote", "Field note")]
    [InlineData(null, "")]
    public void A_type_reads_as_its_extension_or_as_what_the_document_is(string? stored, string label) =>
        FileTypeHelper.GetLabel(stored).Should().Be(label);
}
