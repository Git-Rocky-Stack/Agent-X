using System.Xml.Linq;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Words inside an empty field are gone once something is typed, so they cannot be its only label.
/// A field has a header or a label on the plate. The exceptions are the places where one field is
/// the whole task: a search or filter over the list below it, and the box a message is written in.
/// </summary>
public sealed class FieldsHaveALabelTests
{
    private static readonly HashSet<string> Fields = ["TextBox", "PasswordBox", "NumberBox"];

    private static readonly HashSet<string> OneFieldTasks = ["{StaticResource SearchInputStyle}", "{StaticResource ChatInputStyle}"];

    private static readonly HashSet<string> SearchesAndFilters =
    [
        "Ana_RecallQueryBox", "Annot_SearchAnnotationsPh", "Chat_SearchConvBox", "Comp_FilterBox",
        "Graph_SearchNodesPh", "PastSelf_FindTopic", "QuickChat_QuestionBox",
    ];

    [Fact]
    public void A_placeholder_is_never_the_only_label()
    {
        var fields = Directory
            .EnumerateFiles(Path.Combine(ReswLocalization.SourceRoot(), "AgentX.App"), "*.xaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(file => XDocument.Load(file, LoadOptions.SetLineInfo).Descendants()
                .Where(element => Fields.Contains(element.Name.LocalName) && element.Attribute("PlaceholderText") is { Value: not "{TemplateBinding PlaceholderText}" })
                .Select(element => (file: Path.GetFileName(file), element)))
            .ToList();

        fields.Should().NotBeEmpty();
        fields.Where(field => !HasALabel(field.element))
            .Select(field => $"{field.file}: {field.element.Attribute("PlaceholderText")!.Value}")
            .Should().BeEmpty();
    }

    private static bool HasALabel(XElement field) =>
        field.Attribute("Header") is not null ||
        field.Attribute("AutomationProperties.LabeledBy") is not null ||
        OneFieldTasks.Contains(field.Attribute("Style")?.Value ?? string.Empty) ||
        SearchesAndFilters.Contains(Uid(field)) ||
        StandsUnderALabel(field) ||
        (field.Parent?.Name.LocalName == "Grid" && StandsUnderALabel(field.Parent));

    private static bool StandsUnderALabel(XElement element) =>
        element.ElementsBeforeSelf().LastOrDefault()?.Name.LocalName == "EngravedLabel";

    private static string Uid(XElement element) =>
        element.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == "Uid")?.Value ?? string.Empty;
}
