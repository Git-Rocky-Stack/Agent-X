using System.Globalization;
using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the anti-slop hue rules in DESIGN.md: no purple-violet, no indigo
/// <c>#6366F1</c>, no lavender "AI uniform".
/// <para>
/// The rule exists because the local-AI category converges on exactly that palette,
/// and Agent-X differentiates by refusing it. Enforcement matters because the
/// violations do not arrive in the token file, where anyone would notice them. They
/// arrive one literal at a time in code-behind and view models: a One Dark syntax
/// theme whose keyword color was <c>#C678DD</c>, a Tailwind swatch set, a Material
/// score ramp. Each looked local and reasonable, and together they meant the app
/// shipped four palettes.
/// </para>
/// <para>
/// The check is hue-based rather than a list of known-bad hex values, because the
/// next violation will be a hex nobody has written down yet.
/// </para>
/// </summary>
public sealed class NoBannedPaletteHuesTests
{
    /// <summary>
    /// Indigo, violet, purple and lavender. The indigo named above stands at 239 degrees and its
    /// lighter tints from 234; the bluest colour of the palette is at 213.
    /// </summary>
    private const double BannedHueStart = 230.0;
    private const double BannedHueEnd = 330.0;

    /// <summary>
    /// Below this saturation a color reads as a neutral grey and carries no hue
    /// identity, so the carbon and silver ramps do not trip the check.
    /// </summary>
    private const double MinimumSaturation = 0.15;

