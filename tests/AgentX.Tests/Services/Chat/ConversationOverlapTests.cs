using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Chat;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services.Chat;

public sealed class ConversationOverlapTests
{
    [Fact]
    public void Count_StopsAtTheFirstMessageThatDiffers()
    {
        var thread = Conversation("user:Question", "assistant:Answer", "user:On", "assistant:Same");
        var branch = Conversation("user:Question", "assistant:Answer", "user:Off", "assistant:Same");

        ConversationOverlap.Count(thread, branch).Should().Be(2);
    }

    [Fact]
    public void Count_TellsTheSameWordsOfTwoSpeakersApart() =>
        ConversationOverlap.Count(Conversation("user:Hello"), Conversation("assistant:Hello")).Should().Be(0);

    [Fact]
    public void OnlyIn_LeavesOutTheSharedBeginning() =>
        Texts(ConversationOverlap.OnlyIn(
                Conversation("user:Question", "assistant:Answer", "user:Off", "assistant:There"),
                Conversation("user:Question", "assistant:Answer", "user:On")))
            .Should().Equal("Off", "There");

    [Fact]
    public void OnlyIn_LeavesOutWhatAnEarlierMergeAdded()
    {
        var branch = Conversation(
            "user:Question", "assistant:Answer", "user:Off", "assistant:There", "user:Further", "assistant:Off");
        var thread = Conversation(
            "user:Question", "assistant:Answer", "user:On", "assistant:Here", "user:Off", "assistant:There");

        Texts(ConversationOverlap.OnlyIn(branch, thread)).Should().Equal("Further", "Off");
    }

    [Fact]
    public void OnlyIn_KeepsAQuestionThatBothAskedAndOnlyOneGotThisAnswerTo()
    {
        var branch = Conversation("user:Question", "assistant:Answer", "user:Continue", "assistant:One way");
        var thread = Conversation("user:Question", "assistant:Answer", "user:Wait", "user:Continue", "assistant:Another");

        Texts(ConversationOverlap.OnlyIn(branch, thread)).Should().Equal("Continue", "One way");
    }

    [Fact]
    public void OnlyIn_IsEmptyForABranchWithNothingOfItsOwn() =>
        ConversationOverlap.OnlyIn(Conversation("user:Question"), Conversation("user:Question", "assistant:Answer"))
            .Should().BeEmpty();

    private static List<MessageEntity> Conversation(params string[] messages) =>
        messages
            .Select(message => message.Split(':', 2))
            .Select(parts => new MessageEntity { Role = parts[0], Content = parts[1] })
            .ToList();

    private static IEnumerable<string> Texts(IEnumerable<MessageEntity> messages) => messages.Select(m => m.Content);
}
