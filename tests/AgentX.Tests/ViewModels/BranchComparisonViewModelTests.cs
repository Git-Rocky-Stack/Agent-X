using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Chat;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class BranchComparisonViewModelTests
{
    private readonly Mock<IConversationService> _conversations = new();

    [Fact]
    public async Task LoadAsync_ShowsWhereTheTwoPart_AndWhatEachSaysAfterIt()
    {
        Has(1, ("system", "Notes"), ("user", "Question"), ("assistant", "Answer"), ("user", "On"));
        Has(2, ("user", "Question"), ("assistant", "Answer"), ("user", "Off"), ("assistant", "There"));
        var vm = Compare();

        await vm.LoadAsync();

        vm.LastShared!.Content.Should().Be("Answer");
        vm.LastShared.IsAnswer.Should().BeTrue();
        vm.SharedCount.Should().Be("Shared messages: 2");
        vm.Introduction.Should().StartWith("Both conversations are the same up to this message.");
        vm.ThreadMessages.Select(m => m.Content).Should().Equal("On");
        vm.BranchMessages.Select(m => m.Content).Should().Equal("Off", "There");
        vm.BranchCount.Should().Be("Messages: 2");
        vm.IsThreadEmpty.Should().BeFalse();
        vm.LoadError.Should().BeEmpty();
    }

    [Fact]
    public async Task LoadAsync_SaysWhenNothingWasWrittenAfterTheBranch()
    {
        Has(1, ("user", "Question"), ("assistant", "Answer"));
        Has(2, ("user", "Question"), ("assistant", "Answer"));
        var vm = Compare();

        await vm.LoadAsync();

        vm.IsThreadEmpty.Should().BeTrue();
        vm.IsBranchEmpty.Should().BeTrue();
        vm.ThreadCount.Should().BeEmpty("the sentence below the title says it already");
    }

    [Fact]
    public async Task LoadAsync_WithNothingInCommon_ShowsNoSharedMessage()
    {
        Has(1, ("user", "One"));
        Has(2, ("user", "Two"));
        var vm = Compare();

        await vm.LoadAsync();

        vm.LastShared.Should().BeNull();
        vm.SharedCount.Should().BeEmpty();
        vm.Introduction.Should().Be("These two conversations have no messages in common.");
    }

    [Fact]
    public async Task LoadAsync_WhenAConversationCannotBeRead_SaysSoAndClaimsNothingElse()
    {
        Has(1, ("user", "Question"));
        _conversations.Setup(s => s.GetMessagesAsync(2)).ThrowsAsync(new InvalidOperationException("database is locked"));
        var vm = Compare();

        await vm.LoadAsync();

        vm.LoadError.Should().Be("The two conversations could not be read; the log has the reason.");
        vm.Introduction.Should().BeEmpty();
        vm.IsThreadEmpty.Should().BeFalse("an unread conversation is not an empty one");
        vm.IsBranchEmpty.Should().BeFalse();
    }

    private BranchComparisonViewModel Compare() =>
        new(_conversations.Object, ReswLocalization.For(), (1, "Main"), (2, "Plan B"));

    private void Has(long conversationId, params (string Role, string Content)[] messages) =>
        _conversations
            .Setup(s => s.GetMessagesAsync(conversationId))
            .ReturnsAsync(messages.Select(m => new MessageEntity { Role = m.Role, Content = m.Content }).ToList());
}
