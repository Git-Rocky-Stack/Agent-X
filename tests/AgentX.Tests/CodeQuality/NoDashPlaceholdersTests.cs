using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// A value that is missing is said in words ("Not reported", "No data yet") or not shown. Dashes and
/// "N/A" in its place read as a fault, and a screen reader says "dash dash".
/// </summary>
public sealed class NoDashPlaceholdersTests
{
    private static readonly Regex Placeholder = new(@"""(?:-{1,3}|N/A|-- [A-Z]{2})""", RegexOptions.Compiled);

    private static readonly string[] Locales = ["en-US", "de", "es", "fr", "ja", "zh-CN"];

    [Fact]
    public void No_view_model_page_or_export_fills_a_gap_with_dashes()
    {
        var root = ReswLocalization.SourceRoot();
        var folders = new[] { "AgentX.App/ViewModels", "AgentX.App/Views", "AgentX.App/Helpers", "AgentX.Core/Services/Export" };

        var found = folders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.*", SearchOption.AllDirectories))
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".xaml", StringComparison.Ordinal))
            .SelectMany(file => File.ReadLines(file)
                .Select((line, index) => (line, place: $"{Path.GetFileName(file)}:{index + 1}")))
            // "---" on a line of its own is a rule in a Markdown export, not a value.
            .Where(entry => Placeholder.IsMatch(entry.line) && !entry.line.Contains("AppendLine(\"---\")", StringComparison.Ordinal))
            .Select(entry => entry.place);

        found.Should().BeEmpty();
    }

    [Fact]
    public void No_text_is_only_a_dash_or_an_abbreviation_for_nothing()
    {
        string[] standIns = ["-", "--", "---", "N/A", "n/a", "N/D", "k. A."];

        var found = Locales.SelectMany(locale => ReswLocalization.Values(locale)
            .Where(text => standIns.Contains(text.Value))
            .Select(text => $"{locale}:{text.Key}"));

        found.Should().BeEmpty();
    }
}
