using System.Globalization;
using System.Text;
using AgentX.App.Helpers;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.TemporalIdentity;
using AgentX.Core.Services.TemporalIdentity.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>The time a view is asked for.</summary>
public enum PastMoment
{
    FirstRecorded,
    WeekAgo,
    MonthAgo,
    YearAgo,
    OnDate,
}

/// <summary>
/// The Past Self page: the topics the user has stated a view on, what they thought about the picked
/// one at an earlier time, and drafts written the way they write.
/// </summary>
/// <remarks>
/// A view is found only under the wording it was recorded in, so the page lists the topics to pick
/// from. It used to ask for that wording in a search field, where a guess found nothing.
/// </remarks>
public partial class PastSelfViewModel : ObservableObject
{
    private readonly ITemporalIdentityService _temporalIdentity;
    private readonly IVoiceDraftService _voiceDraft;
    private readonly ILocalizationService _localization;

    /// <summary>Every recorded topic, whatever the filter.</summary>
    private IReadOnlyList<RecordedTopicItem> _allTopics = [];

    /// <summary>Counts the look-ups, so that the answer to an earlier one never replaces a later one's.</summary>
    private int _lookUps;

    /// <summary>Stops the draft being written; null while none is.</summary>
    private CancellationTokenSource? _draftCts;

    public PastSelfViewModel(
        ITemporalIdentityService temporalIdentity,
        IVoiceDraftService voiceDraft,
        ILocalizationService localization)
    {
        _temporalIdentity = temporalIdentity;
        _voiceDraft = voiceDraft;
        _localization = localization;
    }

    // --- Topics --------------------------------------------------------------------

    /// <summary>The recorded topics that match <see cref="TopicFilter"/>, the latest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTopics), nameof(HasNoTopics), nameof(HasNoMatch), nameof(AsksForATopic), nameof(TopicCount))]
    private IReadOnlyList<RecordedTopicItem> _topics = [];

    /// <summary>Words a topic has to contain to be listed.</summary>
    [ObservableProperty]
    private string _topicFilter = string.Empty;

    /// <summary>The row that is lit in the list. The list clears it when the filter hides that row.</summary>
    [ObservableProperty]
    private RecordedTopicItem? _selectedTopic;

    /// <summary>The topic the page answers for. It stays open while the filter hides its row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AsksForATopic))]
    private RecordedTopicItem? _openTopic;

    /// <summary>Why the topics are not listed; empty when they are.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoTopics))]
    private string _topicsError = string.Empty;

    /// <summary>The topics have been read at least once.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoTopics))]
    private bool _isLoaded;

    public bool HasTopics => _allTopics.Count > 0;

    public bool HasNoTopics => IsLoaded && !HasTopics && TopicsError.Length == 0;

    public bool HasNoMatch => HasTopics && Topics.Count == 0;

    public bool AsksForATopic => HasTopics && OpenTopic is null;

    public int TopicCount => _allTopics.Count;

