using AgentX.App.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

public sealed class ContentColumnTests
{
    [Theory]
    [InlineData(1200, 760)]
    [InlineData(832, 760)]
    [InlineData(600, 528)]
    [InlineData(40, 0)]
    [InlineData(double.NaN, 0)]
    public void A_reading_column_and_its_margins_fit_the_window(double viewport, double expected) =>
        ContentColumn.FillInside(viewport, 760).Should().Be(expected);
}
