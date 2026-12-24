using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Core.Services.Localization;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class QuickActionsViewModelTests
{
    private readonly Mock<ISummaryService> _summaryService = new();
    private readonly Mock<IDuplicateDetectionService> _duplicateDetectionService = new();
    private readonly Mock<IOrganizationSuggestionService> _organizationSuggestionService = new();
    private readonly Mock<IDocumentService> _documentService = new();
    private readonly Mock<IOperationsDrillInService> _operationsDrillInService = new();

    public QuickActionsViewModelTests() => GivenDocuments(Indexed(101, "Board Brief.pdf"), Document(102, "Intake.msg", "pending"));

    // -- The document -----------------------------------------

    [Fact]
    public async Task InitializeAsync_PicksTheFirstDocumentThatCanBeRead()
    {
        GivenDocuments(Document(1, "Waiting.md", "pending"), Indexed(2, "Ready.md"));
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.SelectedDocument!.Id.Should().Be(2);
        viewModel.DocumentNotice.Should().BeEmpty();
        viewModel.StatusMessage.Should().BeEmpty("nothing has been done yet, so there is nothing to report");
        viewModel.SummarizeCommand.CanExecute(null).Should().BeTrue();
        viewModel.ExtractKeyPointsCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task InitializeAsync_OnTheNextVisit_KeepsTheDocumentTheUserPicked()
    {
        GivenDocuments(Indexed(1, "One.md"), Indexed(2, "Two.md"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.SelectedDocument = viewModel.AvailableDocuments.Single(document => document.Id == 2);

        await viewModel.InitializeAsync();

        viewModel.SelectedDocument!.Id.Should().Be(2);
    }

    [Fact]
    public async Task InitializeAsync_WithAnEmptyVault_SaysSo_AndOffersNoReading()
    {
        GivenDocuments();
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.DocumentNotice.Should().Be("The vault has no documents yet.");
        viewModel.SummarizeCommand.CanExecute(null).Should().BeFalse();
        viewModel.FindDuplicatesCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task InitializeAsync_WhenTheDocumentsCannotBeRead_DoesNotCallTheVaultEmpty()
    {
        SetupDocuments().ThrowsAsync(new InvalidOperationException("database is locked"));
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.DocumentNotice.Should().BeEmpty();
        viewModel.Status.Should().Be("failed");
        viewModel.StatusMessage.Should().Be("The documents could not be read. Open this page again to retry.");
    }

    [Theory]
    [InlineData("pending", "This document is not indexed yet. Index it first, then try again.")]
    [InlineData("processing", "This document is not indexed yet. Index it first, then try again.")]
    [InlineData("failed", "Indexing this document failed. Check it in the vault.")]
    public async Task ADocumentThatIsNotIndexed_CannotBeRead_AndThePageSaysWhy(string indexingStatus, string notice)
    {
        GivenDocuments(Document(102, "Intake.msg", indexingStatus));
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.DocumentNotice.Should().Be(notice);
        viewModel.DocumentNoticeStatus.Should().Be(indexingStatus);
        viewModel.SummarizeCommand.CanExecute(null).Should().BeFalse();
        viewModel.ExtractKeyPointsCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task OpenInVault_OpensTheVaultAtTheDocument()
    {
        var viewModel = CreateViewModel();
        var pages = new List<string>();
        viewModel.NavigateRequested = (page, _) => pages.Add(page);
        await viewModel.InitializeAsync();

        viewModel.OpenInVault(102);

        _operationsDrillInService.Verify(service => service.StageDocumentRequest(
            It.Is<OperationsDocumentDrillInRequest>(request =>
                request.DocumentId == 102 &&
                request.SourceLabel == "Opened from Quick Actions: Intake.msg")), Times.Once);
        pages.Should().Equal("KnowledgeVault");
    }

    [Fact]
    public void OpenInVault_WithoutADocument_JustOpensTheVault()
    {
        var viewModel = CreateViewModel();
        var pages = new List<string>();
        viewModel.NavigateRequested = (page, _) => pages.Add(page);

        viewModel.OpenInVault(0);

        _operationsDrillInService.VerifyNoOtherCalls();
        pages.Should().Equal("KnowledgeVault");
    }

    // -- Jobs -------------------------------------------------

    [Fact]
    public async Task Summarize_ShowsTheSummary_AndTheLampGoesOut()
    {
        _summaryService.Setup(service => service.SummarizeDocumentAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync("Board brief summary");
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        await viewModel.SummarizeCommand.ExecuteAsync(null);

        viewModel.SummaryResult.Should().Be("Board brief summary");
        viewModel.StatusMessage.Should().BeEmpty("the summary itself is the report");
        viewModel.IsProcessing.Should().BeFalse();
    }

    [Fact]
    public async Task WhileAJobRuns_TheLampNamesIt_AndNoOtherJobStarts()
    {
        var answer = new TaskCompletionSource<string>();
        _summaryService.Setup(service => service.SummarizeDocumentAsync(101, It.IsAny<CancellationToken>()))
            .Returns(answer.Task);
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.TranslationInput = "Hello";

        var running = viewModel.SummarizeCommand.ExecuteAsync(null);

        viewModel.Status.Should().Be("running");
        viewModel.StatusMessage.Should().Be("Summarizing Board Brief.pdf");
        viewModel.TranslateCommand.CanExecute(null).Should().BeFalse();
        viewModel.FindDuplicatesCommand.CanExecute(null).Should().BeFalse();
        viewModel.SuggestOrganizationCommand.CanExecute(null).Should().BeFalse();

        viewModel.SelectedTabIndex = 3;
        viewModel.StatusMessage.Should().Be("Summarizing Board Brief.pdf", "the job goes on when the user looks at another tab");

        answer.SetResult("Done");
        await running;
        viewModel.TranslateCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task AJobThatFails_SaysWhatToCheck_AndLeavesNoOldResult()
    {
        _summaryService.SetupSequence(service => service.ExtractKeyPointsAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync(["Point A", "Point B"])
            .ThrowsAsync(new HttpRequestException("connection refused"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await viewModel.ExtractKeyPointsCommand.ExecuteAsync(null);
        viewModel.KeyPoints.Should().Equal("Point A", "Point B");

        await viewModel.ExtractKeyPointsCommand.ExecuteAsync(null);

        viewModel.KeyPoints.Should().BeEmpty();
        viewModel.Status.Should().Be("failed");
        viewModel.StatusMessage.Should().Be("This could not be finished. Check that an AI model is connected. The log has the details.");
        viewModel.IsProcessing.Should().BeFalse();
    }

    [Fact]
    public async Task ASummary_StaysOnTheNextVisit_AndGoesWhenAnotherDocumentIsPicked()
    {
        _summaryService.Setup(service => service.SummarizeDocumentAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync("Board brief summary");
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await viewModel.SummarizeCommand.ExecuteAsync(null);

        viewModel.SelectedDocument = null;
        await viewModel.InitializeAsync();
        viewModel.SummaryResult.Should().Be("Board brief summary");

        viewModel.SelectedDocument = viewModel.AvailableDocuments.Single(document => document.Id == 102);
        viewModel.SummaryResult.Should().BeEmpty("it was not read from this document");
    }

    [Fact]
    public async Task Stop_EndsTheRunningJob_AndIsNoFailure()
    {
        _summaryService.Setup(service => service.SummarizeDocumentAsync(101, It.IsAny<CancellationToken>()))
            .Returns(async (long _, CancellationToken ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return "never written";
            });
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.StopCommand.CanExecute(null).Should().BeFalse("nothing runs yet");

        var summary = viewModel.SummarizeCommand.ExecuteAsync(null);
        viewModel.StopCommand.CanExecute(null).Should().BeTrue();
        viewModel.StopCommand.Execute(null);
        await summary;

        viewModel.StatusMessage.Should().Be("Stopped.");
        viewModel.Status.Should().Be("idle");
        viewModel.SummaryResult.Should().BeEmpty();
        viewModel.IsProcessing.Should().BeFalse();
    }

    [Fact]
    public async Task AnEmptyAnswer_IsReported()
    {
        _summaryService.Setup(service => service.SummarizeDocumentAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync("  ");
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        await viewModel.SummarizeCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().Be("The AI model returned an empty answer. Try again.");
    }

    [Fact]
    public async Task OpeningAnotherTab_TakesTheReportAway_ButKeepsTheResult()
    {
        _duplicateDetectionService.Setup(service => service.FindDuplicatesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _summaryService.Setup(service => service.SummarizeDocumentAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync("Board brief summary");
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await viewModel.SummarizeCommand.ExecuteAsync(null);
        viewModel.SelectedTabIndex = 3;
        await viewModel.FindDuplicatesCommand.ExecuteAsync(null);
        viewModel.StatusMessage.Should().Be("No file is in the vault twice.");

        viewModel.SelectedTabIndex = 0;

        viewModel.StatusMessage.Should().BeEmpty();
        viewModel.SummaryResult.Should().Be("Board brief summary");
    }

    [Fact]
    public async Task Translate_ListsLanguagesInTheUsersLanguage_AndAsksForTheEnglishName()
    {
        _summaryService.Setup(service => service.TranslateTextAsync("Hallo", "French", It.IsAny<CancellationToken>()))
            .ReturnsAsync("Bonjour");
        var viewModel = CreateViewModel(ReswLocalization.For("de"));
        viewModel.AvailableLanguages.Select(language => language.DisplayName)
            .Should().Contain(["Spanisch", "Französisch", "Japanisch"]);
        viewModel.TranslateCommand.CanExecute(null).Should().BeFalse("there is no text yet");

        viewModel.TranslationInput = "Hallo";
        viewModel.SelectedLanguage = viewModel.AvailableLanguages.Single(language => language.PromptName == "French");
        await viewModel.TranslateCommand.ExecuteAsync(null);

        viewModel.TranslationOutput.Should().Be("Bonjour");
        viewModel.SelectedLanguage.ToString().Should().Be("Französisch", "the list shows the item's text");
    }

    // -- Rows -------------------------------------------------

    [Fact]
    public async Task IdenticalFiles_ShowTheSpaceTheCopiesTake()
    {
        _duplicateDetectionService.Setup(service => service.FindDuplicatesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Group(DuplicateMatchKind.Exact, evidence: null)]);
        var viewModel = CreateViewModel();

        await viewModel.FindDuplicatesCommand.ExecuteAsync(null);

        var shown = viewModel.DuplicateGroups.Should().ContainSingle().Subject;
        shown.Title.Should().Be("Identical files: 2");
        shown.Detail.Should().StartWith("Space taken by copies: 1");
        shown.Documents.Should().OnlyContain(document => document.Evidence.Length == 0);
    }

    [Fact]
    public async Task SimilarDocuments_ShowHowCloseTheyAre_InTheUsersLanguage_WithLocalImportTimes()
    {
        var evidence = new DuplicateEvidence { Confidence = 0.91, SupportingChunkCount = 3 };
        var group = Group(DuplicateMatchKind.Semantic, evidence);
        _duplicateDetectionService.Setup(service => service.FindNearDuplicatesAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([group]);
        var viewModel = CreateViewModel(ReswLocalization.For("es"));

        await viewModel.FindNearDuplicatesCommand.ExecuteAsync(null);

        var shown = viewModel.DuplicateGroups.Should().ContainSingle().Subject;
        shown.Title.Should().Be("Documentos similares: 2");
        shown.Detail.Should().Be($"Similitud: hasta {Figures.Percent(91)}");
        shown.Documents[0].Evidence.Should().BeEmpty();
        shown.Documents[1].Evidence.Should().Be($"Similitud: {Figures.Percent(91)}, pasajes coincidentes: 3");
        shown.Documents[1].Detail.Should().EndWith(FormatHelper.DateAndTime(group.Documents[1].ImportedAt));
    }

    [Fact]
    public async Task ASuggestion_ShowsItsTagsAndConfidence()
    {
        _organizationSuggestionService.Setup(service => service.SuggestOrganizationAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new OrganizationSuggestion { DocumentId = 1, FileName = "a.md", SuggestedCollection = "Finance", SuggestedTags = ["q3", "board"], Confidence = 0.8f },
                new OrganizationSuggestion { DocumentId = 2, FileName = "b.md", SuggestedCollection = "Legal", Confidence = 0.4f }
            ]);
        var viewModel = CreateViewModel();

        await viewModel.SuggestOrganizationCommand.ExecuteAsync(null);

        viewModel.Suggestions.Select(suggestion => suggestion.Tags).Should().Equal("q3, board", "No tags suggested");
        viewModel.Suggestions[0].Confidence.Should().Be($"Confidence: {Figures.Percent(80)}");
    }

    // -- Setup ------------------------------------------------

    private Moq.Language.Flow.ISetup<IDocumentService, Task<IReadOnlyList<DocumentEntity>>> SetupDocuments() =>
        _documentService.Setup(service => service.GetAllDocumentsAsync(
            It.IsAny<string?>(),
            It.IsAny<string?>(),
            It.IsAny<string?>(),
            It.IsAny<long?>(),
            It.IsAny<DateTime?>(),
            It.IsAny<DateTime?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()));

    private void GivenDocuments(params DocumentEntity[] documents) => SetupDocuments().ReturnsAsync(documents);

    private static DocumentEntity Indexed(long id, string name) => Document(id, name, "completed");

    private static DocumentEntity Document(long id, string name, string indexingStatus) => new()
    {
        Id = id,
        FileName = name,
        FileType = Path.GetExtension(name).TrimStart('.'),
        FileSizeBytes = 2048,
        IndexingStatus = indexingStatus
    };

    /// <summary>Two documents, the second one compared with the first.</summary>
    private static DuplicateGroup Group(DuplicateMatchKind kind, DuplicateEvidence? evidence)
    {
        var imported = new DateTime(2026, 9, 27, 14, 30, 0, DateTimeKind.Utc);
        return new DuplicateGroup
        {
            ContentHash = "0123456789abcdef",
            MatchKind = kind,
            Documents =
            [
                new DuplicateDocument { DocumentId = 1, FileName = "a.md", FileSizeBytes = 1024, ImportedAt = imported },
                new DuplicateDocument { DocumentId = 2, FileName = "b.md", FileSizeBytes = 1024, ImportedAt = imported, Evidence = evidence }
            ]
        };
    }

    private QuickActionsViewModel CreateViewModel(ILocalizationService? localization = null) =>
        new(
            _summaryService.Object,
            _duplicateDetectionService.Object,
            _organizationSuggestionService.Object,
            _documentService.Object,
            _operationsDrillInService.Object,
            Log.ForContext<QuickActionsViewModelTests>(),
            localization ?? ReswLocalization.For("en-US"));
}
