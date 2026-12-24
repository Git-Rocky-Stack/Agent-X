using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// Five jobs on the vault, one at a time: summarize a document, list its key points, translate
/// pasted text, find duplicates, and suggest collections and tags. A job reports its state in one
/// place and leaves its result on its own tab. Nothing it finds is applied.
/// </summary>
public sealed partial class QuickActionsViewModel : ObservableObject
{
    private readonly ISummaryService _summaryService;
    private readonly IDuplicateDetectionService _duplicateDetectionService;
    private readonly IOrganizationSuggestionService _organizationSuggestionService;
    private readonly IDocumentService _documentService;
    private readonly IOperationsDrillInService _operationsDrillInService;
    private readonly ILogger _logger;
    private readonly ILocalizationService _localization;
    private long _readDocumentId;
    private CancellationTokenSource? _stop;

    [ObservableProperty] private int _selectedTabIndex;

    // -- What is running, and how it went ---------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SummarizeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExtractKeyPointsCommand))]
    [NotifyCanExecuteChangedFor(nameof(TranslateCommand))]
    [NotifyCanExecuteChangedFor(nameof(FindDuplicatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(FindNearDuplicatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(SuggestOrganizationCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    private bool _isProcessing;

    [ObservableProperty] private string _statusMessage = string.Empty;

    /// <summary>The word <see cref="StatusToneResolver"/> takes the lamp's colour from.</summary>
    [ObservableProperty] private string _status = string.Empty;

    // -- The document to summarize ----------------------------

    [ObservableProperty] private IReadOnlyList<QuickActionDocumentItem> _availableDocuments = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SummarizeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExtractKeyPointsCommand))]
    private QuickActionDocumentItem? _selectedDocument;

    /// <summary>Why the document cannot be summarized, or empty when it can.</summary>
    [ObservableProperty] private string _documentNotice = string.Empty;

    [ObservableProperty] private string _documentNoticeStatus = string.Empty;

    // -- The text to translate --------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TranslateCommand))]
    private string _translationInput = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TranslateCommand))]
    private QuickActionLanguageOption? _selectedLanguage;

    /// <summary>
    /// The languages Translate offers, named in the user's language. The translation itself is
    /// asked for by each language's English name.
    /// </summary>
    public IReadOnlyList<QuickActionLanguageOption> AvailableLanguages { get; }

    // -- Results ----------------------------------------------

    [ObservableProperty] private string _summaryResult = string.Empty;
    [ObservableProperty] private IReadOnlyList<string> _keyPoints = [];
    [ObservableProperty] private string _translationOutput = string.Empty;
    [ObservableProperty] private IReadOnlyList<QuickActionDuplicateGroupItem> _duplicateGroups = [];
    [ObservableProperty] private IReadOnlyList<QuickActionOrganizationItem> _suggestions = [];

    public NavigateHandler? NavigateRequested { get; set; }

    /// <param name="localization">Every text the page builds: status lines, labels and language names.</param>
    public QuickActionsViewModel(
        ISummaryService summaryService,
        IDuplicateDetectionService duplicateDetectionService,
        IOrganizationSuggestionService organizationSuggestionService,
        IDocumentService documentService,
        IOperationsDrillInService operationsDrillInService,
        ILogger logger,
        ILocalizationService localization)
    {
        _summaryService = summaryService ?? throw new ArgumentNullException(nameof(summaryService));
        _duplicateDetectionService = duplicateDetectionService ?? throw new ArgumentNullException(nameof(duplicateDetectionService));
        _organizationSuggestionService = organizationSuggestionService ?? throw new ArgumentNullException(nameof(organizationSuggestionService));
        _documentService = documentService ?? throw new ArgumentNullException(nameof(documentService));
        _operationsDrillInService = operationsDrillInService ?? throw new ArgumentNullException(nameof(operationsDrillInService));
        _logger = logger?.ForContext<QuickActionsViewModel>() ?? throw new ArgumentNullException(nameof(logger));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));

        AvailableLanguages =
        [
            new("Spanish", localization.GetString("QuickAct_LanguageSpanish")),
            new("French", localization.GetString("QuickAct_LanguageFrench")),
            new("German", localization.GetString("QuickAct_LanguageGerman")),
            new("Chinese", localization.GetString("QuickAct_LanguageChinese")),
            new("Japanese", localization.GetString("QuickAct_LanguageJapanese")),
            new("Korean", localization.GetString("QuickAct_LanguageKorean")),
            new("Portuguese", localization.GetString("QuickAct_LanguagePortuguese")),
            new("Italian", localization.GetString("QuickAct_LanguageItalian")),
            new("Russian", localization.GetString("QuickAct_LanguageRussian")),
            new("Arabic", localization.GetString("QuickAct_LanguageArabic"))
        ];
        SelectedLanguage = AvailableLanguages[0];
    }

    /// <summary>Reads the documents again on every visit, and keeps the one the user picked.</summary>
    public async Task InitializeAsync()
    {
        var pickedId = SelectedDocument?.Id;
        try
        {
            var documents = await _documentService.GetAllDocumentsAsync();
            AvailableDocuments = documents.Select(document => new QuickActionDocumentItem
            {
                Id = document.Id,
                FileName = document.FileName,
                IndexingStatus = document.IndexingStatus,
                DisplayLabel = $"{document.FileName} ({FileTypeHelper.GetLabel(document.FileType)}, {FormatHelper.FormatBytes(document.FileSizeBytes)})"
            }).ToList();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Quick Actions: failed to load the documents");
            AvailableDocuments = [];
            SelectedDocument = null;
            DocumentNotice = string.Empty;
            ShowStatus("failed", _localization.GetString("QuickAct_LoadDocumentsFailed"));
            return;
        }

        SelectedDocument = AvailableDocuments.FirstOrDefault(document => document.Id == pickedId)
                           ?? AvailableDocuments.FirstOrDefault(document => document.IsIndexed)
                           ?? AvailableDocuments.FirstOrDefault();
        UpdateDocumentNotice();
    }

    /// <summary>
    /// A summary and key points belong to the document they were read from. The list lets go of its
    /// selection while it is read again, so only another document takes them away.
    /// </summary>
    partial void OnSelectedDocumentChanged(QuickActionDocumentItem? value)
    {
        UpdateDocumentNotice();

        if (value is null || value.Id == _readDocumentId)
        {
            return;
        }

        _readDocumentId = value.Id;
        SummaryResult = string.Empty;
        KeyPoints = [];
        if (!IsProcessing)
        {
            ShowStatus(string.Empty, string.Empty);
        }
    }

    /// <summary>The report of a finished job belongs to the tab it ran on.</summary>
    partial void OnSelectedTabIndexChanged(int value)
    {
        if (!IsProcessing)
        {
            ShowStatus(string.Empty, string.Empty);
        }
    }

    private void UpdateDocumentNotice()
    {
        (DocumentNoticeStatus, DocumentNotice) = SelectedDocument switch
        {
            { IsIndexed: true } => (string.Empty, string.Empty),
            { IndexingStatus: "failed" } => ("failed", _localization.GetString("QuickAct_IndexingFailed")),
            { } document => (document.IndexingStatus, _localization.GetString("QuickAct_NotIndexed")),
            null when AvailableDocuments.Count == 0 => ("idle", _localization.GetString("QuickAct_NoDocuments")),
            null => (string.Empty, string.Empty)
        };
    }

    /// <summary>Opens the vault, at the document when there is one.</summary>
    public void OpenInVault(long documentId)
    {
        if (documentId > 0)
        {
            var name = AvailableDocuments.FirstOrDefault(document => document.Id == documentId)?.FileName ?? string.Empty;
            _operationsDrillInService.StageDocumentRequest(new OperationsDocumentDrillInRequest(
                documentId, _localization.GetString("QuickAct_DrillInSourceLabel", name)));
        }

        NavigateRequested?.Invoke("KnowledgeVault");
    }

    // -- Jobs -------------------------------------------------

    private bool CanRun() => !IsProcessing;

    private bool CanReadDocument() => CanRun() && SelectedDocument is { IsIndexed: true };

    private bool CanTranslate() => CanRun() && SelectedLanguage is not null && !string.IsNullOrWhiteSpace(TranslationInput);

    [RelayCommand(CanExecute = nameof(CanReadDocument))]
    private Task SummarizeAsync()
    {
        var document = SelectedDocument!;
        SummaryResult = string.Empty;

        return RunAsync(
            _localization.GetString("QuickAct_Summarizing", document.FileName),
            async ct =>
            {
                SummaryResult = await _summaryService.SummarizeDocumentAsync(document.Id, ct);
                return string.IsNullOrWhiteSpace(SummaryResult) ? _localization.GetString("QuickAct_NothingWritten") : string.Empty;
            },
            _localization.GetString("QuickAct_JobFailed"));
    }

    [RelayCommand(CanExecute = nameof(CanReadDocument))]
    private Task ExtractKeyPointsAsync()
    {
        var document = SelectedDocument!;
        KeyPoints = [];

        return RunAsync(
            _localization.GetString("QuickAct_Extracting", document.FileName),
            async ct =>
            {
                KeyPoints = await _summaryService.ExtractKeyPointsAsync(document.Id, ct);
                return KeyPoints.Count == 0 ? _localization.GetString("QuickAct_NothingWritten") : string.Empty;
            },
            _localization.GetString("QuickAct_JobFailed"));
    }

    [RelayCommand(CanExecute = nameof(CanTranslate))]
    private Task TranslateAsync()
    {
        var language = SelectedLanguage!;
        TranslationOutput = string.Empty;

        return RunAsync(
            _localization.GetString("QuickAct_Translating", language.DisplayName),
            async ct =>
            {
                TranslationOutput = await _summaryService.TranslateTextAsync(TranslationInput, language.PromptName, ct);
                return string.IsNullOrWhiteSpace(TranslationOutput) ? _localization.GetString("QuickAct_NothingWritten") : string.Empty;
            },
            _localization.GetString("QuickAct_JobFailed"));
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task FindDuplicatesAsync()
    {
        DuplicateGroups = [];

        return RunAsync(
            _localization.GetString("QuickAct_ScanningExact"),
            async ct =>
            {
                DuplicateGroups = (await _duplicateDetectionService.FindDuplicatesAsync(ct)).Select(BuildDuplicateGroup).ToList();
                return DuplicateGroups.Count == 0 ? _localization.GetString("QuickAct_NoExact") : string.Empty;
            },
            _localization.GetString("QuickAct_ScanFailed"));
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task FindNearDuplicatesAsync()
    {
        DuplicateGroups = [];

        return RunAsync(
            _localization.GetString("QuickAct_ScanningSemantic"),
            async ct =>
            {
                DuplicateGroups = (await _duplicateDetectionService.FindNearDuplicatesAsync(ct: ct)).Select(BuildDuplicateGroup).ToList();
                return DuplicateGroups.Count == 0 ? _localization.GetString("QuickAct_NoSemantic") : string.Empty;
            },
            _localization.GetString("QuickAct_ScanFailed"));
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task SuggestOrganizationAsync()
    {
        Suggestions = [];

        return RunAsync(
            _localization.GetString("QuickAct_Analyzing"),
            async ct =>
            {
                Suggestions = (await _organizationSuggestionService.SuggestOrganizationAsync(ct: ct)).Select(BuildSuggestion).ToList();
                return Suggestions.Count == 0 ? _localization.GetString("QuickAct_AllOrganized") : string.Empty;
            },
            _localization.GetString("QuickAct_JobFailed"));
    }

    /// <summary>Ends the running job. What it would have written is not kept.</summary>
    [RelayCommand(CanExecute = nameof(IsProcessing))]
    private void Stop() => _stop?.Cancel();

    /// <summary>Runs one job with its words on the lamp: at work, then what it could not do, or nothing.</summary>
    /// <param name="running">What is being done.</param>
    /// <param name="job">Does it, and returns a remark when there is no result to show.</param>
    /// <param name="failed">What to say when it fails. The reason goes to the log.</param>
    private async Task RunAsync(string running, Func<CancellationToken, Task<string>> job, string failed)
    {
        using var stop = new CancellationTokenSource();
        _stop = stop;
        IsProcessing = true;
        ShowStatus("running", running);

        try
        {
            ShowStatus("idle", await job(stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            ShowStatus("idle", _localization.GetString("QuickAct_Stopped"));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Quick Actions: {Job} failed", running);
            ShowStatus("failed", failed);
        }
        finally
        {
            _stop = null;
            IsProcessing = false;
        }
    }

    private void ShowStatus(string status, string message)
    {
        Status = status;
        StatusMessage = message;
    }

    // -- Rows -------------------------------------------------

    private QuickActionDuplicateGroupItem BuildDuplicateGroup(DuplicateGroup group)
    {
        var isSimilar = group.MatchKind == DuplicateMatchKind.Semantic;
        var closest = group.Documents.Max(document => document.Evidence?.Confidence) ?? 0;

        return new QuickActionDuplicateGroupItem
        {
            Title = isSimilar
                ? _localization.GetString("QuickAct_GroupSemantic", group.Documents.Count)
                : _localization.GetString("QuickAct_GroupExact", group.Documents.Count),
            Detail = isSimilar
                ? _localization.GetString("QuickAct_SimilarityUpTo", Figures.Percent(closest * 100))
                : _localization.GetString("QuickAct_SpaceTaken", FormatHelper.FormatBytes(group.WastedStorageBytes)),
            Documents = group.Documents.Select(document => new QuickActionDuplicateDocItem
            {
                DocumentId = document.DocumentId,
                FileName = document.FileName,
                Detail = _localization.GetString(
                    "QuickAct_DuplicateDetail",
                    FormatHelper.FormatBytes(document.FileSizeBytes),
                    FormatHelper.DateAndTime(document.ImportedAt)),
                Evidence = document.Evidence is { } evidence
                    ? _localization.GetString(
                        "QuickAct_Evidence", Figures.Percent(evidence.Confidence * 100), evidence.SupportingChunkCount)
                    : string.Empty
            }).ToList()
        };
    }

    private QuickActionOrganizationItem BuildSuggestion(OrganizationSuggestion suggestion) => new()
    {
        DocumentId = suggestion.DocumentId,
        FileName = suggestion.FileName,
        Collection = suggestion.SuggestedCollection,
        Tags = suggestion.SuggestedTags.Count > 0
            ? string.Join(", ", suggestion.SuggestedTags)
            : _localization.GetString("QuickAct_NoTagsSuggested"),
        Reasoning = suggestion.Reasoning,
        Confidence = _localization.GetString("QuickAct_Confidence", Figures.Percent(suggestion.Confidence * 100))
    };
}

/// <summary>A document the list offers.</summary>
public sealed class QuickActionDocumentItem
{
    public long Id { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string IndexingStatus { get; init; } = string.Empty;
    public string DisplayLabel { get; init; } = string.Empty;

    /// <summary>Only an indexed document has text to read.</summary>
    public bool IsIndexed => IndexingStatus.Equals("completed", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => DisplayLabel;
}

/// <summary>
/// A language Translate offers: the name the list shows, in the user's language, and the English
/// name the translation is asked for in.
/// </summary>
public sealed class QuickActionLanguageOption(string promptName, string displayName)
{
    /// <summary>The English name, as the translation prompt names the language.</summary>
    public string PromptName { get; } = promptName;

    /// <summary>The name shown in the language list.</summary>
    public string DisplayName { get; } = displayName;

    public override string ToString() => DisplayName;
}

/// <summary>Documents that are the same, or nearly.</summary>
public sealed class QuickActionDuplicateGroupItem
{
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public IReadOnlyList<QuickActionDuplicateDocItem> Documents { get; init; } = [];
}

/// <summary>One document in such a group. The first one of similar documents has no evidence: the others are compared with it.</summary>
public sealed class QuickActionDuplicateDocItem
{
    public long DocumentId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string Evidence { get; init; } = string.Empty;
}

/// <summary>Where the model would put a document that is in no collection.</summary>
public sealed class QuickActionOrganizationItem
{
    public long DocumentId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string Collection { get; init; } = string.Empty;

    /// <summary>The suggested tags, or the localized "No tags suggested".</summary>
    public string Tags { get; init; } = string.Empty;

    public string Reasoning { get; init; } = string.Empty;
    public string Confidence { get; init; } = string.Empty;
}
