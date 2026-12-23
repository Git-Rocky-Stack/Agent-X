using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the console's words-only rule: no icons, no decorative glyphs, no em dashes on any
/// surface of the desktop app (DESIGN.md, Aesthetic Direction, departure 2).
/// <para>
/// The app once carried more than seven hundred font icons. Removing them is only half the
/// work, because they come back one at a time and in several spellings: an element, an
/// attribute, a private-use code point escaped as a character reference, the same code point
/// in a C# string, or the literal character pasted into a resource file. This checks every
/// one of those spellings, and it reads the escapes, since a search for the raw character is
/// how six em dashes stayed on the privacy page after a sweep reported none.
/// </para>
/// </summary>
public sealed class NoIconsAnywhereTests
{
    private static readonly Regex IconElement = new(
        @"<(?:[a-z]+:)?(?:FontIcon|SymbolIcon|PathIcon|BitmapIcon|ImageIcon|AnimatedIcon)(?:Source)?\b|" +
        @"\bnew\s+(?:FontIcon|SymbolIcon|PathIcon|BitmapIcon|ImageIcon|AnimatedIcon)(?:Source)?\b|" +
        @"SymbolThemeFontFamily|Segoe (?:Fluent Icons|MDL2 Assets)",
        RegexOptions.Compiled);

    private static readonly Regex EscapedCharacter = new(
        @"&#x(?<code>[0-9A-Fa-f]{2,6});|&#(?<decimal>[0-9]{3,7});|\\u(?<code>[0-9A-Fa-f]{4})|\\U(?<code>[0-9A-Fa-f]{8})",
        RegexOptions.Compiled);

    [Fact]
    public void NoAppSurface_UsesAnIconAGlyphOrAnEmDash()
    {
        var appRoot = Path.Combine(ResolveSourceRoot(), "AgentX.App");
        var files = Directory.EnumerateFiles(appRoot, "*.*", SearchOption.AllDirectories)
            .Where(IsScanned)
            .ToList();

        files.Should().HaveCountGreaterThan(100, "the scan must find the app, otherwise this guard passes forever");
        files.Should().Contain(path => path.EndsWith(".resw", StringComparison.OrdinalIgnoreCase),
            "the localized strings are a surface too");

        var offenders = new List<string>();
        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (Offence(lines[i]) is { } offence)
                {
                    offenders.Add($"{Path.GetRelativePath(appRoot, file)}:{i + 1}: {offence}");
                }
            }
        }

        offenders.Should().BeEmpty(
            "state is a word in a lamp, a control is named by its label, and a list is separated by " +
            "hairlines. Say it in words instead. Offenders:\n  " + string.Join("\n  ", offenders));
    }

    [Theory]
    [InlineData("<FontIcon Glyph=\"x\" />")]
    [InlineData("<Button Content=\"&#xE711;\" />")]
    [InlineData("<TextBlock Text=\"&#x2014;\" />")]
    [InlineData("<TextBlock Text=\"&#8226;\" />")]
    [InlineData("Glyph = \"\\uE8C8\"")]
    [InlineData("var icon = new FontIcon();")]
    [InlineData("<value>Done \u2713</value>")]
    [InlineData("<value>Open \u2192 Settings</value>")]
    public void TheScan_RecognizesEverySpelling(string line)
    {
        Offence(line).Should().NotBeNull();
    }

    [Theory]
    [InlineData("<TextBlock Text=\"Save &amp; close\" />")]
    [InlineData("<value>Actualis\u00E9 - 12 \u00D7 4</value>")]
    [InlineData("<value>\u77E5\u8B58\u30B0\u30E9\u30D5</value>")]
    public void TheScan_LeavesOrdinaryTextAlone(string line)
    {
        Offence(line).Should().BeNull();
    }

    private static string? Offence(string line)
    {
        if (IconElement.Match(line) is { Success: true } icon) return icon.Value;

        foreach (Match match in EscapedCharacter.Matches(line))
        {
            var code = match.Groups["decimal"].Success
                ? int.Parse(match.Groups["decimal"].Value, CultureInfo.InvariantCulture)
                : int.Parse(match.Groups["code"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (IsBanned(code)) return match.Value;
        }

        foreach (var rune in line.EnumerateRunes())
        {
            if (IsBanned(rune.Value)) return $"U+{rune.Value:X4}";
        }

        return null;
    }

    private static bool IsBanned(int code) => code
        is 0x2014 or 0x2015                 // em dash, horizontal bar
        or 0x2022 or 0x2023 or 0x25E6       // bullets
        or (>= 0x2190 and <= 0x21FF)        // arrows
        or (>= 0x2300 and <= 0x23FF)        // technical symbols
        or (>= 0x25A0 and <= 0x27BF)        // shapes, symbols, dingbats
        or (>= 0x2B00 and <= 0x2BFF)        // more arrows and shapes
        or (>= 0xE000 and <= 0xF8FF)        // private use: the icon fonts
        or >= 0x1F000;                      // emoji

    private static bool IsScanned(string path) =>
        (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".resw", StringComparison.OrdinalIgnoreCase)) &&
        !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
        !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}");

    private static string ResolveSourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src");
            if (Directory.Exists(Path.Combine(candidate, "AgentX.App")) &&
                Directory.Exists(Path.Combine(candidate, "AgentX.Core")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            "Could not locate the src directory from " + AppContext.BaseDirectory);
    }
}
