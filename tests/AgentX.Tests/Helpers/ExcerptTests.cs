using AgentX.Core.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

public sealed class ExcerptTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("  \r\n ", "")]
    [InlineData(" one\r\n\ttwo   three ", "one two three")]
    public void OnOneLine_KeepsTheWords(string? text, string expected) =>
        Excerpt.OnOneLine(text).Should().Be(expected);

    [Theory]
    [InlineData("## Summary\n\nThe folder is read.", "Summary: The folder is read.")]
    [InlineData("**Findings:**\n- Milk\n- Eggs\n\nBuy both.", "Findings: Milk, Eggs Buy both.")]
    [InlineData("Three things [1].\n\n- The folder is read [2].\n- Duplicates are skipped.", "Three things [1]. The folder is read [2]. Duplicates are skipped.")]
    [InlineData("1. First\n2. Second", "1. First, 2. Second")]
    [InlineData("- [x] Done\n- [ ] Open", "Done, Open")]
    [InlineData("> Quoted `code` and [a link](https://example.org/a).", "Quoted code and a link.")]
    [InlineData("Before\n---\n```csharp\nreturn 1;\n```\nAfter", "Before return 1; After")]
    [InlineData(null, "")]
    public void Plain_ReadsLikeASentence(string? markdown, string expected) =>
        Excerpt.Plain(markdown).Should().Be(expected);

    [Fact]
    public void Plain_AlsoReadsAListThatWasStoredOnOneLine() =>
        Excerpt.Plain("What happens to duplicates [1]. - The folder is read. - Duplicates are skipped.")
            .Should().Be("What happens to duplicates [1]. The folder is read. Duplicates are skipped.");

    [Theory]
    [InlineData("A range of 3 - 5 minutes")]
    [InlineData("a well-known part")]
    [InlineData("2 * 3 = 6")]
    public void Plain_LeavesOrdinarySignsAlone(string text) => Excerpt.Plain(text).Should().Be(text);

    [Theory]
    [InlineData("short", 10, "short")]
    [InlineData("exactly ten", 11, "exactly ten")]
    [InlineData("read every five minutes. Then again", 26, "read every five minutes...")]
    [InlineData("the watched folder is read", 14, "the watched...")]
    [InlineData("the watched folder is read", 18, "the watched folder...")]
    [InlineData("abcdefghijklmnop", 10, "abcdefghij...")]
    public void Cut_EndsWithAWholeWord(string text, int length, string expected) =>
        Excerpt.Cut(text, length).Should().Be(expected);

    [Fact]
    public void Cut_NeverSplitsACharacterInHalf()
    {
        const string Rare = "\U00020BB7";

        Excerpt.Cut("abc" + Rare + "def", 4).Should().Be("abc...");
        Excerpt.Cut("abc" + Rare + "def", 5).Should().Be("abc" + Rare + "...");
    }

    [Fact]
    public void Around_ShowsTheLongestWordFound()
    {
        var text = string.Join(' ', Enumerable.Repeat("filler", 40)) + " the tolerance of a bearing " + string.Join(' ', Enumerable.Repeat("more", 40));

        var excerpt = Excerpt.Around(text, 80, ["of", "tolerance"]);

        excerpt.Should().StartWith("...filler").And.Contain("tolerance of a bearing").And.EndWith("more...");
        excerpt.Length.Should().BeLessThanOrEqualTo(86);
    }

    [Fact]
    public void Around_ShowsAMatchInTheLastWords()
    {
        var text = string.Join(' ', Enumerable.Repeat("filler", 40)) + " tolerance";

        Excerpt.Around(text, 60, ["tolerance"]).Should().StartWith("...filler").And.EndWith("filler tolerance");
    }

    [Theory]
    [InlineData("none")]
    [InlineData("first")]
    public void Around_StartsAtTheBeginningWhenThereIsNoneOrItIsThere(string word) =>
        Excerpt.Around("first words of a longer text that goes on", 20, [word]).Should().Be("first words of a...");

    [Fact]
    public void Around_CutsTextWithoutSpaces()
    {
        var text = new string('a', 100) + "needle" + new string('b', 100);

        Excerpt.Around(text, 40, ["needle"]).Should().StartWith("...a").And.Contain("needle").And.EndWith("b...");
    }
}
