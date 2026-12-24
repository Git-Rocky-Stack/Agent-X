using AgentX.Core.AI.Context;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Chat.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services.Chat;

/// <summary>
/// The chat context inspector's story and explanations are built in Core. Core words them through
/// FormatHelper.LocalizedText, which the app sets at startup; without it they are in English.
/// Setting it changes shared state, so these run in the collection that runs on its own.
/// </summary>
[Collection(nameof(FormatHelperLocalizedTextCollection))]
public sealed class ChatContextInspectionWordingTests
{
    [Fact]
    public void The_story_names_only_what_came_from_outside_the_conversation()
    {
        ChatContextInspectionSnapshot.CreateLimited(7, "question", "provider_disconnected").ContextStoryText
            .Should().BeEmpty("the context plate says what was not recorded");

        var stale = StaleSnapshotWithRecallAndOverflow();
        stale.ContextStoryText.Should().Be(
            "Used the conversation summary. Newer messages not in it: 2. " +
            "Messages from other conversations: 2. Older messages were shortened to fit.");
        (stale with { Summary = stale.Summary! with { PendingMessageCount = 0 }, RecallMatches = [] }).ContextStoryText
            .Should().Be("Used the conversation summary, which is out of date. Older messages were shortened to fit.");
        (stale with { Summary = null, RecallMatches = [], Diagnostics = new() }).ContextStoryText
            .Should().BeEmpty("an answer from its own conversation is nothing to report");
        (stale with { Diagnostics = new ContextAssemblyDiagnostics { UsedLexicalFallback = true } }).ContextStoryText
            .Should().Be("Picked messages from this conversation by matching words. Messages from other conversations: 2.");
        (stale with { Diagnostics = new ContextAssemblyDiagnostics { UsedLegacyFallback = true } }).ContextStoryText
            .Should().Be("Used the newest messages that fit.");
    }

    [Fact]
    public void An_unknown_reason_is_never_shown_as_its_code()
    {
        ChatService.BuildCompressionExplanation(new ContextAssemblyDiagnostics { CompressionSkipReason = "some_new_reason" })
            .Should().BeEmpty();
        ChatService.BuildRecallExplanation(new ContextAssemblyDiagnostics { DurableRecallSkipReason = "some_new_reason" })
            .Should().Be("Other conversations were not searched.");
    }

    [Fact]
    public void The_english_in_the_code_is_the_english_in_the_resources()
    {
        var inCode = AllTexts();
        inCode.Should().OnlyContain(text => text.Length > 0);

        In("en-US", AllTexts).Should().Equal(inCode);
    }

    [Theory]
    [InlineData("de", "Verwendet wurde die Zusammenfassung der Unterhaltung. Neuere Nachrichten, die darin fehlen: 2. " +
                      "Nachrichten aus anderen Unterhaltungen: 2. Ältere Nachrichten wurden gekürzt, damit sie Platz finden.")]
    [InlineData("fr", "Le résumé de la conversation a été utilisé. Messages plus récents absents du résumé : 2. " +
                      "Messages d'autres conversations : 2. Les messages plus anciens ont été raccourcis pour tenir.")]
    public void The_story_is_in_the_users_language(string locale, string expected)
    {
        In(locale, () => StaleSnapshotWithRecallAndOverflow().ContextStoryText).Should().Be(expected);
        In(locale, AllTexts).Should().NotIntersectWith(AllTexts());
    }

    /// <summary>Every text Core can word for the inspector, one for each case it tells apart.</summary>
    private static IReadOnlyList<string> AllTexts()
    {
        var limited = ChatContextInspectionSnapshot.CreateLimited(7, "question", "provider_disconnected");
        var stale = StaleSnapshotWithRecallAndOverflow();
        return
        [
            limited.AssemblyExplanation,
            limited.RecallExplanation,
            stale.ContextStoryText,
            (stale with { Summary = stale.Summary! with { PendingMessageCount = 0 } }).ContextStoryText,
            (stale with { Summary = stale.Summary! with { IsStale = false } }).ContextStoryText,
            (stale with { Summary = null }).ContextStoryText,
            (stale with { Diagnostics = new ContextAssemblyDiagnostics { UsedLexicalFallback = true } }).ContextStoryText,
            (stale with { Diagnostics = new ContextAssemblyDiagnostics { UsedLegacyFallback = true } }).ContextStoryText,
            ChatService.BuildAssemblyExplanation(new ContextAssemblyDiagnostics { UsedLegacyFallback = true }),
            ChatService.BuildAssemblyExplanation(new ContextAssemblyDiagnostics { UsedLexicalFallback = true }),
            ChatService.BuildAssemblyExplanation(new ContextAssemblyDiagnostics { OverflowMessageCount = 2 }),
            ChatService.BuildAssemblyExplanation(new ContextAssemblyDiagnostics()),
            ChatService.BuildCompressionExplanation(new ContextAssemblyDiagnostics { AddedOverflowSummary = true }),
            .. new[] { "compression_error", "summary_exceeded_unused_budget" }.Select(reason =>
                ChatService.BuildCompressionExplanation(new ContextAssemblyDiagnostics { CompressionSkipReason = reason })),
            ChatService.BuildRecallExplanation(new ContextAssemblyDiagnostics { AddedDurableRecall = true, RecalledMessageCount = 3 }),
            .. new[] { "no_recall_matches", "duplicate_to_selected_context", "recall_budget_exceeded", "recall_error" }.Select(reason =>
                ChatService.BuildRecallExplanation(new ContextAssemblyDiagnostics { DurableRecallSkipReason = reason })),
        ];
    }

    private static T In<T>(string locale, Func<T> read)
    {
        var previous = FormatHelper.LocalizedText;
        FormatHelper.LocalizedText = ReswLocalization.For(locale).GetString;
        try
        {
            return read();
        }
        finally
        {
            FormatHelper.LocalizedText = previous;
        }
    }

    private static ChatContextInspectionSnapshot StaleSnapshotWithRecallAndOverflow() => new()
    {
        ConversationId = 7,
        CapturedAt = DateTime.UtcNow,
        Diagnostics = new ContextAssemblyDiagnostics { AddedOverflowSummary = true },
        Summary = new ConversationSummaryInspection { ConversationId = 7, IsStale = true, PendingMessageCount = 2 },
        RecallMatches = [Recall(1), Recall(2)]
    };

    private static ChatContextRecallInspectionItem Recall(long messageId) => new()
    {
        ConversationId = 3,
        MessageId = messageId,
        ConversationTitle = "Earlier thread",
        Role = "user",
        ContentPreview = "A recalled message"
    };
}
