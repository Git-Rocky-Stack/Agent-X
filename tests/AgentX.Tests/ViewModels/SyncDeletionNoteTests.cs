using AgentX.App.ViewModels;
using AgentX.Core.Services.Sync;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public class SyncDeletionNoteTests
{
    private readonly Mock<ISyncService> _sync = new();

    [Theory]
    [InlineData(DeletedKinds.Document, "Sync_DeletionNote")]
    [InlineData(DeletedKinds.Annotation, "Sync_DeletionNote")]
    [InlineData(DeletedKinds.Collection, "Sync_DeletionNote")]
    [InlineData(DeletedKinds.Conversation, "Sync_ConversationDeletionNote")]
    public async Task ADeletionThatSyncCarries_IsSaid(string kind, string text)
    {
        _sync.Setup(s => s.DeletionReachesOthersAsync(kind, new long[] { 1, 2 })).ReturnsAsync(true);

        (await SyncDeletionNote.ForAsync(_sync.Object, ReswLocalization.For(), kind, 1, 2))
            .Should().Be(ReswLocalization.For().GetString(text));
    }

    [Fact]
    public async Task ADeletionThatStaysHere_IsNotMentioned() =>
        (await SyncDeletionNote.ForAsync(_sync.Object, ReswLocalization.For(), DeletedKinds.Document, 1)).Should().BeNull();

    [Fact]
    public async Task AFailure_DoesNotKeepTheQuestionFromBeingAsked()
    {
        _sync.Setup(s => s.DeletionReachesOthersAsync(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<long>>()))
            .ThrowsAsync(new InvalidOperationException("the database is busy"));

        (await SyncDeletionNote.ForAsync(_sync.Object, ReswLocalization.For(), DeletedKinds.Document, 1)).Should().BeNull();
    }

    [Fact]
    public void ANote_IsAParagraphOfItsOwn()
    {
        var question = new ConfirmationRequest("Delete?", "It is deleted.", "Delete", "Cancel");

        question.WithNote("Elsewhere too.").Message.Should().Be("It is deleted.\n\nElsewhere too.");
        question.WithNote(null).Should().Be(question);
    }
}
