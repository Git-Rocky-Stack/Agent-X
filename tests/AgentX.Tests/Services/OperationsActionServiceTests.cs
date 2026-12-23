using AgentX.App.Services;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Plugins;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Sync.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services;

public sealed class OperationsActionServiceTests
{
    private readonly Mock<IConversationSummaryService> _conversationSummaryService = new();
    private readonly Mock<IDocumentService> _documentService = new();
    private readonly Mock<IInboxService> _inboxService = new();
    private readonly Mock<IPluginService> _pluginService = new();
    private readonly Mock<ISyncService> _syncService = new();

    [Fact]
    public async Task EnableConnectorAsync_enables_disabled_connector()
    {
        _pluginService
            .Setup(service => service.GetInstalledPluginsAsync())
            .ReturnsAsync(
            [
                CreatePlugin(41, "Email Connector", "DataConnector", enabled: false)
            ]);
        _pluginService
            .Setup(service => service.EnablePluginAsync(41))
            .Returns(Task.CompletedTask);

        var sut = CreateService();

        var result = await sut.EnableConnectorAsync(41);

        result.IsSuccess.Should().BeTrue();
        result.Message.Should().Be("Enabled Email Connector.");
        _pluginService.Verify(service => service.EnablePluginAsync(41), Times.Once);
    }

    [Fact]
    public async Task EnableConnectorAsync_rejects_non_connector_plugins()
    {
        _pluginService
            .Setup(service => service.GetInstalledPluginsAsync())
            .ReturnsAsync(
            [
                CreatePlugin(52, "Workflow Step Kit", "WorkflowStep", enabled: false)
            ]);

        var sut = CreateService();

        var result = await sut.EnableConnectorAsync(52);

        result.IsSuccess.Should().BeFalse();
        result.Message.Should().Contain("Plugin Manager");
        _pluginService.Verify(service => service.EnablePluginAsync(It.IsAny<long>()), Times.Never);
    }

    [Theory]
    [InlineData(0, 0, true, "Every waiting item already has a preview.")]
    [InlineData(3, 0, true, "Previews generated: 3")]
    [InlineData(2, 1, false, "Previews generated: 2. Not generated: 1. Check that a model is running and that the files contain text.")]
    [InlineData(0, 3, false, "No previews were generated. Check that a model is running and that the files contain text, then try again.")]
    public async Task GenerateInboxPreviewsAsync_reports_what_was_generated(int generated, int notGenerated, bool isSuccess, string message)
    {
        // It used to say "Generated AI previews for pending inbox items" even when every one had failed.
        _inboxService
            .Setup(service => service.GenerateAllPreviewsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InboxPreviewRun(generated, notGenerated));

        var result = await CreateService().GenerateInboxPreviewsAsync();

        result.IsSuccess.Should().Be(isSuccess);
        result.Message.Should().Be(message);
    }

