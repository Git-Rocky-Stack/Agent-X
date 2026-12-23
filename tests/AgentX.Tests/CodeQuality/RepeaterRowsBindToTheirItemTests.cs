using System.Xml.Linq;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// An ItemsRepeater gives a row its DataContext only when the row's template uses no x:Bind. In
/// any other row a plain {Binding} reads the page's DataContext, which is empty, and says nothing
/// about it: "Open Result" and "Save as Document" on an earlier workflow run, and the Dashboard's
/// next-step keys, called their commands without the row they stood in, and nothing happened.
/// </summary>
public sealed class RepeaterRowsBindToTheirItemTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void A_compiled_row_does_not_read_its_item_from_the_data_context()
    {
        var separator = Path.DirectorySeparatorChar;
        var pages = Directory
            .EnumerateFiles(Path.Combine(ReswLocalization.SourceRoot(), "AgentX.App"), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}obj{separator}") && !path.Contains($"{separator}bin{separator}"))
            .ToList();
        pages.Should().NotBeEmpty();

        var rows =
            from page in pages
            from template in XDocument.Load(page).Descendants()
            where template.Name.LocalName == "DataTemplate" && template.Attribute(Xaml + "DataType") is not null
            where template.Parent?.Name.LocalName == "ItemsRepeater.ItemTemplate"
            from attribute in template.Descendants().Attributes()
            where attribute.Value.StartsWith("{Binding", StringComparison.Ordinal) &&
                  !attribute.Value.Contains("ElementName") && !attribute.Value.Contains("RelativeSource")
            select $"{Path.GetFileName(page)}: {attribute.Parent!.Name.LocalName} {attribute}";

        rows.Should().BeEmpty("the row's item is read with x:Bind");
    }
}
