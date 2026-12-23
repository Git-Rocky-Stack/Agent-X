using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// A text asked for under a key that has no resource is shown as the key itself: Operations said
/// "Ops_NoPluginsEnabled". The build does not notice, and other languages fall back to English, so only
/// a missing English text ends up on the screen like that.
/// </summary>
public partial class TextKeysExistTests
{
    [GeneratedRegex(@"\bGetString\(\s*(?<argument>[^;{}]*?)\s*[,)]", RegexOptions.Singleline)]
    private static partial Regex LookupPattern();

    [GeneratedRegex(@"""(?<key>[A-Z]\w*_[^""\s]+)""")]
    private static partial Regex KeyPattern();

    [Fact]
    public void Every_text_key_in_code_has_an_english_text()
    {
        var known = ReswLocalization.Values("en-US").Keys.ToHashSet(StringComparer.Ordinal);
        var lookups = SourceFiles()
            .SelectMany(file => LookupPattern().Matches(File.ReadAllText(file))
                .SelectMany(lookup => KeyPattern().Matches(lookup.Groups["argument"].Value))
                .Select(match => (File: Path.GetFileName(file), Key: match.Groups["key"].Value.Replace('/', '.'))))
            .ToList();

        lookups.Should().HaveCountGreaterThan(500, "the pattern has to find the lookups to check them");
        lookups.Where(lookup => !known.Contains(lookup.Key))
            .Select(lookup => $"{lookup.File}: {lookup.Key}")
            .Distinct()
            .Should().BeEmpty();
    }

    [Fact]
    public void A_count_has_one_text()
    {
        // "Documents: 3" reads right for every number and in every language, so no text needs a
        // singular and a plural version. Times ("3 days ago") are phrases and keep theirs.
        var keys = ReswLocalization.Values("en-US").Keys.ToHashSet(StringComparer.Ordinal);

        keys.Where(key => key.EndsWith("One", StringComparison.Ordinal) && keys.Contains(key[..^3] + "Many"))
            .Should().BeEmpty();
        ReswLocalization.Values("en-US").Where(text => text.Value.Contains("(s)", StringComparison.Ordinal))
            .Select(text => text.Key)
            .Should().BeEmpty();
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("zh-CN")]
    public void No_text_is_escaped_twice(string locale)
    {
        // The Install key of the Plugin Manager read "&#23433;&#35013;" in Chinese: the text had been
        // escaped for XML once before it was written to the file, which escaped it again.
        ReswLocalization.Values(locale)
            .Where(text => Regex.IsMatch(text.Value, "&(#\\d+|#x[0-9a-fA-F]+|amp|lt|gt|quot|apos);"))
            .Select(text => text.Key)
            .Should().BeEmpty();
    }

    private static IEnumerable<string> SourceFiles() =>
        new[] { "AgentX.App", "AgentX.Core" }
            .SelectMany(project => Directory.EnumerateFiles(
                Path.Combine(ReswLocalization.SourceRoot(), project), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));
}