    /// <summary>Reads the recorded topics and the measured writing style. An open topic stays open.</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            var topics = await _temporalIdentity.GetRecordedTopicsAsync();
            _allTopics = topics
                .Select(topic => new RecordedTopicItem(
                    topic.Topic,
                    topic.FirstRecordedAt,
                    topic.LastRecordedAt,
                    _localization.GetString("PastSelf_TopicRecorded", FormatHelper.TimeAgo(topic.LastRecordedAt))))
                .ToList();
            TopicsError = string.Empty;
            IsLoaded = true;
            ListTopics();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Past Self: the recorded topics could not be read");
            TopicsError = _localization.GetString("PastSelf_TopicsFailed");
        }

        await LoadVoiceProfileAsync();
    }

    partial void OnTopicFilterChanged(string value) => ListTopics();

    partial void OnSelectedTopicChanged(RecordedTopicItem? value)
    {
        if (value is null || value == OpenTopic)
        {
            return;
        }

        OpenTopic = value;
        _ = LookUpAsync();
    }

    private void ListTopics()
    {
        var words = TopicFilter.Trim();
        var open = OpenTopic?.Topic;
        Topics = words.Length == 0
            ? _allTopics
            : _allTopics.Where(topic => topic.Topic.Contains(words, StringComparison.CurrentCultureIgnoreCase)).ToList();
        SelectedTopic = open is null ? null : Topics.FirstOrDefault(topic => topic.Topic == open);
    }

    // --- The view held at a chosen time ----------------------------------------------

    [ObservableProperty]
    private PastMoment _moment = PastMoment.FirstRecorded;

    /// <summary>The day <see cref="PastMoment.OnDate"/> asks for; the whole day counts.</summary>
    [ObservableProperty]
    private DateTimeOffset? _momentDate = DateTimeOffset.Now;

    /// <summary>What was recorded on the open topic by the chosen time; null when nothing was.</summary>
    [ObservableProperty]
    private PastAnswer? _answer;

    /// <summary>Says that nothing was recorded by the chosen time, and since when there is a view.</summary>
    [ObservableProperty]
    private string _nothingThen = string.Empty;

    /// <summary>Saved insights on the open topic.</summary>
    [ObservableProperty]
    private IReadOnlyList<InsightItem> _insights = [];

    [ObservableProperty]
    private string _lookUpError = string.Empty;

    partial void OnMomentChanged(PastMoment value) => _ = LookUpAsync();

    partial void OnMomentDateChanged(DateTimeOffset? value)
    {
        if (Moment == PastMoment.OnDate)
        {
            _ = LookUpAsync();
        }
    }

    /// <summary>Answers for the open topic at the chosen time. Without an open topic there is nothing to answer.</summary>
    public async Task LookUpAsync()
    {
        if (OpenTopic is not { } topic)
        {
            return;
        }

        var lookUp = ++_lookUps;
        try
        {
            var then = await _temporalIdentity.GetPastSelfAsync(topic.Topic, TimeOf(Moment));
            var insights = await _temporalIdentity.GetInsightsOnTopicAsync(topic.Topic);
            if (lookUp != _lookUps)
            {
                return;
            }

            LookUpError = string.Empty;
            Answer = then is null ? null : Describe(topic, then);
            NothingThen = then is null
                ? _localization.GetString("PastSelf_NothingThen", FormatDate(topic.FirstRecordedAt))
                : string.Empty;
            Insights = insights
                .Select(insight => new InsightItem(insight.Insight, FormatHelper.TimeAgo(insight.OriginalDate)))
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Past Self: a recorded view could not be read");
            if (lookUp != _lookUps)
            {
                return;
            }

            Answer = null;
            NothingThen = string.Empty;
            Insights = [];
            LookUpError = _localization.GetString("PastSelf_LookUpFailed");
        }
    }

    private PastAnswer Describe(RecordedTopicItem topic, PastSelfResponse then)
    {
        // The view changed after the chosen time, so today's is shown under it.
        var hasChanged = then.HasEvolved && !string.IsNullOrWhiteSpace(then.CurrentStance);
        return new PastAnswer
        {
            Stance = then.Stance,
            CurrentStance = hasChanged ? then.CurrentStance! : string.Empty,
            CurrentStanceLabel = hasChanged && then.StanceChangedAt is { } changedAt
                ? _localization.GetString("PastSelf_ViewSince", FormatDate(changedAt))
                : string.Empty,
            FirstRecorded = FormatDate(topic.FirstRecordedAt),
            LastRecorded = FormatDate(topic.LastRecordedAt),
            Confidence = Figures.Percent(then.Confidence * 100),
            Evidence = then.EvidenceExcerpts,
            Conversations = then.RelatedConversations,
            Documents = then.RelatedDocuments,
        };
    }

    /// <summary>The time a choice stands for, in UTC as the records are kept; null asks for the first view.</summary>
    private DateTime? TimeOf(PastMoment moment) => moment switch
    {
        PastMoment.WeekAgo => DateTime.UtcNow.AddDays(-7),
        PastMoment.MonthAgo => DateTime.UtcNow.AddMonths(-1),
        PastMoment.YearAgo => DateTime.UtcNow.AddYears(-1),
        PastMoment.OnDate => (MomentDate ?? DateTimeOffset.Now).Date.AddDays(1).AddTicks(-1).ToUniversalTime(),
        _ => null,
    };

    /// <summary>A recorded time as the user's short date. Records are kept in UTC.</summary>
    private static string FormatDate(DateTime recordedAt) =>
        DateTime.SpecifyKind(recordedAt, DateTimeKind.Utc).ToLocalTime().ToString("d", CultureInfo.CurrentCulture);

    // --- The writing style -----------------------------------------------------------

    /// <summary>The writing style measured from the user's messages; null when none is.</summary>
    [ObservableProperty]
    private VoiceProfileDisplay? _voiceProfile;

    /// <summary>Why no writing style is shown; empty when one is.</summary>
    [ObservableProperty]
    private string _voiceNote = string.Empty;

    private async Task LoadVoiceProfileAsync()
    {
        try
        {
            ShowVoiceProfile(await _temporalIdentity.GetVoiceProfileAsync());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Past Self: the writing style could not be read");
            VoiceProfile = null;
            VoiceNote = _localization.GetString("PastSelf_VoiceProfileFailed");
        }
    }

    /// <summary>
    /// Shows a measured style, or says that nothing has been measured. Figures without a sample
    /// behind them would read as measurements of the user's writing.
    /// </summary>
    private void ShowVoiceProfile(VoiceProfileEntity? profile)
    {
        if (profile is not { SampleCount: > 0 })
        {
            VoiceProfile = null;
            VoiceNote = _localization.GetString("PastSelf_NoStyleYet");
            return;
        }

        VoiceNote = string.Empty;
        VoiceProfile = new VoiceProfileDisplay(
            Figures.Grouped(profile.SampleCount),
            profile.AvgSentenceLength.ToString("0.#", CultureInfo.CurrentCulture),
            profile.FormalityScore switch
            {
                < 0.3 => _localization.GetString("PastSelf_StyleCasual"),
                < 0.6 => _localization.GetString("PastSelf_StyleBalanced"),
                _ => _localization.GetString("PastSelf_StyleFormal"),
            });
    }

    // --- Draft as Me -----------------------------------------------------------------

    /// <summary>What to write. Without it there is nothing to generate.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateDraftAsMeCommand))]
    private string _draftContext = string.Empty;

    [ObservableProperty]
    private string _draftGoal = string.Empty;

    /// <summary>Whose views the draft follows: 0 today's, 1 a week, 2 a month, 3 a year ago.</summary>
    [ObservableProperty]
    private int _draftMoment;

    /// <summary>The draft; it fills in as the AI provider writes it. Empty when there is none.</summary>
    [ObservableProperty]
    private string _draftContent = string.Empty;

    [ObservableProperty]
    private bool _isGeneratingDraft;

    /// <summary>Why no draft was written (no AI provider, a provider error), or empty.</summary>
    [ObservableProperty]
    private string _draftErrorMessage = string.Empty;

    /// <summary>A neutral note about the last draft request, such as that it was cancelled.</summary>
    [ObservableProperty]
    private string _draftStatus = string.Empty;

    /// <summary>What the draft on the page was written from: the model, the voice, the views used.</summary>
    [ObservableProperty]
    private string _draftBasis = string.Empty;

    /// <summary>
    /// Has the active AI provider write the draft in the user's voice, guided by the measured
    /// writing style and by the views held at the time chosen beside it. The draft streams in as it
    /// is written and can be cancelled. Without a provider, or when the provider fails, the page
    /// says so and shows no draft.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanGenerateDraft))]
    public async Task GenerateDraftAsMeAsync()
    {
        DraftStatus = string.Empty;
        DraftErrorMessage = string.Empty;
        DraftContent = string.Empty;
        DraftBasis = string.Empty;
        IsGeneratingDraft = true;
        var cts = new CancellationTokenSource();
        _draftCts = cts;

        try
        {
            var at = DraftMoment <= 0 ? null : TimeOf((PastMoment)DraftMoment);
            var draft = await _voiceDraft.StartDraftAsync(new VoiceDraftRequest(DraftContext, DraftGoal, at), cts.Token);
            if (draft is null)
            {
                DraftErrorMessage = _localization.GetString("PastSelf_DraftNoProvider");
                return;
            }

            // Continues on the UI thread, so each piece is shown as it arrives.
            var written = new StringBuilder();
            await foreach (var piece in draft.Text.WithCancellation(cts.Token))
            {
                written.Append(piece);
                DraftContent = written.ToString();
            }

            DraftContent = written.ToString().Trim();
            if (DraftContent.Length == 0)
            {
                DraftErrorMessage = _localization.GetString("PastSelf_DraftEmpty");
                return;
            }

            DraftBasis = DescribeBasis(draft.Basis);
            ShowVoiceProfile(draft.Basis.VoiceProfile);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            DraftContent = string.Empty;
            DraftStatus = _localization.GetString("PastSelf_DraftCancelled");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Draft as Me: the AI provider could not write the draft");
            DraftContent = string.Empty;
            DraftErrorMessage = _localization.GetString("PastSelf_DraftFailed");
        }
        finally
        {
            if (ReferenceEquals(_draftCts, cts))
            {
                _draftCts = null;
            }

            cts.Dispose();
            IsGeneratingDraft = false;
        }
    }

    private bool CanGenerateDraft() => !string.IsNullOrWhiteSpace(DraftContext);

    /// <summary>Stops the draft being written; none of it is kept.</summary>
    [RelayCommand]
    public void CancelDraft()
    {
        try
        {
            _draftCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The draft finished meanwhile.
        }
    }

    /// <summary>
    /// One line each for the model that wrote the draft, the voice it followed, the views it
    /// used (as of when) and the insights, so the draft never reads as more than it is.
    /// </summary>
    private string DescribeBasis(VoiceDraftBasis basis)
    {
        var asOf = FormatDate(basis.AsOf);
        var topics = string.Join("; ", basis.Views.Select(view => view.Topic));

        var lines = new List<string>
        {
            _localization.GetString("PastSelf_DraftBasisModel", basis.WrittenBy),
            basis.VoiceProfile is { SampleCount: > 0 }
                ? _localization.GetString("PastSelf_DraftBasisVoice")
                : _localization.GetString("PastSelf_DraftBasisNoVoice"),
            basis.Views.Count > 0
                ? _localization.GetString("PastSelf_DraftBasisViews", asOf, topics)
                : _localization.GetString("PastSelf_DraftBasisNoViews", asOf),
        };

        if (basis.Insights.Count > 0)
        {
            lines.Add(_localization.GetString("PastSelf_DraftBasisInsights", basis.Insights.Count));
        }

        return string.Join("\n", lines);
    }
}

