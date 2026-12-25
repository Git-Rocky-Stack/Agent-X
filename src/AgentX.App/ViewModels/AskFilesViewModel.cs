using System.Collections.ObjectModel;
using System.Globalization;
using AgentX.App.Helpers;
using AgentX.Core.Documents;
using AgentX.Core.Search;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// Ask Your Files: a question goes through the RAG pipeline, the answer streams in, and the
/// passages it cites are listed beside it.
/// </summary>
public partial class AskFilesViewModel : ObservableObject
{
    private readonly IRagPipeline _ragPipeline;
    private readonly IDocumentService _documentService;
    private readonly ILogger _logger;
    private readonly ILocalizationService _localization;

    // -- The question -----------------------------------------
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    private string _questionText = string.Empty;

    [ObservableProperty] private bool _isGenerating;

    // -- The conversation -------------------------------------
    [ObservableProperty] private bool _showEmptyState = true;

    // -- What can be asked ------------------------------------
    [ObservableProperty] private string _indexStatusMessage = string.Empty;

    /// <summary>True when nothing can be searched yet, so there is nothing to ask about.</summary>
    [ObservableProperty] private bool _needsDocuments;

    // -- The sources of the last answer -----------------------
    [ObservableProperty] private bool _hasCitations;

    /// <summary>What stands in place of the sources while there are none.</summary>
    [ObservableProperty] private string _sourcesNote;

    /// <summary>Why a source could not be shown in its folder.</summary>
    [ObservableProperty] private string _sourceError = string.Empty;

    public ObservableCollection<AskFilesMessage> Messages { get; } = new();
    public ObservableCollection<CitationItem> ActiveCitations { get; } = new();

    /// <summary>The collections the questions are about.</summary>
    public ScopePicker Scope { get; }

    public AskFilesViewModel(
        IRagPipeline ragPipeline,
        IDocumentService documentService,
        ICollectionService collectionService,
        IActiveProfileService activeProfile,
        ILogger logger,
        ILocalizationService localization)
    {
        _ragPipeline = ragPipeline;
        _documentService = documentService;
        _logger = logger;
        _localization = localization;
        _sourcesNote = localization.GetString("AskFiles_SourcesNote");
        Scope = new ScopePicker(collectionService, activeProfile, localization);
    }

    public async Task InitializeAsync()
    {
        await Scope.LoadAsync();
        await LoadIndexStatusAsync();
    }

    // -- Commands ---------------------------------------------

    private bool CanAsk => !string.IsNullOrWhiteSpace(QuestionText);

