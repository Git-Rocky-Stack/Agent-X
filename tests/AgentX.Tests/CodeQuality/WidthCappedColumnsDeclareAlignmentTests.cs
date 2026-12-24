using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// A content column that caps its width must say where it sits.
/// <para>
/// A column with a MaxWidth and no alignment is stretched, and a stretched element that may not
/// fill its space is put in the middle of it. Sixteen columns on twelve pages stood like that, up
/// to 540 pixels away from where the page's title was, one running off the window. Every column
/// that did declare an alignment was placed correctly.
/// </para>
/// <para>
/// The rule: a Grid, StackPanel or Border with a MaxWidth of 600 or more (a page-level
/// content column, not a chat bubble) declares HorizontalAlignment. DESIGN.md starts every
/// column at the plate's left margin; the guard only insists the choice is written down.
/// </para>
/// <para>
/// The scan covers every XAML file under AgentX.App. It used to read Views at the top
/// level only, which left Views/Dialogs, Controls and MainWindow.xaml unguarded: a
/// 900px column with no alignment could be added to a dialog and this guard would pass.
/// Styles and Themes hold no MaxWidth at all today, so including them costs nothing and
/// means no new folder arrives outside the scan.
/// </para>
/// </summary>
public sealed class WidthCappedColumnsDeclareAlignmentTests
{
    private const int PageColumnMinimumWidth = 600;

    private static readonly Regex WidthCappedElement = new(
        @"<(?<el>Grid|StackPanel|Border)\b(?<a>[^>]*?)MaxWidth=""(?<w>\d{3,4})""(?<b>[^>]*)>",
        RegexOptions.Compiled | RegexOptions.Singleline);

    [Fact]
    public void EveryWidthCappedContentColumn_DeclaresItsHorizontalAlignment()
    {
        var sourceRoot = RepositoryFiles.Source;
        var appRoot = Path.Combine(sourceRoot, "AgentX.App");
        var offenders = new List<string>();
        var files = 0;
        var scanned = 0;

        foreach (var path in EnumerateXamlFiles(appRoot))
        {
            files++;
            var text = File.ReadAllText(path);
            foreach (Match match in WidthCappedElement.Matches(text))
            {
                if (int.Parse(match.Groups["w"].Value) < PageColumnMinimumWidth) continue;
                scanned++;

                var attributes = match.Groups["a"].Value + match.Groups["b"].Value;
                if (!attributes.Contains("HorizontalAlignment=\"", StringComparison.Ordinal))
                {
                    var line = text[..match.Index].Count(c => c == '\n') + 1;
                    offenders.Add($"{Path.GetRelativePath(sourceRoot, path)}:{line} <{match.Groups["el"].Value} MaxWidth=\"{match.Groups["w"].Value}\">");
                }
            }
        }

        files.Should().BeGreaterThan(40,
            "the scan must reach the app's XAML, otherwise this guard passes forever");
        scanned.Should().BeGreaterThan(20,
            "the scan must find the page columns, otherwise this guard passes forever");

        offenders.Should().BeEmpty(
            "a width-capped content column with no declared alignment stands in the middle of what " +
            "is left instead of at the plate's margin. Declare HorizontalAlignment (Left for a " +
            "content column). Offenders:\n  " + string.Join("\n  ", offenders));
    }

    private static IEnumerable<string> EnumerateXamlFiles(string root) =>
        Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(path =>
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
}
