using AgentX.Core.Search;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Search;

/// <summary>
/// Japanese and Chinese are written without spaces, so the keyword index cannot see where a word
/// begins. <see cref="CjkText"/> sets the characters apart for it and splits what a user asks.
/// </summary>
public sealed class CjkTextTests
{
    private const string S = "\u001F";

    // keiyaku (contract), kaiyaku (termination), jouken (condition)
    private const string Contract = "\u5951\u7D04";
    private const string Termination = "\u89E3\u7D04";
    private const string Condition = "\u6761\u4EF6";

    [Theory]
    [InlineData("\u5951\u7D04", "\u5951" + S + "\u7D04" + S)]
    [InlineData("a \u5951 b", "a " + S + "\u5951" + S + " b")]
    [InlineData("\u7B2C5\u6761", S + "\u7B2C" + S + "5" + S + "\u6761" + S)] // dai 5 jou
    [InlineData("\u30AC\u30FC\u3005", "\u30AC" + S + "\u30FC" + S + "\u3005" + S)] // long mark and repeat mark
    [InlineData("\U00020BB7\u91CE", "\U00020BB7" + S + "\u91CE" + S)] // yoshi of Yoshinoya, two chars in .NET
    public void Separate_sets_every_character_apart(string text, string expected)
    {
        CjkText.Separate(text).TrimStart('\u001F').Should().Be(expected.TrimStart('\u001F'));
    }

    [Theory]
    [InlineData("")]
    [InlineData("The termination clause of the contract.")]
    [InlineData("\uACC4\uC57D\uC11C \uD655\uC778")] // Korean has spaces
    public void Separate_leaves_text_with_spaces_alone(string text)
    {
        CjkText.Separate(text).Should().BeSameAs(text);
    }

    [Theory]
    [InlineData("\u7B2C5\u6761\u3001\u5951\u7D04\u306F iPhone \U00020BB7\u91CE\u5BB6\u3002\r\n\u200B\u5408\u540C")]
    [InlineData("plain text")]
    public void Join_gives_the_text_back_as_it_was(string text)
    {
        CjkText.Join(CjkText.Separate(text)).Should().Be(text);
    }

    [Theory]
    [InlineData("termination")]
    [InlineData("e-mail")]
    [InlineData(Contract)]
    [InlineData(Termination + Condition)] // four characters
    [InlineData("\u7B2C5\u6761")]
    [InlineData("T\u30B7\u30E3\u30C4")] // T-shirt
    [InlineData("\u3042\u308A\u304C\u3068")] // arigato, hiragana only
    [InlineData("\u30AC\u30A4\u30C9\u30E9\u30A4\u30F3")] // guideline: one katakana word, longer than four
    public void Terms_keeps_a_word_as_it_was_typed(string word)
    {
        CjkText.Terms(word).Should().Equal(word);
    }

    [Fact]
    public void Terms_splits_a_question_into_pairs_without_its_grammar()
    {
        // keiyaku no kaiyaku jouken wa nan desu ka
        CjkText.Terms(Contract + "\u306E" + Termination + Condition + "\u306F\u4F55\u3067\u3059\u304B").Should().Equal(
            Contract, "\u7D04\u306E", "\u306E\u89E3", Termination, "\u7D04\u6761", Condition,
            "\u4EF6\u306F", "\u306F\u4F55", "\u4F55\u3067");
    }

    [Fact]
    public void Terms_finds_the_words_whose_ends_can_be_seen()
    {
        // GitHub no keiyaku jouken, smartphone no keiyaku
        CjkText.Terms("GitHub\u306E" + Contract + Condition).Should().Contain(["GitHub", Contract, Condition]);
        CjkText.Terms("\u30B9\u30DE\u30DB\u306E" + Contract).Should().Contain(["\u30B9\u30DE\u30DB", Contract]);
    }

    [Fact]
    public void Terms_does_not_pair_across_punctuation()
    {
        CjkText.Terms(Contract + "\u30FB" + Termination + Condition).Should().Equal(
            Contract, Termination, "\u7D04\u6761", Condition);
    }

    [Theory]
    [InlineData("\u304C\u3093\u306E\u6CBB\u7642\u6CD5", "\u304C\u3093")] // gan no chiryouhou: gan, cancer
    [InlineData("\u308A\u3093\u3054\u306E\u4FA1\u683C", "\u308A\u3093", "\u3093\u3054")] // ringo no kakaku: ringo, apple
    [InlineData("\u3055\u304F\u3089\u3093\u307C", "\u3055\u304F", "\u304F\u3089", "\u3089\u3093", "\u3093\u307C")] // sakuranbo, cherry
    public void Terms_keeps_a_noun_that_is_written_in_hiragana(string text, params string[] parts)
    {
        CjkText.Terms(text).Should().Contain(parts);
    }

    [Fact]
    public void Terms_of_nothing_but_grammar_are_its_pairs()
    {
        // shite imasu, is doing
        CjkText.Terms("\u3057\u3066\u3044\u307E\u3059").Should().Equal(
            "\u3057\u3066", "\u3066\u3044", "\u3044\u307E", "\u307E\u3059");
    }

    [Fact]
    public void Terms_does_not_count_punctuation()
    {
        // T-shatsu, with a hyphen: four letters
        CjkText.Terms("T-\u30B7\u30E3\u30C4").Should().Equal("T-\u30B7\u30E3\u30C4");
    }

    [Fact]
    public void Limit_keeps_the_words_and_spreads_the_rest_over_the_text()
    {
        // 300 pairs of a character and a hiragana, 10 pairs of characters among them, 200 English words
        var mixed = Enumerable.Range(0, 300).Select(i => $"{(char)(0x4E00 + i)}\u306E").ToList();
        var words = Enumerable.Range(0, 10).Select(i => $"{(char)(0x6000 + i)}{(char)(0x7000 + i)}").ToList();
        var english = Enumerable.Range(0, 200).Select(i => $"word{i}").ToList();

        var kept = CjkText.Limit([.. mixed, .. words, .. english]);

        kept.Should().Contain(words).And.Contain(english);
        kept.Should().HaveCount(CjkText.MostTerms + english.Count);
        kept.Select(term => mixed.IndexOf(term)).Where(i => i >= 0).Should()
            .Contain(i => i < 10).And.Contain(i => i > 140 && i < 160).And.Contain(i => i > 290).And.BeInAscendingOrder();
    }

    [Fact]
    public void Limit_leaves_an_ordinary_question_alone()
    {
        var terms = CjkText.Terms(Contract + "\u306E" + Termination + Condition + "\u306F\u4F55\u3067\u3059\u304B");

        CjkText.Limit(terms).Should().Equal(terms);
    }

    [Fact]
    public void Terms_never_cuts_a_character_in_half()
    {
        CjkText.Terms("\U00020BB7\u91CE\u5BB6\u5951\u7D04").Should().Equal(
            "\U00020BB7\u91CE", "\u91CE\u5BB6", "\u5BB6\u5951", Contract);
    }

    [Fact]
    public void Words_center_an_excerpt_on_a_part_of_a_question()
    {
        QueryText.Words(Contract + "\u306E" + Termination + Condition + "\u306F\uFF1F").Should().Contain([Contract, Condition]);
        QueryText.Words("the fee of termination").Should().Equal("the", "fee", "termination");
    }
}
