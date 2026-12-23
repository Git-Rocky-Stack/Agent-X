using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// What a page says about an action is written for its reader: in their language, saying what
/// happened and what to do. The message of an exception is neither ("Response status code does
/// not indicate success: 503"); it belongs in the log.
/// </summary>
public sealed class OutcomesArePlainWordsTests
{
    private static IEnumerable<(string Name, string Text)> AppSources()
    {
        var app = Path.Combine(ReswLocalization.SourceRoot(), "AgentX.App");
        return new[] { "ViewModels", "Views", "Controls", "Services", "Helpers" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(app, folder), "*.cs", SearchOption.AllDirectories))
            .Select(path => (Path.GetFileName(path), File.ReadAllText(path)));
    }

    [Fact]
    public void No_exception_message_is_shown()
    {
        // GetString(..., ex.Message), and a property or a request that is given the message as it is.
        var shown = new Regex(
            @"GetString\([^;]*?\b(?:ex|exception|failure|error)\.Message\b|^\s*\w+\s*=\s*(?:ex|exception|failure|error)\.Message\b",
            RegexOptions.Multiline);

        var offenders = AppSources()
            .SelectMany(source => shown.Matches(source.Text)
                .Select(match => $"{source.Name}:{source.Text[..match.Index].Count(c => c == '\n') + 1}"))
            .ToList();

        offenders.Should().BeEmpty("the page says what happened and what to do; the log has the reason");
    }

    [Fact]
    public void An_outcome_takes_its_words_from_the_resources()
    {
        var created = new Regex(@"Outcome\.(?:Done|Partly|Working|Stopped|Failed)\((?<args>[^;]*);");
        var outcomes = AppSources().SelectMany(source => created.Matches(source.Text)
            .Select(match => (source.Name, Args: match.Groups["args"].Value))).ToList();

        outcomes.Should().HaveCountGreaterThan(50, "the scan must find the outcomes");
        foreach (var (name, args) in outcomes)
        {
            var withoutKeys = Regex.Replace(args, @"GetString\(\s*""\w+""", "GetString(");
            Regex.Matches(withoutKeys, @"""(?<text>[^""]*)""").Select(match => match.Groups["text"].Value)
                .Should().NotContain(text => text.Any(char.IsLetter), "{0} must not write its own words: {1}", name, args);
        }
    }
}
