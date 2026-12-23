using System.Xml;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the meaning of the armed red. DESIGN.md gives it to three things: work in progress, the
/// current selection, and a command with consequences. File types, categories, counts, headings and
/// "100% Private" chips had all taken it too, so a page with nothing going on showed a dozen red
/// marks and the one that mattered did not stand out.
/// <para>
/// Words are therefore never red in a page, except inside the tinted panel that marks a selection.
/// Spinners, meters, buttons and selected tabs get their red elsewhere and are not text.
/// </para>
/// </summary>
public sealed class RedMeansLiveTests
{
    private static readonly string[] ArmedBrushes = ["TextAccentBrush", "AccentPrimaryBrush"];

    [Fact]
    public void OrdinaryWords_AreNeverRed()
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
                    return Uses(element, "Foreground", ArmedBrushes) && !IsInsideSelection(element);
                })
                .Select(element => $"{Path.GetRelativePath(root, file)}:{((IXmlLineInfo)element).LineNumber}"))
            .ToList();

        texts.Should().BeGreaterThan(1000, "the scan must read the pages, otherwise this guard passes forever");
        offenders.Should().BeEmpty(
            "red is reserved for live work, the selection and consequential commands. Offenders:\n  " +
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
