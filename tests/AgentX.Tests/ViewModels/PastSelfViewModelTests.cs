using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.TemporalIdentity;
using AgentX.Core.Services.TemporalIdentity.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Serilog.Core;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class PastSelfViewModelTests
{
    private const string RemoteWork = "Remote work is better for focus";

    private readonly Mock<ITemporalIdentityService> _temporalIdentity = new();
    private readonly Mock<IAiService> _ai = new();
    private readonly Mock<ILocalizationService> _localization = new();

    /// <summary>The system prompt the provider was sent, once it was.</summary>
    private string? _instructions;

    public PastSelfViewModelTests()
    {
        // Resource lookups come back as their keys and arguments.
        _localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => key);
        _localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>()))
            .Returns((string key, object[] args) => $"{key}: {string.Join(" | ", args)}");
    }

    /// <summary>
    /// The view model over the real draft service, whose AI provider and records are mocked. The
    /// resources come back as their keys and arguments unless <paramref name="localization"/>
    /// (such as <see cref="EnglishResources"/>) is given.
    /// </summary>
    private PastSelfViewModel CreateViewModel(ILocalizationService? localization = null) => new(
        _temporalIdentity.Object,
        new VoiceDraftService(_temporalIdentity.Object, _ai.Object, Logger.None),
        localization ?? _localization.Object);

    // --- Topics ---
    // A view is found only under the wording it was recorded in, which the page used to ask for
    // in a search field. It lists the topics now.

    [Fact]
    public async Task Load_ListsEveryRecordedTopic_AndOpensNone()
    {
        SetUpTopics(Recorded(RemoteWork, daysAgo: 3), Recorded("Monoliths are fine", daysAgo: 400));
        var viewModel = CreateViewModel(ReswLocalization.For());

        await viewModel.LoadAsync();

        viewModel.Topics.Select(topic => topic.Topic).Should().Equal(RemoteWork, "Monoliths are fine");
        viewModel.Topics[0].Recorded.Should().Be("Recorded 3d ago");
        viewModel.TopicCount.Should().Be(2);
        viewModel.AsksForATopic.Should().BeTrue();
        viewModel.HasNoTopics.Should().BeFalse();
        viewModel.Answer.Should().BeNull();
    }

    [Fact]
    public async Task Load_WithNothingRecorded_SaysSo_ButNotBeforeItKnows()
    {
        SetUpTopics();
        var viewModel = CreateViewModel();
        viewModel.HasNoTopics.Should().BeFalse("nothing has been read yet");

        await viewModel.LoadAsync();

        viewModel.HasNoTopics.Should().BeTrue();
        viewModel.AsksForATopic.Should().BeFalse("there is none to pick");
    }

    [Fact]
    public async Task Load_WhenTheTopicsCannotBeRead_SaysWhatToDo_AndDoesNotClaimThereAreNone()
    {
        _temporalIdentity.Setup(service => service.GetRecordedTopicsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is locked"));
        var viewModel = CreateViewModel(ReswLocalization.For());

        await viewModel.LoadAsync();

        viewModel.TopicsError.Should().Be("The recorded topics could not be read. Open the page again to retry.");
        viewModel.HasNoTopics.Should().BeFalse();
    }

    [Fact]
    public async Task TopicFilter_ListsTheTopicsThatContainTheWords_AndKeepsTheOpenTopic()
    {
        SetUpTopics(Recorded(RemoteWork), Recorded("Monoliths are fine"));
        SetUpLookup(Stance(RemoteWork, "I think that remote work is better for focus"));
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();
        viewModel.SelectedTopic = viewModel.Topics[0];

        viewModel.TopicFilter = " mono ";

        viewModel.Topics.Should().ContainSingle(topic => topic.Topic == "Monoliths are fine");
        viewModel.SelectedTopic.Should().BeNull("its row is not listed");
        viewModel.OpenTopic!.Topic.Should().Be(RemoteWork, "narrowing the list does not close what is being read");
        viewModel.Answer.Should().NotBeNull();

        viewModel.TopicFilter = "zebra";
        viewModel.HasNoMatch.Should().BeTrue();

        viewModel.TopicFilter = string.Empty;
        viewModel.SelectedTopic!.Topic.Should().Be(RemoteWork);
        viewModel.HasNoMatch.Should().BeFalse();
    }

    [Fact]
    public async Task Load_Again_KeepsTheOpenTopic()
    {
        SetUpTopics(Recorded(RemoteWork), Recorded("Monoliths are fine"));
        SetUpLookup(Stance(RemoteWork, "I think that remote work is better for focus"));
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();
        viewModel.SelectedTopic = viewModel.Topics[0];

        await viewModel.LoadAsync();

        viewModel.SelectedTopic!.Topic.Should().Be(RemoteWork);
        viewModel.OpenTopic!.Topic.Should().Be(RemoteWork);
    }

    // --- The view held at a chosen time ---

    [Fact]
    public async Task PickingATopic_ShowsTheFirstViewRecorded()
    {
        SetUpTopics(Recorded(RemoteWork, daysAgo: 3));
        SetUpLookup(new PastSelfResponse
        {
            Topic = RemoteWork,
            Stance = "I think that remote work is better for focus",
            Confidence = 0.8,
            EvidenceExcerpts = ["I think that remote work is better for focus, mostly."],
            RelatedConversations = ["Office days"],
            RelatedDocuments = [],
        });
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.SelectedTopic = viewModel.Topics[0];

        viewModel.AsksForATopic.Should().BeFalse();
        var answer = viewModel.Answer!;
        answer.Stance.Should().Be("I think that remote work is better for focus");
        answer.Confidence.Should().Be(0.8.ToString("P0", CultureInfo.CurrentCulture));
        answer.HasEvidence.Should().BeTrue();
        answer.HasConversations.Should().BeTrue();
        answer.HasDocuments.Should().BeFalse();
        answer.HasChanged.Should().BeFalse("the view has not changed since");
        _temporalIdentity.Verify(service => service.GetPastSelfAsync(RemoteWork, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(PastMoment.WeekAgo, 7)]
    [InlineData(PastMoment.MonthAgo, 30)]
    [InlineData(PastMoment.YearAgo, 365)]
    public async Task ChoosingAnotherTime_LooksTheOpenTopicUpAgain(PastMoment moment, int days)
    {
        SetUpTopics(Recorded(RemoteWork));
        var asked = SetUpLookup(Stance(RemoteWork, "in favour"));
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();
        viewModel.SelectedTopic = viewModel.Topics[0];

        viewModel.Moment = moment;

        asked.Should().HaveCount(2);
        asked[1].Should().BeCloseTo(DateTime.UtcNow.AddDays(-days), TimeSpan.FromDays(2));
    }

    [Fact]
    public async Task ADate_CountsToTheEndOfThatDay()
    {
        SetUpTopics(Recorded(RemoteWork));
        var asked = SetUpLookup(Stance(RemoteWork, "in favour"));
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();
        viewModel.SelectedTopic = viewModel.Topics[0];

        viewModel.MomentDate = new DateTimeOffset(new DateTime(2026, 3, 1, 9, 0, 0, DateTimeKind.Local));
        asked.Should().HaveCount(1, "the date counts only once it is asked for");
        viewModel.Moment = PastMoment.OnDate;

        asked[1]!.Value.ToLocalTime().Should().BeCloseTo(new DateTime(2026, 3, 1, 23, 59, 59), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task AViewThatChangedLater_ShowsTodaysViewAndSinceWhen()
    {
        var changedAt = new DateTime(2026, 9, 12, 15, 30, 0, DateTimeKind.Utc);
        SetUpTopics(Recorded("Monoliths"));
        SetUpLookup(new PastSelfResponse
        {
            Topic = "Monoliths",
            Stance = "I think that monoliths never scale",
            HasEvolved = true,
            CurrentStance = "Monoliths are fine at small scale",
            StanceChangedAt = changedAt,
            EvidenceExcerpts = [],
            RelatedConversations = [],
            RelatedDocuments = [],
        });
        var viewModel = CreateViewModel(ReswLocalization.For());
        await viewModel.LoadAsync();

        viewModel.SelectedTopic = viewModel.Topics[0];

        var answer = viewModel.Answer!;
        answer.Stance.Should().Be("I think that monoliths never scale", "the view held then leads");
        answer.HasChanged.Should().BeTrue();
        answer.CurrentStance.Should().Be("Monoliths are fine at small scale");
        answer.CurrentStanceLabel.Should().Be(
            "Your view since " + changedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture));
    }

    [Fact]
    public async Task ATimeBeforeTheFirstView_SaysSinceWhenThereIsOne()
    {
        var topic = Recorded(RemoteWork, daysAgo: 3);
        SetUpTopics(topic);
        SetUpLookup(null);
        var viewModel = CreateViewModel(ReswLocalization.For());
        await viewModel.LoadAsync();
        viewModel.Moment = PastMoment.YearAgo;

        viewModel.SelectedTopic = viewModel.Topics[0];

        viewModel.Answer.Should().BeNull();
        viewModel.NothingThen.Should().Be(
            "Nothing was recorded on this topic by then. Your first view is from "
            + topic.FirstRecordedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) + ".");
    }

    [Fact]
    public async Task ALookupThatFails_SaysWhatToDo_AndShowsNoView()
    {
        SetUpTopics(Recorded(RemoteWork));
        _temporalIdentity
            .Setup(service => service.GetPastSelfAsync(It.IsAny<string>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is locked"));
        var viewModel = CreateViewModel(ReswLocalization.For());
        await viewModel.LoadAsync();

        viewModel.SelectedTopic = viewModel.Topics[0];

        viewModel.LookUpError.Should().Be("This view could not be read. Pick the topic again to retry.");
        viewModel.Answer.Should().BeNull();
    }

    [Fact]
    public async Task ASlowEarlierLookup_NeverReplacesALaterOne()
    {
        SetUpTopics(Recorded(RemoteWork), Recorded("Monoliths"));
        var slow = new TaskCompletionSource<PastSelfResponse?>();
        _temporalIdentity
            .Setup(service => service.GetPastSelfAsync(RemoteWork, It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(slow.Task);
        _temporalIdentity
            .Setup(service => service.GetPastSelfAsync("Monoliths", It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Stance("Monoliths", "the later answer"));
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.SelectedTopic = viewModel.Topics[0];
        viewModel.SelectedTopic = viewModel.Topics[1];
        slow.SetResult(Stance(RemoteWork, "the earlier answer"));

        viewModel.Answer!.Stance.Should().Be("the later answer");
    }

    [Fact]
    public async Task PickingATopic_ShowsTheInsightsSavedOnIt()
    {
        SetUpTopics(Recorded(RemoteWork));
        SetUpLookup(Stance(RemoteWork, "in favour"));
        _temporalIdentity
            .Setup(service => service.GetInsightsOnTopicAsync(RemoteWork, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ResurfacedInsight { Insight = "Remote days protect focus", OriginalDate = DateTime.UtcNow.AddDays(-2).AddMinutes(-1) }]);
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.SelectedTopic = viewModel.Topics[0];

        viewModel.Insights.Should().Equal(new InsightItem("Remote days protect focus", "2d ago"));
    }

    // --- The writing style ---
    // With no captured samples the panel used to show an invented 15-word average and a
    // "Balanced" style, which reads as a measurement of the user's writing.

    [Fact]
    public async Task Load_WithoutAMeasuredStyle_SaysSoAndShowsNoFigures()
    {
        SetUpTopics();
        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.VoiceProfile.Should().BeNull();
        viewModel.VoiceNote.Should().Be("PastSelf_NoStyleYet");
    }

    [Theory]
    [InlineData(0.1, "Casual")]
    [InlineData(0.5, "Balanced")]
    [InlineData(0.9, "Formal")]
    public async Task Load_ShowsTheMeasuredStyle(double formality, string expected)
    {
        SetUpTopics();
        _temporalIdentity
            .Setup(service => service.GetVoiceProfileAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VoiceProfileEntity { SampleCount = 40, AvgSentenceLength = (15 * 0.9) + (6 * 0.1), FormalityScore = formality });
        var viewModel = CreateViewModel(ReswLocalization.For());

        await viewModel.LoadAsync();

        // The bound double printed in full, such as 14.100000000000001.
        viewModel.VoiceProfile.Should().Be(
            new VoiceProfileDisplay("40", 14.1.ToString("0.#", CultureInfo.CurrentCulture), expected));
        viewModel.VoiceNote.Should().BeEmpty();
    }

    [Fact]
    public async Task Load_WhenTheStyleCannotBeRead_SaysSo_AndDoesNotClaimThereIsNone()
    {
        SetUpTopics();
        _temporalIdentity
            .Setup(service => service.GetVoiceProfileAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is locked"));
        var viewModel = CreateViewModel();

        await viewModel.LoadAsync();

        viewModel.VoiceNote.Should().Be("PastSelf_VoiceProfileFailed");
    }

    private static RecordedTopic Recorded(string topic, int daysAgo = 1) =>
        new(topic, DateTime.UtcNow.AddDays(-daysAgo - 5), DateTime.UtcNow.AddDays(-daysAgo).AddMinutes(-1));

    private void SetUpTopics(params RecordedTopic[] topics)
    {
        _temporalIdentity.Setup(service => service.GetRecordedTopicsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(topics.ToList());
        _temporalIdentity.Setup(service => service.GetInsightsOnTopicAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
    }

    /// <summary>Answers every look-up with <paramref name="response"/> and collects the times asked for.</summary>
    private List<DateTime?> SetUpLookup(PastSelfResponse? response)
    {
        var asked = new List<DateTime?>();
        _temporalIdentity
            .Setup(service => service.GetPastSelfAsync(It.IsAny<string>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, DateTime? at, CancellationToken _) =>
            {
                asked.Add(at);
                return response;
            });
        return asked;
    }

    // --- Draft as Me ---
    // The draft used to be canned template sentences assembled around the context, with no
    // model involved, shown as text written in the user's voice. The active AI provider now
    // writes it from the voice profile and the views held at the chosen time.

    [Fact]
    public async Task GenerateDraftAsMe_ShowsTheDraftTheProviderWrites_AndWhatItWasBasedOn()
    {
        SetUpRecords(Profile(samples: 24), topics: [RemoteWork], stance: "I think that remote work is better for focus");
        SetUpProvider(_ => Pieces("Hi Dana, ", "two remote days ", "would help me focus. "));
        var viewModel = CreateViewModel();
        viewModel.DraftContext = "A note to my manager asking for two remote days a week";

        await viewModel.GenerateDraftAsMeCommand.ExecuteAsync(null);

        viewModel.DraftContent.Should().Be("Hi Dana, two remote days would help me focus.");
        viewModel.DraftErrorMessage.Should().BeEmpty();
        viewModel.DraftStatus.Should().BeEmpty();
        viewModel.IsGeneratingDraft.Should().BeFalse();
        viewModel.DraftBasis.Should().Contain("PastSelf_DraftBasisModel: llama3.2 (Ollama)")
            .And.Contain("PastSelf_DraftBasisVoice")
            .And.Contain("PastSelf_DraftBasisViews: ")
            .And.Contain(RemoteWork);
        viewModel.VoiceProfile!.Messages.Should().Be("24");
    }

    [Fact]
    public async Task GenerateDraftAsMe_FollowsTheViewsHeldAtTheTimeChosenForTheDraft()
    {
        // The draft used to follow the time chosen for the search above it.
        SetUpRecords(Profile(samples: 24), topics: [RemoteWork]);
        var monthAgo = DateTime.UtcNow.AddMonths(-1);
        _temporalIdentity
            .Setup(service => service.GetPastSelfAsync(RemoteWork, It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string topic, DateTime? at, CancellationToken _) =>
                Stance(topic, at < monthAgo.AddDays(1) ? "I think that remote work is lonely" : "a view from another time"));
        SetUpProvider(_ => Pieces("Draft."));
        var viewModel = CreateViewModel();
        viewModel.Moment = PastMoment.YearAgo;
        viewModel.DraftMoment = 2;
        viewModel.DraftContext = "Reply to the remote work survey";

        await viewModel.GenerateDraftAsMeCommand.ExecuteAsync(null);

        _instructions.Should().Contain("\"I think that remote work is lonely\"")
            .And.Contain("BY " + monthAgo.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .And.NotContain("a view from another time");
    }

    [Fact]
    public async Task GenerateDraftAsMe_OnFirstUse_WritesInANeutralVoiceAndSaysSo()
    {
        SetUpRecords(profile: null, topics: []);
        SetUpProvider(_ => Pieces("Thanks, everyone."));
        var viewModel = CreateViewModel();
        viewModel.DraftContext = "Thank the team for the launch";

        await viewModel.GenerateDraftAsMeCommand.ExecuteAsync(null);

        viewModel.DraftContent.Should().Be("Thanks, everyone.");
        _instructions.Should().Contain("No writing samples from them have been measured yet");
        viewModel.DraftBasis.Should().Contain("PastSelf_DraftBasisNoVoice").And.Contain("PastSelf_DraftBasisNoViews");
        viewModel.VoiceProfile.Should().BeNull("nothing was measured");
        viewModel.VoiceNote.Should().Be("PastSelf_NoStyleYet");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GenerateDraftAsMe_WithoutAProvider_SaysSoAndShowsNoDraft(bool initialized)
    {
        SetUpRecords(Profile(samples: 24), topics: [RemoteWork], stance: "I think that remote work is better for focus");
        SetUpProvider(_ => Pieces("Should never be shown."));
        if (initialized)
        {
            _ai.Setup(ai => ai.IsProviderAvailableAsync("ollama", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        }
        else
        {
            _ai.SetupGet(ai => ai.ActiveProvider)
                .Throws(new InvalidOperationException("AI service has not been initialized."));
        }

        var viewModel = CreateViewModel();
        viewModel.DraftContext = "A note about remote work";

        await viewModel.GenerateDraftAsMeCommand.ExecuteAsync(null);

        viewModel.DraftErrorMessage.Should().Be("PastSelf_DraftNoProvider");
        viewModel.DraftContent.Should().BeEmpty();
        viewModel.DraftBasis.Should().BeEmpty();
        viewModel.IsGeneratingDraft.Should().BeFalse();
        _instructions.Should().BeNull("nothing is sent without a provider");
    }

    [Fact]
    public async Task GenerateDraftAsMe_WhenTheProviderFails_ShowsTheErrorAndNoPartialDraft()
    {
        SetUpRecords(Profile(samples: 24), topics: []);
        SetUpProvider(_ => PiecesThenFailure("Hi ", new HttpRequestException("Connection refused")));
        var viewModel = CreateViewModel();
        viewModel.DraftContext = "A greeting";

        await viewModel.GenerateDraftAsMeCommand.ExecuteAsync(null);

        viewModel.DraftContent.Should().BeEmpty("a half-written draft is not kept");
        viewModel.DraftErrorMessage.Should().Be("PastSelf_DraftFailed", "the reason goes to the log");
        viewModel.DraftBasis.Should().BeEmpty();
        viewModel.IsGeneratingDraft.Should().BeFalse();
    }

    [Fact]
    public async Task GenerateDraftAsMe_WhenTheProviderWritesNothing_SaysSo()
    {
        SetUpRecords(Profile(samples: 24), topics: []);
        SetUpProvider(_ => Pieces("  ", "\n"));
        var viewModel = CreateViewModel();
        viewModel.DraftContext = "A greeting";

        await viewModel.GenerateDraftAsMeCommand.ExecuteAsync(null);

        viewModel.DraftContent.Should().BeEmpty();
        viewModel.DraftErrorMessage.Should().Be("PastSelf_DraftEmpty");
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("A greeting", true)]
    public void GenerateDraft_WaitsForSomethingToWrite(string context, bool enabled)
    {
        // The key was live with an empty field and answered with an error; before that, the
        // request for a text was shown, and copied, as the draft.
        var viewModel = CreateViewModel();

        viewModel.DraftContext = context;

        viewModel.GenerateDraftAsMeCommand.CanExecute(null).Should().Be(enabled);
    }

    [Fact]
    public async Task CancelDraft_WhileTheDraftIsBeingWritten_StopsItAndKeepsNothing()
    {
        SetUpRecords(Profile(samples: 24), topics: []);
        var firstPieceShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetUpProvider(ct => PieceThenWait("Hi ", firstPieceShown, ct));
        var viewModel = CreateViewModel();
        viewModel.DraftContext = "A greeting";

        var generating = viewModel.GenerateDraftAsMeCommand.ExecuteAsync(null);
        await firstPieceShown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        viewModel.IsGeneratingDraft.Should().BeTrue();
        viewModel.DraftContent.Should().Be("Hi ", "the draft streams in as it is written");

        viewModel.CancelDraftCommand.Execute(null);
        await generating.WaitAsync(TimeSpan.FromSeconds(10));

        viewModel.DraftContent.Should().BeEmpty();
        viewModel.DraftStatus.Should().Be("PastSelf_DraftCancelled");
        viewModel.DraftErrorMessage.Should().BeEmpty();
        viewModel.IsGeneratingDraft.Should().BeFalse();
    }

    [Fact]
    public async Task GenerateDraftAsMe_WritesTheBoundPropertiesOnTheUiThread()
    {
        SetUpRecords(Profile(samples: 24), topics: [RemoteWork], stance: "I think that remote work is better for focus");
        SetUpProvider(_ => Pieces("Hi ", "there."));
        var viewModel = CreateViewModel();
        viewModel.DraftContext = "A note about remote work";

        using var ui = new SingleThreadSynchronizationContext();
        var offThreadWrites = new ConcurrentQueue<string>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (Environment.CurrentManagedThreadId != ui.ThreadId)
                offThreadWrites.Enqueue(e.PropertyName ?? "?");
        };

        await ui.RunAsync(() => viewModel.GenerateDraftAsMeCommand.ExecuteAsync(null));

        offThreadWrites.Should().BeEmpty("x:Bind rejects writes from other threads");
        viewModel.DraftContent.Should().Be("Hi there.");
    }

    private void SetUpRecords(VoiceProfileEntity? profile, IEnumerable<string> topics, string? stance = null)
    {
        _temporalIdentity.Setup(service => service.GetVoiceProfileAsync(It.IsAny<CancellationToken>())).ReturnsAsync(profile);
        _temporalIdentity.Setup(service => service.GetRecordedTopicsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(topics.Select(topic => Recorded(topic)).ToList());
        _temporalIdentity
            .Setup(service => service.GetPastSelfAsync(It.IsAny<string>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string topic, DateTime? _, CancellationToken _) => stance is null ? null : Stance(topic, stance));
        _temporalIdentity.Setup(service => service.GetRelevantInsightsAsync(It.IsAny<string[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
    }

    private void SetUpProvider(Func<CancellationToken, IAsyncEnumerable<string>> stream)
    {
        var provider = new Mock<IAiProvider>();
        provider.SetupGet(p => p.ProviderId).Returns("ollama");
        provider.SetupGet(p => p.DisplayName).Returns("Ollama");
        _ai.SetupGet(ai => ai.ActiveProvider).Returns(provider.Object);
        _ai.SetupGet(ai => ai.ActiveModelId).Returns("llama3.2");
        _ai.Setup(ai => ai.IsProviderAvailableAsync("ollama", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _ai.Setup(ai => ai.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<string?>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((IReadOnlyList<ChatMessage> _, string? instructions, ChatOptions? _, CancellationToken ct) =>
            {
                _instructions = instructions;
                return stream(ct);
            });
    }

    private static VoiceProfileEntity Profile(int samples) => new()
    {
        SampleCount = samples,
        AvgSentenceLength = 12,
        FormalityScore = 0.5,
    };

    private static PastSelfResponse Stance(string topic, string stance) => new()
    {
        Topic = topic,
        Stance = stance,
        EvidenceExcerpts = [],
        RelatedConversations = [],
        RelatedDocuments = [],
    };

    private static async IAsyncEnumerable<string> Pieces(params string[] pieces)
    {
        foreach (var piece in pieces)
        {
            await Task.Yield();
            yield return piece;
        }
    }

    private static async IAsyncEnumerable<string> PiecesThenFailure(string piece, Exception failure)
    {
        await Task.Yield();
        yield return piece;
        yield return await Task.FromException<string>(failure);
    }

    /// <summary>Yields one piece, reports once the page has taken it, then writes until cancelled.</summary>
    private static async IAsyncEnumerable<string> PieceThenWait(
        string piece, TaskCompletionSource shown, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Yield();
        yield return piece;
        shown.SetResult();
        await Task.Delay(Timeout.Infinite, ct);
    }
}