    /// <summary>
    /// Asks the question. The answer streams into the conversation; its sources follow when it
    /// is complete.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAsk), IncludeCancelCommand = true)]
    private async Task AskAsync(CancellationToken ct)
    {
        var question = QuestionText.Trim();
        QuestionText = string.Empty;
        ShowEmptyState = false;
        IsGenerating = true;
        ShowSources([], _localization.GetString("AskFiles_SourcesNote"));

        var answer = new AskFilesMessage { IsStreaming = true };
        Messages.Add(new AskFilesMessage { IsUser = true, Content = question });
        Messages.Add(answer);

        // The pipeline streams tokens from a thread-pool thread (its loop awaits with
        // ConfigureAwait(false)), but Content is bound to the view and must only change on
        // the UI thread. Tokens are marshalled back to the context the question was asked on.
        var uiContext = SynchronizationContext.Current;

        try
        {
            var response = await _ragPipeline.AskAsync(
                question,
                collections: Scope.Collections,
                onToken: token => AppendToken(answer, token, uiContext),
                ct: ct);
            var citations = await DescribeAsync(response.Citations);

            // The conversation can be cleared while the last lines are being read.
            ct.ThrowIfCancellationRequested();

            answer.Content = response.AnswerText;
            answer.Citations = citations;
            ShowSources(citations, _localization.GetString("AskFiles_SourcesNone"));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.Information("An answer was stopped by the user");
            answer.WasStopped = answer.Content.Length > 0;
            if (!answer.WasStopped)
            {
                answer.Content = _localization.GetString("Chat_StoppedEmpty");
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to answer the question: {Question}", question);
            answer.EndWith(_localization.GetString("AskFiles_AnswerFailed"));
        }
        finally
        {
            answer.IsStreaming = false;
            IsGenerating = false;
        }
    }

    [RelayCommand]
    private void ClearConversation()
    {
        AskCommand.Cancel();
        Messages.Clear();
        ShowSources([], _localization.GetString("AskFiles_SourcesNote"));
        ShowEmptyState = true;
    }

    /// <summary>Shows a source's file in its folder, or says that it is gone.</summary>
    [RelayCommand]
    private void ShowSource(string filePath) =>
        SourceError = FileExplorer.Show(filePath) ? string.Empty : _localization.GetString("OriginalFileMissing");

    // -- Helpers ----------------------------------------------

    /// <summary>
    /// Appends a streamed token on the UI thread. Posts to <paramref name="uiContext"/> when
    /// called from another thread; posts run in order, and before the continuation that
    /// replaces the content with the final answer, which is posted after the last token.
    /// </summary>
    private static void AppendToken(AskFilesMessage message, string token, SynchronizationContext? uiContext)
    {
        if (uiContext is null || ReferenceEquals(SynchronizationContext.Current, uiContext))
        {
            message.Content += token;
            return;
        }

        uiContext.Post(_ => message.Content += token, null);
    }

    private void ShowSources(IReadOnlyList<CitationItem> citations, string noteWithoutAny)
    {
        SourceError = string.Empty;
        SourcesNote = noteWithoutAny;
        ActiveCitations.Clear();
        foreach (var citation in citations)
        {
            ActiveCitations.Add(citation);
        }

        HasCitations = ActiveCitations.Count > 0;
    }

    private async Task<IReadOnlyList<CitationItem>> DescribeAsync(IEnumerable<Citation> citations)
    {
        var items = new List<CitationItem>();
        foreach (var citation in citations)
        {
            var title = $"[{citation.Number}] {citation.FileName}";
            items.Add(new CitationItem
            {
                Title = title,
                Label = citation.PageNumber is { } page
                    ? _localization.GetString("AskFiles_CitationLabelWithPage", citation.Number, citation.FileName, page)
                    : title,
                Page = citation.PageNumber is { } number
                    ? _localization.GetString("AskFiles_SourcePage", number)
                    : string.Empty,
                Excerpt = citation.Excerpt,
                FilePath = citation.FilePath.Length > 0
                    ? citation.FilePath
                    : await GetFilePathForDocumentAsync(citation.DocumentId)
            });
        }

        return items;
    }

    private async Task LoadIndexStatusAsync()
    {
        try
        {
            var passages = await _ragPipeline.GetIndexedChunkCountAsync();
            IndexStatusMessage = passages > 0
                ? _localization.GetString("AskFiles_PassagesReady", Figures.Grouped(passages))
                : await _documentService.GetTotalDocumentCountAsync() > 0
                    ? _localization.GetString("AskFiles_NothingReady")
                    : _localization.GetString("AskFiles_NoDocuments");
            NeedsDocuments = passages == 0;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to read how much can be searched");
            IndexStatusMessage = _localization.GetString("AskFiles_StatusUnavailable");
            NeedsDocuments = false;
        }
    }

    /// <summary>
    /// Resolves a citation's file path when the answer did not carry one.
    /// <para>
    /// This runs inside the answer pipeline on the UI thread. Blocking on the lookup
    /// (Task.Wait / Task.Result) risks deadlocking against the UI SynchronizationContext,
    /// so the call stays awaited.
    /// </para>
    /// </summary>
    private async Task<string> GetFilePathForDocumentAsync(long documentId)
    {
        try
        {
            var document = await _documentService.GetDocumentAsync(documentId).ConfigureAwait(true);
            return document?.FilePath ?? string.Empty;
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not resolve a file path for document {DocumentId}", documentId);
            return string.Empty;
        }
    }
}

/// <summary>A question or an answer in the conversation.</summary>
public partial class AskFilesMessage : ObservableObject
{
    public bool IsUser { get; init; }
    public bool IsAssistant => !IsUser;
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContentSegments))]
    private string _content = string.Empty;

    [ObservableProperty] private bool _isStreaming;

    /// <summary>Whether the user stopped this answer before it was complete.</summary>
    [ObservableProperty] private bool _wasStopped;

    /// <summary>
    /// Sources of the answer. Assigned when the answer completes, after the message is
    /// already on screen, so it notifies the lines bound to it.
    /// </summary>
    [ObservableProperty] private IReadOnlyList<CitationItem> _citations = [];

    /// <summary>The answer's text as headings, lists, code and paragraphs.</summary>
    public List<MarkdownSegment> ContentSegments => MarkdownParser.Parse(Content);

    /// <summary>The time of day the message was sent, in the user's short time format.</summary>
    public string FormattedTime => Timestamp.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);

    /// <summary>Says why the answer ends here, under what has arrived of it.</summary>
    public void EndWith(string reason) =>
        Content = Content.Length > 0 ? $"{Content}\n\n{reason}" : reason;
}

/// <summary>A passage an answer cites, in the words the page shows.</summary>
public sealed class CitationItem
{
    /// <summary>The number the answer cites it by and its document, for example "[1] report.pdf".</summary>
    public required string Title { get; init; }

    /// <summary>The same with its page, for the line under the answer: "[1] report.pdf, p.12".</summary>
    public required string Label { get; init; }

    /// <summary>"Page 12", or empty when the format has no pages.</summary>
    public required string Page { get; init; }

    public required string Excerpt { get; init; }
    public required string FilePath { get; init; }
}