/// <summary>A topic in the list: the wording it was recorded under, and when.</summary>
/// <param name="Topic">The recorded wording.</param>
/// <param name="FirstRecordedAt">When the first view was recorded, in UTC.</param>
/// <param name="LastRecordedAt">When the latest view was recorded, in UTC.</param>
/// <param name="Recorded">When the latest view was recorded, in the user's language.</param>
public sealed record RecordedTopicItem(string Topic, DateTime FirstRecordedAt, DateTime LastRecordedAt, string Recorded)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Topic}, {Recorded}";
}

/// <summary>What was recorded on a topic by the chosen time, as the page shows it.</summary>
public sealed class PastAnswer
{
    public required string Stance { get; init; }

    /// <summary>Today's view when it changed after the chosen time; otherwise empty.</summary>
    public required string CurrentStance { get; init; }

    /// <summary>Since when <see cref="CurrentStance"/> has been held.</summary>
    public required string CurrentStanceLabel { get; init; }

    public required string FirstRecorded { get; init; }

    public required string LastRecorded { get; init; }

    public required string Confidence { get; init; }

    public required IReadOnlyList<string> Evidence { get; init; }

    public required IReadOnlyList<string> Conversations { get; init; }

    public required IReadOnlyList<string> Documents { get; init; }

    public bool HasChanged => CurrentStance.Length > 0;

    public bool HasEvidence => Evidence.Count > 0;

    public bool HasConversations => Conversations.Count > 0;

    public bool HasDocuments => Documents.Count > 0;
}

/// <summary>A saved insight on the open topic, and how long ago it was saved.</summary>
public sealed record InsightItem(string Text, string Saved);

/// <summary>The measured writing style, formatted.</summary>
/// <param name="Messages">How many messages it was measured from.</param>
/// <param name="WordsPerSentence">The average sentence length, to one decimal.</param>
/// <param name="Style">Casual, balanced or formal.</param>
public sealed record VoiceProfileDisplay(string Messages, string WordsPerSentence, string Style);
