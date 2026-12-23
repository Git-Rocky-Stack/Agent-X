using System.Xml;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the button family. Pages had tuned their own buttons until there were eleven heights
/// between 20 and 52 pixels, often three of them in one row. A button now picks a style, 40 pixels
/// tall or 32, and the page leaves its size alone.
/// <para>
/// A button that wraps a whole row (a list entry, a disclosure header) is a hit area rather than a
/// labelled button, so it may set the padding its row needs.
/// </para>
/// </summary>
public sealed class ButtonsShareOneFamilyTests
{
    private static readonly string[] SizeProperties = ["Padding", "MinHeight", "Height", "FontSize", "FontFamily", "FontWeight"];

    [Fact]
    public void LabelledButtons_TakeTheirSizeFromTheStyle()
    {
        var root = Path.Combine(ResolveSourceRoot(), "AgentX.App");
        var buttons = 0;
        var offenders = new[] { "Views", "Controls" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.xaml", SearchOption.AllDirectories))
            .SelectMany(file => XDocument.Load(file, LoadOptions.SetLineInfo)
                .Descendants()
                .Where(element => element.Name.LocalName is "Button" or "ToggleButton")
                .Where(element =>
                {
                    buttons++;
                    return !WrapsARow(element) && SizeProperties.Any(name => element.Attribute(name) is not null);
                })
                .Select(element => $"{Path.GetRelativePath(root, file)}:{((IXmlLineInfo)element).LineNumber}"))
            .ToList();

        buttons.Should().BeGreaterThan(150, "the scan must find the buttons, otherwise this guard passes forever");
        offenders.Should().BeEmpty(
            "a labelled button takes its size from its style (40 or 32 tall). Offenders:\n  " +
            string.Join("\n  ", offenders));
    }

    private static bool WrapsARow(XElement button) =>
        button.Elements().Any(child => child.Name.LocalName is "Grid" or "StackPanel" or "Border");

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
