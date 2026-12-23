using System.Globalization;
using System.Xml;
using System.Xml.Linq;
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
/// Second, a centered column shrinks to its content. A page with little on it was half the width
/// of the page next to it. Every page column fills up to one of three widths instead.
/// </para>
/// </summary>
public sealed class PageColumnsKeepOneRhythmTests
{
    /// <summary>DESIGN.md Layout: consoles and lists, forms, reading.</summary>
    private static readonly HashSet<string> ColumnWidths = ["1200", "880", "760"];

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
    public void PageColumns_FillOneOfTheThreeWidths()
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
                   element.Attribute("MinWidth")?.Value.Contains($"ContentColumn.Fill(") != true ||
                   !element.Attribute("MinWidth")!.Value.Contains($", {width})");
        });

        columns.Should().BeGreaterThan(20, "the scan must find the page columns, otherwise this guard passes forever");
        offenders.Should().BeEmpty(
            "a page column is 1200, 880 or 760 wide and fills to it with ContentColumn.Fill. Offenders:\n  " +
            string.Join("\n  ", offenders));
    }

    private static XElement? Property(XElement element, string name) =>
        element.Elements().FirstOrDefault(child => child.Name.LocalName == $"{element.Name.LocalName}.{name}");

    private static List<string> Scan(Func<XElement, bool> isOffender)
    {
        var root = Path.Combine(ResolveSourceRoot(), "AgentX.App");
        return Directory.EnumerateFiles(Path.Combine(root, "Views"), "*.xaml", SearchOption.AllDirectories)
            .SelectMany(file => XDocument.Load(file, LoadOptions.SetLineInfo)
                .Descendants()
                .Where(isOffender)
                .Select(element => $"{Path.GetRelativePath(root, file)}:{((IXmlLineInfo)element).LineNumber}"))
            .ToList();
    }

    private static string ResolveSourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src");
            if (Directory.Exists(Path.Combine(candidate, "AgentX.App")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the src directory from " + AppContext.BaseDirectory);
    }
}
