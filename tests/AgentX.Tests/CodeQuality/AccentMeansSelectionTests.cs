using System.Xml;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the meaning of the accent. DESIGN.md gives the blue to two things: the lit pad and the
/// current selection. File types, categories, counts, headings and privacy chips had all taken the
/// accent once, so a page with nothing going on showed a dozen accented marks and the one that
/// mattered did not stand out.
/// <para>
/// Words printed on a plate therefore never take the accent, except inside the tinted panel that
/// marks a selection. Pads, slits and meters are lit by their own templates and are not text.
/// </para>
/// </summary>
public sealed class AccentMeansSelectionTests
{
    private static readonly string[] AccentBrushes = ["TextAccentBrush", "AccentPrimaryBrush"];

    [Fact]
    public void OrdinaryWords_NeverTakeTheAccent()
    {
        var root = Path.Combine(ResolveSourceRoot(), "AgentX.App");
        var texts = 0;
        var offenders = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(root, file).StartsWith("obj", StringComparison.Ordinal) &&
                           !Path.GetRelativePath(root, file).StartsWith("bin", StringComparison.Ordinal))
            .SelectMany(file => XDocument.Load(file, LoadOptions.SetLineInfo)
                .Descendants()
                .Where(element => element.Name.LocalName is "TextBlock" or "Run" or "RichTextBlock")
                .Where(element =>
                {
                    texts++;
                    return Uses(element, "Foreground", AccentBrushes) && !IsInsideSelection(element);
                })
                .Select(element => $"{Path.GetRelativePath(root, file)}:{((IXmlLineInfo)element).LineNumber}"))
            .ToList();

        texts.Should().BeGreaterThan(1000, "the scan must read the pages, otherwise this guard passes forever");
        offenders.Should().BeEmpty(
            "the accent is reserved for the lit pad and the selection. Offenders:\n  " +
            string.Join("\n  ", offenders));
    }

    private static bool IsInsideSelection(XElement element) =>
        element.Ancestors().Any(ancestor => Uses(ancestor, "Background", "AccentSubtleBrush"));

    private static bool Uses(XElement element, string property, params string[] brushes) =>
        element.Attribute(property)?.Value is { } value &&
        brushes.Any(brush => value.EndsWith($" {brush}}}", StringComparison.Ordinal));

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
