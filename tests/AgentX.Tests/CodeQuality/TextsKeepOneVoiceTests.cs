using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// The translations were written at different times. A page that says "Sie" beside one that says
/// "du", or two words for the same thing, reads as two products.
/// </summary>
public sealed class TextsKeepOneVoiceTests
{
    [Theory]
    [InlineData("de", @"\b(du|dir|dich|dein|deine[mnrs]?)\b")]
    [InlineData("es", @"\b(tu|tus|t\u00fa|te|ti|contigo|tuy[oa]s?|puedes|quieres)\b")]
    [InlineData("fr", @"\b(tu|tes|toi)\b")]
    public void The_reader_is_addressed_formally(string locale, string familiar) =>
        TextsWith(locale, familiar).Should().BeEmpty();

    [Theory]
    [InlineData("de", "Konversation")]
    public void One_thing_has_one_name(string locale, string otherName) =>
        TextsWith(locale, otherName).Should().BeEmpty();

    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("zh-CN")]
    public void A_translation_is_filled_in_with_the_same_values(string locale)
    {
        var translated = ReswLocalization.Values(locale);

        ReswLocalization.Values("en-US")
            .Where(text => PlaceholdersOf(text.Value) != PlaceholdersOf(translated[text.Key]))
            .Select(text => $"{text.Key}: {translated[text.Key]}")
            .Should().BeEmpty();
    }

    private static string PlaceholdersOf(string text) =>
        string.Join(' ', Regex.Matches(text, @"\{(\d+)(:[^}]*)?\}").Select(match => match.Groups[1].Value).Order());

    private static List<string> TextsWith(string locale, string pattern) =>
        ReswLocalization.Values(locale)
            .Where(text => Regex.IsMatch(text.Value, pattern, RegexOptions.IgnoreCase))
            .Select(text => $"{text.Key}: {text.Value}")
            .ToList();
}
