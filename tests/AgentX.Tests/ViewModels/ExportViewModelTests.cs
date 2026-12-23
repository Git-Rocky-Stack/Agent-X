using AgentX.App.ViewModels;
using AgentX.Core.Services.Export;
using AgentX.Core.Services.Export.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

/// <summary>What the export dialog and the pages say after an export.</summary>
public sealed class ExportViewModelTests
{
    private static readonly string SavedPath = Path.Combine(Path.GetTempPath(), "chat.md");

    private readonly Mock<IExportService> _exportService = new();

    [Fact]
    public async Task A_saved_conversation_names_its_file()
    {
        SetUpConversation(ExportResult.Ok(SavedPath, 12));
        var viewModel = CreateViewModel();

        await viewModel.ExportConversationAsync(7);

        viewModel.ResultMessage.Should().Be("Exported to chat.md");
        viewModel.LastExportPath.Should().Be(SavedPath);
        viewModel.ErrorMessage.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failure_says_that_nothing_was_saved_and_leaves_the_reason_to_the_log()
    {
        // It read "Export failed: Export failed: disk full", in English in every language
        SetUpConversation(ExportResult.Ok(SavedPath, 12));
        var viewModel = CreateViewModel();
        await viewModel.ExportConversationAsync(7);

        SetUpConversation(ExportResult.Fail("disk full"));
        await viewModel.ExportConversationAsync(7);

        viewModel.ErrorMessage.Should().Be("Nothing was saved. Try again; the log has the reason.");
        viewModel.ResultMessage.Should().BeEmpty("the earlier success is no longer what happened last");
        viewModel.LastExportPath.Should().BeNull();
    }

    [Fact]
    public async Task An_export_that_throws_is_a_failure_too()
    {
        _exportService
            .Setup(service => service.ExportCollectionAsync(4, It.IsAny<ExportOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("locked"));
        var viewModel = CreateViewModel();

        (await viewModel.ExportCollectionAsync(4)).IsFailure.Should().BeTrue();

        viewModel.ErrorMessage.Should().NotBeEmpty().And.NotContain("locked");
    }

    [Theory]
    [InlineData(ExportFormat.Markdown, ExportTemplateId.ResearchReport)]
    [InlineData(ExportFormat.Pdf, null)]
    public async Task A_template_goes_with_Markdown_only(ExportFormat format, ExportTemplateId? expected)
    {
        ExportOptions? used = null;
        _exportService
            .Setup(service => service.ExportConversationAsync(7, It.IsAny<ExportOptions>(), It.IsAny<CancellationToken>()))
            .Callback((long _, ExportOptions options, CancellationToken _) => used = options)
            .ReturnsAsync(ExportResult.Ok(SavedPath, 12));
        var viewModel = CreateViewModel();
        viewModel.SelectedTemplate = ExportTemplateId.ResearchReport;
        viewModel.SelectedFormat = format;
        viewModel.IncludeCitations = false;

        await viewModel.ExportConversationAsync(7);

        used!.TemplateId.Should().Be(expected);
        used.Format.Should().Be(format);
        used.IncludeCitations.Should().BeFalse();
    }

    [Fact]
    public async Task Several_conversations_go_into_one_titled_file()
    {
        _exportService
            .Setup(service => service.ExportConversationsAsync(
                It.IsAny<IReadOnlyList<long>>(),
                It.Is<ExportOptions>(options => options.Title == "Alle Konversationen"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ExportResult.Ok(SavedPath, 12));

        var path = await new ExportViewModel(_exportService.Object, ReswLocalization.For("de")).ExportConversationsAsync([1, 2, 3]);

        path.Should().Be(SavedPath);
    }

    [Fact]
    public async Task Copying_a_conversation_that_is_gone_is_not_reported_as_a_copy()
    {
        _exportService
            .Setup(service => service.FormatConversationAsMarkdownAsync(7, true))
            .ReturnsAsync(string.Empty);
        var viewModel = CreateViewModel();

        await viewModel.CopyConversationAsync(7);

        viewModel.ErrorMessage.Should().Be("Nothing was copied: this conversation no longer exists.");
        viewModel.ResultMessage.Should().BeEmpty();
    }

    private void SetUpConversation(ExportResult result) => _exportService
        .Setup(service => service.ExportConversationAsync(7, It.IsAny<ExportOptions>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(result);

    private ExportViewModel CreateViewModel() => new(_exportService.Object, ReswLocalization.For());
}
