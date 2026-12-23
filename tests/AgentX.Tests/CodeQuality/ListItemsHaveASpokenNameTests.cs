using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the rows of lists and drop-downs against being read out as a class name.
/// <para>
/// WinUI names a list row after its data item's <c>ToString()</c>, whatever the template draws.
/// An item type without an override reaches a screen reader as
/// "AgentX.App.ViewModels.ConversationListItem", the same words for every row.
/// </para>
/// </summary>
public sealed class ListItemsHaveASpokenNameTests
{
    private static readonly string[] ListControls = { "ListView", "GridView", "ComboBox", "ListBox" };

    [Fact]
    public void Every_item_type_with_a_row_template_says_its_own_name()
    {
        var sources = Directory
            .EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Select(File.ReadAllText)
            .ToList();

        var offenders = new List<string>();
        var checkedTypes = 0;

        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "AgentX.App"), "*.xaml", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            foreach (var type in ItemTypes(XDocument.Load(file)))
            {
                checkedTypes++;
                if (!sources.Any(source => DeclaresWithToString(source, type)))
                {
                    offenders.Add($"{Path.GetFileName(file)}: {type}");
                }
            }
        }

        checkedTypes.Should().BeGreaterThan(5, "the scan must find the app's lists");
        offenders.Should().BeEmpty("a list row is announced by its item's ToString()");
    }

    [Fact]
    public void No_drop_down_names_its_rows_through_DisplayMemberPath()
    {
        // The path is shown but not spoken: an item without a ToString() of its own is then
        // announced by its class name, and nothing on screen gives that away.
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "AgentX.App"), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path) && File.ReadAllText(path).Contains("DisplayMemberPath=", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Should().BeEmpty("a row shows and says its item's ToString()");
    }

    private static IEnumerable<string> ItemTypes(XDocument page)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var keyed = page.Descendants()
            .Where(e => e.Name.LocalName == "DataTemplate" && e.Attribute(x + "Key") is not null)
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e.Attribute(x + "DataType")?.Value);

        foreach (var list in page.Descendants().Where(e => ListControls.Contains(e.Name.LocalName)))
        {
            var inline = list.Elements()
                .Where(e => e.Name.LocalName == list.Name.LocalName + ".ItemTemplate")
                .Elements()
                .Select(e => e.Attribute(x + "DataType")?.Value)
                .FirstOrDefault();
            var reference = Regex.Match(list.Attribute("ItemTemplate")?.Value ?? string.Empty, @"StaticResource (\w+)");
            var type = inline ?? (reference.Success ? keyed.GetValueOrDefault(reference.Groups[1].Value) : null);

            if (type is not null && !type.StartsWith("x:", StringComparison.Ordinal))
            {
                yield return type[(type.IndexOf(':') + 1)..];
            }
        }
    }

    private static bool DeclaresWithToString(string source, string type)
    {
        var declaration = Regex.Match(source, $@"(?m)^public [\w ]*(?:class|record) {Regex.Escape(type)}\b");
        if (!declaration.Success)
        {
            return false;
        }

        var end = Regex.Match(source[declaration.Index..], @"(?m)^\}");
        var body = end.Success ? source.Substring(declaration.Index, end.Index) : source[declaration.Index..];
        return body.Contains("override string ToString()", StringComparison.Ordinal);
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AgentX.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("AgentX.sln not found above the test output.");
    }
}