    /// <summary>
    /// Annotation ink is user content, not chassis chrome. The five color names are a
    /// persisted contract (<c>AnnotationEntity.Color</c>, defaulted in the migration
    /// baseline), so an annotation the user saved as "purple" has to render purple.
    /// DESIGN.md governs the instrument palette, which is a different thing from a
    /// highlighter the operator chose. The exemption covers the one file that holds
    /// the ink table and nothing else; <see cref="TheInkFile_HoldsOnlyTheSixPersistedInks"/>
    /// keeps it that narrow. (It used to exempt the whole AnnotationsPage code-behind,
    /// which would have let any chassis colour added there go unguarded.)
    /// </summary>
    private static readonly HashSet<string> ContentColorFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "AnnotationInk.cs",
    };

    [Fact]
    public void TheInkFile_HoldsOnlyTheSixPersistedInks()
    {
        var sourceRoot = RepositoryFiles.Source;
        var inkFile = Path.Combine(sourceRoot, "AgentX.App", "Helpers", "AnnotationInk.cs");
        File.Exists(inkFile).Should().BeTrue("the exempt ink file must exist at the path the exemption names");

        var literals = ColorLiterals(File.ReadAllLines(inkFile)).ToList();

        literals.Should().HaveCount(6,
            "five persisted inks plus the grey fallback are the whole contract; any other " +
            "colour literal in the exempt file is chassis colour hiding from the guard. Found:\n  " +
            string.Join("\n  ", literals.Select(l => $"line {l.LineNumber}: {l.Literal}")));
    }

    /// <summary>Eight, six, four or three digits. The short forms count only in quotes: "#123" is also a number.</summary>
    private static readonly Regex HexColor = new(
        @"#(?<value>[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6})\b|""#(?<value>[0-9A-Fa-f]{3,4})""",
        RegexOptions.Compiled);

    /// <summary>The alpha may be anything, a variable as well; the other three are the color.</summary>
    private static readonly Regex ArgbColor = new(
        @"FromArgb\(\s*(?<a>[^,()]+?)\s*,\s*(?<r>0x[0-9A-Fa-f]+|\d+)\s*,\s*(?<g>0x[0-9A-Fa-f]+|\d+)\s*,\s*(?<b>0x[0-9A-Fa-f]+|\d+)\s*\)",
        RegexOptions.Compiled);

    /// <summary>A color by its name, in code or as the value of an attribute.</summary>
    private static readonly Regex NamedColor = new(
        @"\bColors\.(?<name>[A-Z]\w+)|(?:Color|Brush|Foreground|Background|Fill|Stroke|Value)=""(?<name>[A-Z][A-Za-z]+)""",
        RegexOptions.Compiled);

    [Fact]
    public void NoSourceFile_DeclaresAPurpleVioletOrIndigoColor()
    {
        var sourceRoot = RepositoryFiles.Source;
        var appRoot = Path.Combine(sourceRoot, "AgentX.App");

        var offenders = new List<string>();
        var scanned = 0;

        foreach (var path in EnumerateSourceFiles(appRoot))
        {
            if (ContentColorFiles.Contains(Path.GetFileName(path)))
            {
                continue;
            }

            scanned++;

            foreach (var (line, number, color) in ColorLiterals(File.ReadAllLines(path)))
            {
                if (IsBanned(color))
                {
                    var (hue, saturation) = HueAndSaturation(color);
                    offenders.Add(
                        $"{Path.GetRelativePath(sourceRoot, path)}:{number} -> {line} " +
                        $"(hue {hue:F0}, saturation {saturation:P0})");
                }
            }
        }

        scanned.Should().BeGreaterThan(50,
            "the scan must actually reach the app sources, otherwise this guard " +
            "silently passes forever");

        offenders.Should().BeEmpty(
            "DESIGN.md bans purple-violet, indigo and lavender outright: they are the " +
            "palette the local-AI category converges on, and refusing them is a " +
            "deliberate differentiator. Use the documented LED and silver ramps " +
            "instead. Offenders:\n  " + string.Join("\n  ", offenders));
    }

    [Theory]
    [InlineData("<SolidColorBrush Color=\"#6366F1\" />")]
    [InlineData("<SolidColorBrush Color=\"#FF6366F1\" />")]
    [InlineData("<Border Background=\"#63F\" />")]
    [InlineData("<Border Background=\"#F63F\" />")]
    [InlineData("<TextBlock Foreground=\"MediumPurple\" />")]
    [InlineData("<Setter Property=\"Background\" Value=\"Indigo\" />")]
    [InlineData("var brush = new SolidColorBrush(Colors.Violet);")]
    [InlineData("Color.FromArgb(255, 99, 102, 241)")]
    [InlineData("Color.FromArgb(0xFF, 0x63, 0x66, 0xF1)")]
    [InlineData("Color.FromArgb(alpha, 0x63, 0x66, 0xF1)")]
    public void TheScan_RecognizesEverySpelling(string line) =>
        ColorLiterals([line]).Should().ContainSingle().Which.Color.Should().Match<(int, int, int)>(color => IsBanned(color));

    [Theory]
    [InlineData("<TextBlock Foreground=\"White\" HorizontalAlignment=\"Left\" />")]
    [InlineData("<Setter Property=\"Background\" Value=\"Transparent\" />")]
    [InlineData("<Border Background=\"#8AE8FF\" />")]
    [InlineData("Color.FromArgb(0, 0x63, 0x66, 0xF1)")]
    [InlineData("var issue = \"#1234567\";")]
    public void TheScan_LeavesOtherColorsAlone(string line) =>
        ColorLiterals([line]).Should().NotContain(literal => IsBanned(literal.Color));

    // -- Helpers --------------------------------------------------------------

    private static bool IsBanned((int R, int G, int B) color)
    {
        var (hue, saturation) = HueAndSaturation(color);
        return saturation >= MinimumSaturation && hue >= BannedHueStart && hue <= BannedHueEnd;
    }

    /// <summary>
    /// Yields every color literal in the file, skipping commented lines. A hex inside
    /// a comment is usually a note about a color that was REMOVED, and flagging that
    /// would punish the very cleanup this guard exists to encourage.
    /// </summary>
    private static IEnumerable<(string Literal, int LineNumber, (int R, int G, int B) Color)>
        ColorLiterals(string[] lines)
    {
        var inBlockComment = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            if (inBlockComment)
            {
                if (line.Contains("-->", StringComparison.Ordinal) ||
                    line.Contains("*/", StringComparison.Ordinal))
                {
                    inBlockComment = false;
                }

                continue;
            }

            var opensComment =
                (line.Contains("<!--", StringComparison.Ordinal) &&
                 !line.Contains("-->", StringComparison.Ordinal)) ||
                (line.Contains("/*", StringComparison.Ordinal) &&
                 !line.Contains("*/", StringComparison.Ordinal));

            if (opensComment)
            {
                inBlockComment = true;
                continue;
            }

            var isCommentLine =
                trimmed.StartsWith("//", StringComparison.Ordinal) ||
                trimmed.StartsWith("*", StringComparison.Ordinal) ||
                (line.Contains("<!--", StringComparison.Ordinal) &&
                 line.Contains("-->", StringComparison.Ordinal));

            if (isCommentLine)
            {
                continue;
            }

            foreach (Match match in HexColor.Matches(line))
            {
                var value = match.Groups["value"].Value;
                if (value.Length <= 4)
                {
                    value = string.Concat(value.Select(digit => $"{digit}{digit}"));
                }

                if (value.Length == 8)
                {
                    // Skip fully transparent values: an invisible color has no hue.
                    if (ParseByte(value[..2]) == 0)
                    {
                        continue;
                    }

                    value = value[2..];
                }

                yield return (match.Value, i + 1,
                    (ParseByte(value[..2]), ParseByte(value.Substring(2, 2)), ParseByte(value.Substring(4, 2))));
            }

            foreach (Match match in ArgbColor.Matches(line))
            {
                if (match.Groups["a"].Value is "0" or "0x00")
                {
                    continue;
                }

                yield return (match.Value, i + 1, (
                    ParseNumber(match.Groups["r"].Value),
                    ParseNumber(match.Groups["g"].Value),
                    ParseNumber(match.Groups["b"].Value)));
            }

            foreach (Match match in NamedColor.Matches(line))
            {
                // XAML and Windows use the web's color names, and so does System.Drawing.
                var color = System.Drawing.Color.FromName(match.Groups["name"].Value);
                if (color is { IsKnownColor: true, IsSystemColor: false, A: > 0 })
                {
                    yield return (match.Value, i + 1, (color.R, color.G, color.B));
                }
            }
        }
    }

    private static int ParseNumber(string number) => number.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? ParseByte(number[2..])
        : int.Parse(number, CultureInfo.InvariantCulture);

    private static int ParseByte(string hex) =>
        int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>Returns hue in degrees and HSL saturation for an RGB triple.</summary>
    private static (double Hue, double Saturation) HueAndSaturation((int R, int G, int B) color)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        if (delta <= double.Epsilon)
        {
            return (0.0, 0.0);
        }

        double hue;
        if (max == r)
        {
            hue = 60.0 * (((g - b) / delta) % 6.0);
        }
        else if (max == g)
        {
            hue = 60.0 * (((b - r) / delta) + 2.0);
        }
        else
        {
            hue = 60.0 * (((r - g) / delta) + 4.0);
        }

        if (hue < 0.0)
        {
            hue += 360.0;
        }

        var lightness = (max + min) / 2.0;
        var saturation = delta / (1.0 - Math.Abs((2.0 * lightness) - 1.0));

        return (hue, saturation);
    }

    private static IEnumerable<string> EnumerateSourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path =>
                (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) &&
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
}
