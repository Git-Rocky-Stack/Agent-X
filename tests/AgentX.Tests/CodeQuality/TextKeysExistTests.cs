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

    private static IEnumerable<string> SourceFiles() =>
        new[] { "AgentX.App", "AgentX.Core" }
            .SelectMany(project => Directory.EnumerateFiles(
                Path.Combine(ReswLocalization.SourceRoot(), project), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));
}
