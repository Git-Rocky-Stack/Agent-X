using AgentX.App.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

/// <summary>
/// Answers showed the stars of *emphasis* because only strong text and code were read.
/// </summary>
public class InlineMarkdownTests
{
    [Theory]
    [InlineData("The *lower hatch* needs work.", "lower hatch", InlineStyle.Emphasis)]
    [InlineData("The _lower hatch_ needs work.", "lower hatch", InlineStyle.Emphasis)]
    [InlineData("The **north flange** needs work.", "north flange", InlineStyle.Strong)]
    [InlineData("The __north flange__ needs work.", "north flange", InlineStyle.Strong)]
    [InlineData("The ***north flange*** needs work.", "north flange", InlineStyle.Strong)]
    [InlineData("The `a*b*c` needs work.", "a*b*c", InlineStyle.Code)]
    public void AMarkedStretch_LosesItsMarks(string text, string marked, InlineStyle style)
    {
        InlineMarkdown.Parse(text).Should().Equal(
            new InlineRun("The ", InlineStyle.Plain),
            new InlineRun(marked, style),
            new InlineRun(" needs work.", InlineStyle.Plain));
    }

    [Theory]
    [InlineData("2 * 3 * 4")]
    [InlineData("a*b*c and 2*3*4")]
    [InlineData("max_tokens_per_call")]
    [InlineData("__init__py and x__y__z")]
    [InlineData("one * alone")]
    [InlineData("still arriving **bol")]
    [InlineData("")]
    public void WhatIsNotAMark_StaysAsWritten(string text)
    {
        string.Concat(InlineMarkdown.Parse(text).Select(run => run.Text)).Should().Be(text);
        InlineMarkdown.Parse(text).Should().NotContain(run => run.Style != InlineStyle.Plain);
    }
}
