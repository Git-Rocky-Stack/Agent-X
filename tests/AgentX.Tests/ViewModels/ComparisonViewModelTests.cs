using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class ComparisonViewModelTests
{
    private readonly Mock<IComparisonService> _comparisonService = new();
    private readonly Mock<IDocumentService> _documentService = new();

    [Fact]
    public async Task InitializeAsync_and_checkbox_changes_keep_selected_documents_in_sync()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                CreateDocument(1, "alpha.md"),
                CreateDocument(2, "beta.md"),
                CreateDocument(3, "gamma.md"),
            ]);

        var viewModel = new ComparisonViewModel(_comparisonService.Object, _documentService.Object, ReswLocalization.For());

        await viewModel.InitializeAsync();

        viewModel.AvailableDocuments.Should().HaveCount(3);
        viewModel.SelectedDocuments.Should().BeEmpty();

        viewModel.AvailableDocuments[0].IsSelected = true;
        viewModel.AvailableDocuments[2].IsSelected = true;

        viewModel.SelectedDocuments.Select(item => item.Id)
            .Should()
            .BeEquivalentTo([1L, 3L], options => options.WithStrictOrdering());

        viewModel.AvailableDocuments[0].IsSelected = false;

        viewModel.SelectedDocuments.Select(item => item.Id)
            .Should()
            .BeEquivalentTo([3L], options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task The_filter_lists_the_chosen_documents_first_and_then_the_ones_it_names()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                CreateDocument(1, "alpha.md"),
                CreateDocument(2, "beta.md"),
                CreateDocument(3, "Beta notes.md"),
            ]);
        var viewModel = new ComparisonViewModel(_comparisonService.Object, _documentService.Object, ReswLocalization.For());
        await viewModel.InitializeAsync();
        long[] Shown() => viewModel.ShownDocuments.Select(item => item.Id).ToArray();

        Shown().Should().Equal(1, 2, 3);
        viewModel.ShownDocuments[2].IsSelected = true;
        Shown().Should().Equal([1, 2, 3], "a tick leaves the list where it is");

        viewModel.DocumentFilter = " beta ";
        Shown().Should().Equal(3, 2);
        viewModel.HasNoMatch.Should().BeFalse();

        viewModel.DocumentFilter = "gamma";
        Shown().Should().Equal(3);
        viewModel.HasNoMatch.Should().BeTrue();

        viewModel.DocumentFilter = string.Empty;
        Shown().Should().Equal(3, 1, 2);
    }

    [Fact]
    public async Task CompareDocumentsAsync_populates_unique_points_from_report()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                CreateDocument(11, "roadmap.md"),
                CreateDocument(12, "research.md"),
            ]);

        _comparisonService
            .Setup(service => service.CompareDocumentsAsync(
                It.IsAny<IReadOnlyList<long>>(),
                It.IsAny<ComparisonOptions?>(),
                It.IsAny<IProgress<ComparisonProgress>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ComparisonReport
            {
                Summary = "Shared platform direction with document-specific findings.",
                Similarities = ["Both discuss local AI infrastructure."],
                UniquePoints = new Dictionary<string, List<string>>
                {
                    ["roadmap.md"] = ["Contains milestone sequencing for rollout."],
                    ["research.md"] = ["Includes external benchmark references."],
                    ["notes.md"] = [],
                },
                DurationMs = 321,
                TotalTokensUsed = 1234
            });

        var viewModel = new ComparisonViewModel(_comparisonService.Object, _documentService.Object, ReswLocalization.For());
        await viewModel.InitializeAsync();

        viewModel.AvailableDocuments[0].IsSelected = true;
        viewModel.AvailableDocuments[1].IsSelected = true;

        await viewModel.CompareDocumentsCommand.ExecuteAsync(null);

        viewModel.HasReport.Should().BeTrue();
        viewModel.ReportSummary.Should().Contain("document-specific findings");
        viewModel.UniquePoints.Should().HaveCount(2, "a document without a point of its own is not listed");
        viewModel.UniquePoints[0].DocumentName.Should().Be("roadmap.md");
        viewModel.UniquePoints[0].Points.Should().ContainSingle()
            .Which.Should().Be("Contains milestone sequencing for rollout.");
        viewModel.UniquePoints[1].DocumentName.Should().Be("research.md");
        viewModel.ReportDuration.Should().Be("321 ms");
        viewModel.CompareOutcome.Should().BeNull("the report is the news, and its duration stands beside the summary");
    }

    [Fact]
    public async Task CompareDocuments_needs_two_selected_documents()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([CreateDocument(1, "a.md"), CreateDocument(2, "b.md")]);
        var viewModel = new ComparisonViewModel(_comparisonService.Object, _documentService.Object, ReswLocalization.For());

        await viewModel.InitializeAsync();
        viewModel.CompareOutcome.Should().BeNull();
        viewModel.CompareDocumentsCommand.CanExecute(null).Should().BeFalse();

        viewModel.AvailableDocuments[0].IsSelected = true;
        viewModel.CompareDocumentsCommand.CanExecute(null).Should().BeFalse("one document has nothing to be compared with");

        viewModel.AvailableDocuments[1].IsSelected = true;
        viewModel.CompareDocumentsCommand.CanExecute(null).Should().BeTrue();

        viewModel.AvailableDocuments[0].IsSelected = false;
        viewModel.CompareDocumentsCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task CompareDocumentsAsync_sends_the_value_of_the_chosen_detail_level()
    {
        // The combo shows each level's translated name; the comparison still gets its value.
        ComparisonOptions? sent = null;
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([CreateDocument(1, "a.md"), CreateDocument(2, "b.md")]);
        _comparisonService
            .Setup(service => service.CompareDocumentsAsync(
                It.IsAny<IReadOnlyList<long>>(), It.IsAny<ComparisonOptions?>(),
                It.IsAny<IProgress<ComparisonProgress>?>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<long> _, ComparisonOptions? options, IProgress<ComparisonProgress>? _, CancellationToken _) => sent = options)
            .ReturnsAsync(new ComparisonReport { Summary = "Summary" });
        var viewModel = new ComparisonViewModel(_comparisonService.Object, _documentService.Object, ReswLocalization.For());
        await viewModel.InitializeAsync();
        viewModel.AvailableDocuments[0].IsSelected = true;
        viewModel.AvailableDocuments[1].IsSelected = true;

        viewModel.DetailLevels.Select(level => level.ToString()).Should().Equal("Summary", "Detailed");
        viewModel.DetailLevel.Should().BeSameAs(viewModel.DetailLevels[1]);

        viewModel.DetailLevel = viewModel.DetailLevels[0];
        await viewModel.CompareDocumentsCommand.ExecuteAsync(null);

        sent!.DetailLevel.Should().Be("summary");
    }

    // ---- Export Report ----

    private async Task<ComparisonViewModel> CreateViewModelWithReportAsync()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([CreateDocument(1, "a.md"), CreateDocument(2, "b.md")]);
        _comparisonService
            .Setup(service => service.CompareDocumentsAsync(
                It.IsAny<IReadOnlyList<long>>(), It.IsAny<ComparisonOptions?>(),
                It.IsAny<IProgress<ComparisonProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ComparisonReport { Summary = "Summary" });
        _comparisonService
            .Setup(service => service.ExportComparisonAsMarkdownAsync(It.IsAny<ComparisonReport>()))
            .ReturnsAsync("# Comparative Analysis Report");

        var viewModel = new ComparisonViewModel(_comparisonService.Object, _documentService.Object, ReswLocalization.For());
        await viewModel.InitializeAsync();
        viewModel.AvailableDocuments[0].IsSelected = true;
        viewModel.AvailableDocuments[1].IsSelected = true;
        await viewModel.CompareDocumentsCommand.ExecuteAsync(null);
        return viewModel;
    }

    [Fact]
    public async Task ExportReportAsync_hands_the_markdown_to_the_save_handler_and_names_the_file()
    {
        var viewModel = await CreateViewModelWithReportAsync();
        ComparisonReportExportRequest? saved = null;
        viewModel.SaveReportExportAsync = request =>
        {
            saved = request;
            return Task.FromResult(ComparisonReportExportResult.Saved("/home/me/report.md"));
        };

        await viewModel.ExportReportCommand.ExecuteAsync(null);

        saved.Should().NotBeNull();
        saved!.Markdown.Should().Be("# Comparative Analysis Report");
        saved.SuggestedFileName.Should().EndWith(".md");
        viewModel.ExportOutcome.Should().Be(Outcome.Done("Report saved", "/home/me/report.md"));
    }

    [Fact]
    public async Task ExportReportAsync_says_nothing_when_the_file_choice_is_cancelled()
    {
        var viewModel = await CreateViewModelWithReportAsync();
        viewModel.SaveReportExportAsync = _ => Task.FromResult(ComparisonReportExportResult.Cancelled());

        await viewModel.ExportReportCommand.ExecuteAsync(null);

        viewModel.ExportOutcome.Should().BeNull();
    }

    [Fact]
    public async Task ExportReportAsync_that_fails_says_so_without_the_programs_words()
    {
        var viewModel = await CreateViewModelWithReportAsync();
        viewModel.SaveReportExportAsync = _ => throw new IOException("0x80070020");

        await viewModel.ExportReportCommand.ExecuteAsync(null);

        viewModel.ExportOutcome.Should().Be(Outcome.Failed("Nothing was saved. Try again; the log has the reason."));
    }

    [Fact]
    public async Task A_comparison_that_fails_says_what_to_check()
    {
        var viewModel = await CreateViewModelWithReportAsync();
        SetupComparison().ThrowsAsync(new InvalidOperationException("HTTP 500"));

        await viewModel.CompareDocumentsCommand.ExecuteAsync(null);

        viewModel.HasReport.Should().BeFalse();
        viewModel.CompareOutcome!.IsFailure.Should().BeTrue();
        viewModel.CompareOutcome.Text.Should().StartWith("The documents were not compared.").And.NotContain("HTTP");
    }

    [Fact]
    public async Task A_comparison_that_is_stopped_says_so()
    {
        var viewModel = await CreateViewModelWithReportAsync();
        SetupComparison().Returns(async (IReadOnlyList<long> _, ComparisonOptions? _, IProgress<ComparisonProgress>? _, CancellationToken ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new ComparisonReport();
        });

        var run = viewModel.CompareDocumentsCommand.ExecuteAsync(null);
        viewModel.CompareOutcome.Should().Be(Outcome.Working("Comparing the documents"));
        viewModel.CancelComparisonCommand.Execute(null);
        await run;

        viewModel.CompareOutcome!.Status.Should().Be("cancelled");
    }

    [Fact]
    public async Task Coming_back_to_the_page_keeps_the_chosen_documents()
    {
        var viewModel = await CreateViewModelWithReportAsync();

        await viewModel.InitializeAsync();

        viewModel.SelectedDocuments.Select(document => document.FileName).Should().Equal("a.md", "b.md");
        viewModel.CompareDocumentsCommand.CanExecute(null).Should().BeTrue();
        viewModel.HasNoDocuments.Should().BeFalse();
    }

    private Moq.Language.Flow.ISetup<IComparisonService, Task<ComparisonReport>> SetupComparison() =>
        _comparisonService.Setup(service => service.CompareDocumentsAsync(
            It.IsAny<IReadOnlyList<long>>(), It.IsAny<ComparisonOptions?>(),
            It.IsAny<IProgress<ComparisonProgress>?>(), It.IsAny<CancellationToken>()));

    private static DocumentEntity CreateDocument(long id, string fileName)
    {
        return new DocumentEntity
        {
            Id = id,
            FileName = fileName,
            FilePath = $@"C:\docs\{fileName}",
            FileType = Path.GetExtension(fileName).TrimStart('.'),
            ContentHash = $"hash-{id}",
            FileSizeBytes = 1024,
            ImportedAt = new DateTime(2026, 4, 22, 8, 0, 0, DateTimeKind.Utc),
            FileModifiedAt = new DateTime(2026, 4, 22, 8, 0, 0, DateTimeKind.Utc),
            IndexingStatus = "completed"
        };
    }
}
