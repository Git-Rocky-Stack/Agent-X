using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the two habits that made the pages look unevenly spaced.
/// <para>
/// First, <c>RowSpacing</c> on a Grid is paid around every row, including rows whose content is
/// collapsed. Pages that keep an error bar, a progress plate and an empty state in their own rows
/// therefore opened gaps of 48 to 96 pixels wherever those were hidden. A StackPanel skips
/// collapsed children, so a plain vertical list of sections belongs in one.
/// </para>
/// <para>
/// Second, a column that is not stretched shrinks to its content, and a centered one also starts
/// somewhere else on every page. Every page column fills up to one of three widths and starts at
/// the plate's left margin, so titles and fields stand on one line from page to page.
/// </para>
/// </summary>
public sealed class PageColumnsKeepOneRhythmTests
{
    /// <summary>DESIGN.md Layout: consoles and lists, forms, reading.</summary>
    private static readonly HashSet<string> ColumnWidths = ["1640", "880", "760"];

    [Fact]
    public void SectionsThatCollapse_AreStackedNotGridded()
    {
        var offenders = Scan(element =>
        {
            if (element.Name.LocalName != "Grid" || element.Attribute("RowSpacing") is null) return false;
            if (element.Attribute("ColumnDefinitions") is not null || Property(element, "ColumnDefinitions") is not null) return false;

            var rows = Property(element, "RowDefinitions")?.Elements().ToList();
            return rows is { Count: > 1 } &&
                   rows.All(row => row.Attribute("Height")?.Value == "Auto") &&
                   element.Elements().Any(child => child.Attribute("Visibility") is not null);
        });

        offenders.Should().BeEmpty(
            "RowSpacing is still paid around a collapsed row; use a StackPanel with Spacing. Offenders:\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void PageColumns_StartAtTheLeftAndFillOneOfTheThreeWidths()
    {
        var columns = 0;
        var offenders = Scan(element =>
        {
            if (element.Parent?.Name.LocalName != "ScrollViewer" ||
                !double.TryParse(element.Attribute("MaxWidth")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var cap) ||
                cap <= 700)
            {
                return false;
            }

            columns++;
            var width = element.Attribute("MaxWidth")!.Value;
            return !ColumnWidths.Contains(width) ||
                   element.Attribute("HorizontalAlignment")?.Value != "Left" ||
                   element.Attribute("MinWidth")?.Value.Contains("ContentColumn.Fill", StringComparison.Ordinal) != true ||
                   !element.Attribute("MinWidth")!.Value.Contains($", {width})");
        });

        columns.Should().BeGreaterThan(20, "the scan must find the page columns, otherwise this guard passes forever");
        offenders.Should().BeEmpty(
            "a page column is 1640, 880 or 760 wide, fills to it with ContentColumn.Fill and is aligned Left. Offenders:\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>In a Grid the keys keep their width and the title is cut; the head puts them below it.</summary>
    [Fact]
    public void KeysBesideAPageTitle_StandInAPageHead()
    {
        var heads = 0;
        var offenders = Scan(element =>
        {
            if (element.Name.LocalName == "PageHead") heads++;
            if (element.Attribute("Style")?.Value != "{StaticResource PageTitleStyle}") return false;

            var row = element.Parent?.Name.LocalName == "StackPanel" ? element.Parent.Parent : element.Parent;
            return row?.Name.LocalName == "Grid" &&
                   row.Elements().Any(static beside => beside.Attribute("Grid.Column") is not null &&
                                                       beside.DescendantsAndSelf().Any(static key => key.Name.LocalName is "Button" or "ComboBox"));
        });

        heads.Should().BeGreaterThan(10, "the scan must find the page heads, otherwise this guard passes forever");
        offenders.Should().BeEmpty(
            "a page's keys stand beside its title in a controls:PageHead. Offenders:\n  " + string.Join("\n  ", offenders));
    }

    private static XElement? Property(XElement element, string name) =>
        element.Elements().FirstOrDefault(child => child.Name.LocalName == $"{element.Name.LocalName}.{name}");

    private static List<string> Scan(Func<XElement, bool> isOffender)
    {
        var root = Path.Combine(RepositoryFiles.Source, "AgentX.App");
        return Directory.EnumerateFiles(Path.Combine(root, "Views"), "*.xaml", SearchOption.AllDirectories)
            .SelectMany(file => XDocument.Load(file, LoadOptions.SetLineInfo)
                .Descendants()
                .Where(isOffender)
                .Select(element => $"{Path.GetRelativePath(root, file)}:{((IXmlLineInfo)element).LineNumber}"))
            .ToList();
    }
}
