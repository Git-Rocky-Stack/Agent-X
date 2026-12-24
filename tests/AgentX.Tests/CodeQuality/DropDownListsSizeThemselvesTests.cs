using System.Xml.Linq;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// A ComboBox gives its open list a height and the width of the field only when the ScrollViewer is
/// the direct child of the template's PopupBorder. With a panel between the two it still opens, two
/// rows tall and as narrow as its texts, and nothing reports it.
/// </summary>
public sealed class DropDownListsSizeThemselvesTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void EveryDropDownTemplate_PutsTheScrollerDirectlyInThePopupBorder()
    {
        var templates = Directory
            .EnumerateFiles(Path.Combine(RepositoryFiles.Root, "src", "AgentX.App"), "*.xaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                           && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(file => XDocument.Load(file).Descendants())
            .Where(element => element.Name.LocalName == "ControlTemplate" && (string?)element.Attribute("TargetType") == "ComboBox")
            .ToList();

        templates.Should().NotBeEmpty("the app draws its own drop-down");
        foreach (var template in templates)
        {
            var border = template.Descendants().Single(element => (string?)element.Attribute(X + "Name") == "PopupBorder");
            border.Elements().Select(child => child.Name.LocalName).Should().Equal("ScrollViewer");
        }
    }
}
