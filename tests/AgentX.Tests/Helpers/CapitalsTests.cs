using AgentX.App.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

public sealed class CapitalsTests
{
    [Theory]
    [InlineData("Refresh", "REFRESH")]
    [InlineData("Vergr\u00f6\u00dfern", "VERGR\u00d6SSERN")]
    [InlineData("R\u00e9sum\u00e9", "R\u00c9SUM\u00c9")]
    [InlineData("\u66f4\u65b0", "\u66f4\u65b0")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Every_letter_is_a_capital(string? text, string capitals) => Capitals.Of(text).Should().Be(capitals);
}
