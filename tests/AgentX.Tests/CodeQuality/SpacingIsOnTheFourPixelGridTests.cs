using System.Globalization;
using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the base-4 spacing grid in DESIGN.md.
/// <para>
/// The 2026-09 audit found 767 XAML
/// attributes and 15 code-behind literals carrying a 6, 10 or 14, not by design but
/// by drift, one literal at a time. scripts/normalize-spacing.py snapped them; this
/// keeps them there.
/// </para>
/// <para>
/// The rule: a Margin, Padding, Spacing, RowSpacing or ColumnSpacing component of 5 or
/// more must be a multiple of 4, whether an element, a style, a resource or code sets it.
/// Components 0 to 4 are optical fine adjustments (hairline offsets, 1px bevels, 2px
/// stacks between a label and its value) and negatives are overlaps; both are left to
/// the designer.
/// </para>
/// <para>
/// The files that draw the hardware itself are exempt: a pad's cap sits 3 from the lip of its
/// well and a screw 6 from the edge of its plate because the artwork is cut that way. Pages
/// place finished parts and have no such reason.
/// </para>
/// <para>
/// Components are split on commas and on whitespace, because XAML accepts both forms:
/// <c>Margin="4,6,4,6"</c> and <c>Margin="4 6 4 6"</c> mean the same thing. Splitting on
/// commas alone made the second form parse as a single unreadable component, which was
/// then skipped, so a space-separated off-grid thickness passed this guard.
/// </para>
/// </summary>
public sealed class SpacingIsOnTheFourPixelGridTests
{
    private const double MinimumGoverned = 5;

    /// <summary>Where the parts are drawn, as opposed to placed.</summary>
    private static readonly string[] HardwareDrawings =
    [
        Path.Combine("Styles", "Hardware.xaml"),
        Path.Combine("Styles", "Controls.xaml"),
        Path.Combine("Styles", "Navigation.xaml"),
        Path.Combine("Themes", "Generic.xaml"),
        "MainWindow.xaml",
        "MainWindow.Rail.cs",
    ];

    /// <summary>The gap between two plates, the one exception DESIGN.md makes.</summary>
    private static readonly string[] PlateGaps = ["ChassisEdge", "PlateGap"];

    private static readonly Regex XamlSpacingAttribute = new(
        @"\b(?<attr>Margin|Padding|Spacing|RowSpacing|ColumnSpacing)=""(?<value>-?[0-9][0-9,\-\s\.]*)""",
        RegexOptions.Compiled);

    /// <summary>
    /// The same properties set from a Style. The attribute scan above never saw these, so
    /// eighteen off-grid setters in the shared styles (6, 10, 14 and 18) reached every
    /// button, badge, chip and input while this guard reported a clean grid.
    /// </summary>
    private static readonly Regex XamlSpacingSetter = new(
        @"<Setter\s+(?:Property|Target)=""(?:\w+\.)?(?<attr>Margin|Padding|Spacing|RowSpacing|ColumnSpacing)""\s+Value=""(?<value>-?[0-9][0-9,\-\s\.]*)""",
        RegexOptions.Compiled);

    /// <summary>A thickness or a gap that pages take from a resource.</summary>
    private static readonly Regex XamlSpacingResource = new(
        @"<(?:Thickness\s+x:Key=""(?<key>\w+)""|x:Double\s+x:Key=""(?<key>\w*(?:Gap|Spacing|Margin|Padding))"")\s*>(?<value>[^<]+)<",
        RegexOptions.Compiled);

    private static readonly Regex CodeSpacing = new(
        @"new Thickness\((?<value>[^)]*)\)|\b(?:Row|Column)?Spacing\s*=\s*(?<value>[0-9.]+)",
        RegexOptions.Compiled);

    [Fact]
    public void EverySpacingComponentOfFiveOrMore_IsAMultipleOfFour()
    {
        var sourceRoot = RepositoryFiles.Source;
        var appRoot = Path.Combine(sourceRoot, "AgentX.App");
        var offenders = new List<string>();
        var scanned = 0;

        foreach (var path in EnumerateSourceFiles(appRoot))
        {
            if (HardwareDrawings.Contains(Path.GetRelativePath(appRoot, path)))
            {
                continue;
            }

            var lines = File.ReadAllLines(path);
            var isXaml = path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
            scanned++;

            for (var i = 0; i < lines.Length; i++)
            {
                if (IsOffGrid(lines[i], isXaml))
                {
                    offenders.Add($"{Path.GetRelativePath(sourceRoot, path)}:{i + 1} -> {lines[i].Trim()}");
                }
            }
        }

        scanned.Should().BeGreaterThan(50,
            "the scan must actually reach the app sources, otherwise this guard silently passes forever");

        offenders.Should().BeEmpty(
            "DESIGN.md puts every spacing stop on the 4px grid; a 6, 10 or 14 sits between " +
            "stops and is drift, not cadence. Run scripts/normalize-spacing.py --apply, or " +
            "pick a stop. Offenders:\n  " + string.Join("\n  ", offenders));
    }

    [Theory]
    [InlineData("<Border Margin=\"4 6 4 6\" />", true)]
    [InlineData("<Setter Property=\"Padding\" Value=\"12,6\" />", true)]
    [InlineData("<Setter Target=\"Root.Margin\" Value=\"0,10,0,0\" />", true)]
    [InlineData("<Thickness x:Key=\"CardPadding\">12,6,12,6</Thickness>", true)]
    [InlineData("<x:Double x:Key=\"SectionGap\">18</x:Double>", true)]
    [InlineData("Margin = new Thickness(0, 6, 0, 0),", false)]
    [InlineData("var panel = new StackPanel { Spacing = 10 };", false)]
    [InlineData("grid.RowSpacing = 6;", false)]
    public void TheScan_RecognizesEverySpelling(string line, bool isXaml) => IsOffGrid(line, isXaml).Should().BeTrue();

    [Theory]
    [InlineData("<Border Margin=\"0,3,0,-6\" Padding=\"12,8\" />", true)]
    [InlineData("<Thickness x:Key=\"ChassisEdge\">6,0,6,6</Thickness>", true)]
    [InlineData("<x:Double x:Key=\"RailWidth\">250</x:Double>", true)]
    [InlineData("var panel = new StackPanel { Spacing = 12, Width = 250 };", false)]
    public void TheScan_LeavesTheGridAlone(string line, bool isXaml) => IsOffGrid(line, isXaml).Should().BeFalse();

    private static bool IsOffGrid(string line, bool isXaml) => isXaml
        ? XamlSpacingAttribute.Matches(line)
            .Concat(XamlSpacingSetter.Matches(line))
            .Concat(XamlSpacingResource.Matches(line).Where(match => !PlateGaps.Contains(match.Groups["key"].Value)))
            .Any(match => OffGrid(match.Groups["value"].Value))
        : CodeSpacing.Matches(line).Any(match => OffGrid(match.Groups["value"].Value));

    private static readonly char[] ComponentSeparators = [',', ' ', '	'];

    private static bool OffGrid(string raw)
    {
        foreach (var part in raw.Split(ComponentSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                continue;
            }

            if (value >= MinimumGoverned && Math.Abs(value % 4) > double.Epsilon)
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumerateSourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path =>
                (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) &&
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
}
