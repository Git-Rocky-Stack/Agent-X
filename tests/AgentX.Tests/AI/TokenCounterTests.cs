using AgentX.Core.AI;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.AI;

public sealed class TokenCounterTests
{
    private readonly TokenCounter _tokenCounter = new();

    [Fact]
    public void CountTokens_EmptyText_ReturnsZero()
    {
        // Act
        var result = _tokenCounter.CountTokens("");

        // Assert
        result.Should().Be(0);
    }

    [Fact]
    public void CountTokens_NullText_ReturnsZero()
    {
        // Act
        var result = _tokenCounter.CountTokens(null!);

        // Assert
        result.Should().Be(0);
    }

    [Fact]
    public void CountTokens_ShortEnglishText_ReturnsApproximateCount()
    {
        // Arrange
        var text = "Hello world, this is a test.";

        // Act
        var result = _tokenCounter.CountTokens(text);

        // Assert
        // ~32 chars / 4 chars per token = ~8 tokens
        // Allow range of 5-12 to account for approximation
        result.Should().BeGreaterThan(5);
        result.Should().BeLessThan(15);
    }

    [Fact]
    public void CountTokens_LongerEnglishText_ReturnsApproximateCount()
    {
        // Arrange
        var text = "The quick brown fox jumps over the lazy dog. " +
                   "This sentence contains multiple words that should be " +
                   "counted as tokens by the tokenizer.";

        // Act
        var result = _tokenCounter.CountTokens(text);

        // Assert
        // ~180 chars / 4 chars per token = ~45 tokens
        // Allow range of 30-60
        result.Should().BeGreaterThan(30);
        result.Should().BeLessThan(65);
    }

    [Fact]
    public void CountTokens_CJKText_ReturnsHigherTokenDensity()
    {
        // Arrange
        var text = "こんにちは世界"; // "Hello world" in Japanese

        // Act
        var result = _tokenCounter.CountTokens(text);

        // Assert
        // CJK text has higher token density (~0.6 chars per token)
        // 6 chars / 0.6 = ~10 tokens
        result.Should().BeGreaterThan(5);
    }

    [Fact]
    public void CountTokens_CodeText_ReturnsReasonableApproximation()
    {
        // Arrange
        var text = "function add(a, b) { return a + b; }";

        // Act
        var result = _tokenCounter.CountTokens(text);

        // Assert
        // Code often has different tokenization but our approximation should still work
        result.Should().BeGreaterThan(5);
        result.Should().BeLessThan(25);
    }

    [Fact]
    public void CountTokens_WhitespaceOnly_ReturnsZero()
    {
        // Arrange
        var text = "   \n\t  ";

        // Act
        var result = _tokenCounter.CountTokens(text);

        // Assert
        result.Should().Be(0);
    }

    [Fact]
    public void CountTokens_MixedText_AddsLatinAndCjkParts()
    {
        // 400 Latin characters (100 tokens) plus 100 CJK ideographs (100 / 0.6 = 167 tokens).
        var text = new string('a', 400) + new string((char)0x4E2D, 100);

        _tokenCounter.CountTokens(text).Should().Be(267);
    }
}