    [Fact]
    public async Task ReindexImportedDocumentAsync_requeues_document_for_indexing()
    {
        _documentService
            .Setup(service => service.ReindexDocumentAsync(501, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var sut = CreateService();

        var result = await sut.ReindexImportedDocumentAsync(501);

        result.IsSuccess.Should().BeTrue();
        result.Message.Should().Be("The document is being indexed again.");
        _documentService.Verify(service => service.ReindexDocumentAsync(501, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReindexImportedDocumentAsync_returns_error_for_invalid_document()
    {
        var sut = CreateService();

        var result = await sut.ReindexImportedDocumentAsync(0);

        result.IsSuccess.Should().BeFalse();
        result.Message.Should().Contain("Select an imported document");
        _documentService.Verify(service => service.ReindexDocumentAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RefreshConversationSummariesAsync_returns_success_message_for_refreshed_count()
    {
        _conversationSummaryService
            .Setup(service => service.RefreshStaleSummariesAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);

        var sut = CreateService();

        var result = await sut.RefreshConversationSummariesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Message.Should().Be("Summaries written: 2");
    }

    [Fact]
    public async Task RunManualSyncAsync_returns_configuration_error_when_sync_is_not_configured()
    {
        _syncService
            .Setup(service => service.GetConfigurationAsync())
            .ReturnsAsync((SyncConfiguration?)null);

        var sut = CreateService();

        var result = await sut.RunManualSyncAsync();

        result.IsSuccess.Should().BeFalse();
        result.Message.Should().Be("Sync is not set up yet. Choose a sync folder first.");
        _syncService.Verify(service => service.SyncNowAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RunManualSyncAsync_runs_a_real_export_and_import_pass()
    {
        _syncService
            .Setup(service => service.GetConfigurationAsync())
            .ReturnsAsync(new SyncConfiguration
            {
                SyncFolderPath = @"C:\Sync",
                EncryptionKey = "secret"
            });
        _syncService
            .Setup(service => service.SyncNowAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncRunResult
            {
                ExportedChanges = 1,
                PeerFilesFound = 2,
                PeerFilesImported = 2,
                ChangesApplied = 5,
            });

        var sut = CreateService();

        var result = await sut.RunManualSyncAsync();

        result.IsSuccess.Should().BeTrue();
        result.Message.Should().Be("Sync complete. Changes sent: 1. Changes received: 5.");
        _syncService.Verify(service => service.SyncNowAsync(It.IsAny<CancellationToken>()), Times.Once);
        _syncService.Verify(service => service.StartAutoSyncAsync(It.IsAny<CancellationToken>()), Times.Never,
            "starting the loop is not an import: its first tick is a whole interval away");
    }

    [Fact]
    public async Task RunManualSyncAsync_reports_files_left_for_retry_as_a_problem()
    {
        _syncService
            .Setup(service => service.GetConfigurationAsync())
            .ReturnsAsync(new SyncConfiguration
            {
                SyncFolderPath = @"C:\Sync",
                EncryptionKey = "secret"
            });
        _syncService
            .Setup(service => service.SyncNowAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncRunResult
            {
                PeerFilesFound = 1,
                PeerFilesPendingRetry = 1,
                ChangesFailed = 2,
            });

        var sut = CreateService();

        var result = await sut.RunManualSyncAsync();

        result.IsSuccess.Should().BeFalse();
        result.Message.Should().Be(
            "Sync finished with problems. Changes sent: 0. Changes received: 0. " +
            "Files with changes that could not be saved: 1. The next sync tries them again.");
    }

    [Fact]
    public async Task RefreshConversationSummariesAsync_that_wrote_nothing_is_a_failure()
    {
        // The service returns 0 when no model runs, which used to read "No stale summaries needed refresh".
        _conversationSummaryService
            .Setup(service => service.RefreshStaleSummariesAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var result = await CreateService().RefreshConversationSummariesAsync();

        result.IsSuccess.Should().BeFalse();
        result.Message.Should().Be("No summaries were written. Check that a model is running, then try again.");
    }

    [Fact]
    public async Task A_failure_says_what_to_check_and_keeps_the_reason_for_the_log()
    {
        _documentService
            .Setup(service => service.ReindexDocumentAsync(501, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SQLite Error 5: 'database is locked'."));

        var result = await CreateService().ReindexImportedDocumentAsync(501);

        result.IsSuccess.Should().BeFalse();
        result.Message.Should().NotContain("SQLite").And.NotBeEmpty();
    }

    [Fact]
    public async Task Messages_come_from_the_resources()
    {
        // The Operations page shows these messages as they are, so each is read by key.
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => $"<{key}>");
        localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>()))
            .Returns((string key, object[] args) => $"<{key}:{string.Join("|", args)}>");
        _pluginService
            .Setup(service => service.GetInstalledPluginsAsync())
            .ReturnsAsync([CreatePlugin(41, "Email Connector", "DataConnector", enabled: true)]);
        _syncService
            .Setup(service => service.GetConfigurationAsync())
            .ReturnsAsync(new SyncConfiguration { SyncFolderPath = "/sync", EncryptionKey = "secret" });
        _syncService
            .Setup(service => service.SyncNowAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncRunResult { PeerFilesFound = 2, PeerFilesUnreadable = 1 });
        var sut = CreateService(localization.Object);

        (await sut.EnableConnectorAsync(41)).Message.Should().Be("<Ops_ActionAlreadyEnabled:Email Connector>");
        (await sut.EnableConnectorAsync(0)).Message.Should().Be("<Ops_ActionSelectConnector>");
        (await sut.RunManualSyncAsync()).Message.Should().Be(
            "<Sync_OutcomeWithProblems> <Sync_OutcomeSent:0> <Sync_OutcomeReceived:0> <Sync_ProblemUnreadable:1>");
    }

    private OperationsActionService CreateService(ILocalizationService? localization = null) =>
        new(
            _conversationSummaryService.Object,
            _documentService.Object,
            _inboxService.Object,
            _pluginService.Object,
            _syncService.Object,
            localization ?? ReswLocalization.For(),
            Log.ForContext<OperationsActionServiceTests>());

    private static PluginEntity CreatePlugin(long id, string name, string pluginType, bool enabled) =>
        new()
        {
            Id = id,
            PluginId = $"com.agentx.{name.Replace(" ", string.Empty).ToLowerInvariant()}",
            Name = name,
            PluginType = pluginType,
            Version = "1.0.0",
            IsEnabled = enabled
        };
}
