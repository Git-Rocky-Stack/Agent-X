using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Intelligence;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class DigestViewModelTests
{
    private readonly Mock<IDigestService> _digestService = new();

    [Fact]
    public async Task InitializeAsync_without_reports_says_how_to_get_one()
    {
        _digestService.Setup(service => service.GetReportHistoryAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<DigestReportEntity>());
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.HasReport.Should().BeFalse();
        viewModel.StatusMessage.Should().Be("No reports yet. A digest counts what you imported, discussed and searched in the last seven days.");
    }

    [Fact]
    public async Task InitializeAsync_formats_the_dates_and_trends_from_the_resources()
    {
        // The generated time used an English "at" inside its date pattern, and the trend
        // labels were English literals; both now come from the resources.
        var generatedAt = new DateTime(2026, 9, 20, 15, 4, 0, DateTimeKind.Local).ToUniversalTime();
        var report = new DigestReportEntity
        {
            Id = 3,
            GeneratedAt = generatedAt,
            PeriodStart = new DateTime(2026, 9, 13, 12, 0, 0, DateTimeKind.Local).ToUniversalTime(),
            PeriodEnd = new DateTime(2026, 9, 20, 12, 0, 0, DateTimeKind.Local).ToUniversalTime(),
            IsRead = true,
            TopSearchesJson = "[{\"query\":\"budget\",\"count\":5,\"previousCount\":2,\"deltaCount\":3,\"trend\":\"up\"}," +
                              "{\"query\":\"hiring\",\"count\":1,\"previousCount\":3,\"deltaCount\":-2,\"trend\":\"down\"}]",
            TopCollectionsJson = "[{\"name\":\"Research\",\"count\":4,\"previousCount\":0,\"deltaCount\":4,\"trend\":\"new\"}]",
            FileTypeBreakdownJson = "[{\"type\":\"pdf\",\"count\":2,\"previousCount\":2,\"deltaCount\":0,\"trend\":\"flat\"}]"
        };
        _digestService.Setup(service => service.GetLatestReportAsync(It.IsAny<CancellationToken>())).ReturnsAsync(report);
        _digestService.Setup(service => service.GetReportHistoryAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { report });
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        var shown = viewModel.CurrentReport!;
        shown.GeneratedAt.Should().Be(generatedAt.ToLocalTime().ToString("MMM d, yyyy 'at' h:mm tt"));
        shown.Period.Should().Be(
            $"{report.PeriodStart.ToLocalTime():MMM d} to {report.PeriodEnd.ToLocalTime():MMM d, yyyy}");
        shown.ShortPeriod.Should().Be(
            $"{report.PeriodStart.ToLocalTime():MMM d} to {report.PeriodEnd.ToLocalTime():MMM d}");
        viewModel.StatusMessage.Should().Be($"Generated {shown.GeneratedAt}");
        shown.TopSearches.Should().Equal(
            new DigestRow("budget", "5", "+3 from the period before"),
            new DigestRow("hiring", "1", "-2 from the period before"));
        shown.TopCollections.Should().Equal([new DigestRow("Research", "4", string.Empty)], "there is nothing to compare with");
        shown.FileTypes.Should().Equal(new DigestRow("PDF", "2", "Same as the period before"));
        viewModel.ReportHistory.Single().Should().BeSameAs(shown, "the history marks the report that is open");
    }

    [Fact]
    public async Task InitializeAsync_groups_the_figures_and_shows_what_it_can_of_a_damaged_report()
    {
        var report = new DigestReportEntity
        {
            Id = 4,
            IsRead = true,
            TotalTokensUsed = 13870,
            StorageDeltaBytes = 5 * 1024 * 1024,
            TopSearchesJson = "[{\"query\":",
            HighlightsJson = "[{\"title\":\"Site survey\",\"messageCount\":4,\"tokensUsed\":3091}]"
        };
        _digestService.Setup(service => service.GetLatestReportAsync(It.IsAny<CancellationToken>())).ReturnsAsync(report);
        _digestService.Setup(service => service.GetReportHistoryAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { report });
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        var shown = viewModel.CurrentReport!;
        shown.Tokens.Should().Be(13870.ToString("N0"));
        shown.StorageAdded.Should().Be(FormatHelper.FormatBytes(5 * 1024 * 1024));
        shown.TopSearches.Should().BeEmpty();
        shown.Conversations.Should().Equal(new DigestConversationRow("Site survey", "4", 3091.ToString("N0")));
    }

    [Fact]
    public async Task SelectReport_opens_an_older_report_and_says_when_it_was_made()
    {
        var newer = new DigestReportEntity { Id = 2, GeneratedAt = new DateTime(2026, 9, 20, 9, 0, 0, DateTimeKind.Utc), IsRead = true };
        var older = new DigestReportEntity { Id = 1, GeneratedAt = new DateTime(2026, 9, 13, 9, 0, 0, DateTimeKind.Utc), IsRead = true };
        _digestService.Setup(service => service.GetLatestReportAsync(It.IsAny<CancellationToken>())).ReturnsAsync(newer);
        _digestService.Setup(service => service.GetReportHistoryAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { newer, older });
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        viewModel.SelectReportCommand.Execute(viewModel.ReportHistory[1]);

        viewModel.CurrentReport!.Id.Should().Be(1);
        viewModel.StatusMessage.Should().Be($"Generated {viewModel.CurrentReport.GeneratedAt}");
    }

    [Fact]
    public async Task GenerateDigestAsync_reports_a_failure()
    {
        _digestService.Setup(service => service.GenerateDigestAsync(It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database locked"));
        var viewModel = CreateViewModel();

        await viewModel.GenerateDigestCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().Be("The digest was not made. Try again; the log has the reason.");
        viewModel.IsGenerating.Should().BeFalse();
    }

    private DigestViewModel CreateViewModel() => new(_digestService.Object, ReswLocalization.For());
}
