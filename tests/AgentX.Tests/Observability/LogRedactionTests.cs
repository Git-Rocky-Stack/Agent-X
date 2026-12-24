using AgentX.Core.Observability;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Observability;

public sealed class LogRedactionTests
{
    [Fact]
    public void ForLog_TellsRepliesApart_WithoutTheirText()
    {
        var reply = "The patient, Jane Roe, was admitted on 4 May.";

        var line = LogRedaction.ForLog(reply);

        line.Should().MatchRegex(@"^\[len=45 hash=[0-9A-F]{8}\]$");
        line.Should().NotBe(LogRedaction.ForLog(reply.Replace("Jane", "Mary")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ForLog_SaysWhenThereWasNoReply(string? reply)
    {
        LogRedaction.ForLog(reply).Should().Be("<empty>");
    }
}
