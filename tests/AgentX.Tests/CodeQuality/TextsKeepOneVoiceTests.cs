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
    [InlineData("en-US", "Plugin Manager|Workspace Profile|Pull Model|Re-scan|your library|Top-K Results|Chunk (Size|Overlap)")]
    [InlineData("de", "Plugin-Verwaltung|Workspace-Profil|Modell laden|Top-K-Ergebnisse|Chunk-(Gr|\u00dc)")]
    [InlineData("es", "Gestor de plugins|Perfil(es)? de trabajo|Resultados Top-K")]
    [InlineData("fr", "Gestionnaire de plugins|Profils? de travail|R\u00e9sultats Top-K")]
    [InlineData("ja", "\u30d7\u30e9\u30b0\u30a4\u30f3 \u30de\u30cd\u30fc\u30b8\u30e3\u30fc|\u30d7\u30eb")]
    [InlineData("zh-CN", "\u63d2\u4ef6\u7ba1\u7406\u5668|\u5de5\u4f5c\u533a\u914d\u7f6e|\u62c9\u53d6|Top-K")]
    [InlineData("de", "Konversation")]
    [InlineData("de", "[Ii]ndizier")]
    [InlineData("fr", "[\u00c9\u00e9]tiquette(?! (de locuteur|Coffre-fort))")]
    [InlineData("de", @"\bTasten?\b(?! Zeit sparen)")]
    [InlineData("es", @"\bteclas?\b(?! ahorran tiempo)")]
    [InlineData("fr", @"\btouches?\b(?! font gagner du temps)")]
    public void One_thing_has_one_name(string locale, string otherName) =>
        TextsWith(locale, otherName).Should().BeEmpty();

    /// <summary>
    /// Each language sets its own quotation marks. The workflow step settings are JSON, which
    /// knows only the straight one.
    /// </summary>
    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("zh-CN")]
    public void Quotations_use_the_marks_of_the_language(string locale) =>
        TextsWith(locale, "\"")
            .Where(text => !text.StartsWith("WfBuilder_StepSettings", StringComparison.Ordinal))
            .Should().BeEmpty();

    /// <summary>
    /// Two facts are kept apart by a comma, a colon or a new line, never by a bar, a dot or a
    /// dash, and work in progress is shown by its lamp, not by trailing dots.
    /// </summary>
    [Theory]
    [InlineData("en-US")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("zh-CN")]
    public void Texts_hold_no_ornament(string locale) =>
        TextsWith(locale, @" [|\u00b7\u2022-] |[\u2013\u2014\u2026]|\.\.\.$").Should().BeEmpty();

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
