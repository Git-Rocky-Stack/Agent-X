using AgentX.App.ViewModels;
using AgentX.Core.Documents;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Plugins;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Sync.Models;
using Serilog;

namespace AgentX.App.Services;

/// <summary>
/// Shared execution layer for safe Operations-page remediation actions.
/// </summary>
public sealed class OperationsActionService : IOperationsActionService
{
    private readonly IConversationSummaryService _conversationSummaryService;
    private readonly IDocumentService _documentService;
    private readonly IInboxService _inboxService;
    private readonly IPluginService _pluginService;
    private readonly ISyncService _syncService;
    private readonly ILocalizationService _localization;
    private readonly ILogger _log;

    public OperationsActionService(
        IConversationSummaryService conversationSummaryService,
        IDocumentService documentService,
        IInboxService inboxService,
        IPluginService pluginService,
        ISyncService syncService,
        ILocalizationService localization,
        ILogger logger)
    {
        _conversationSummaryService = conversationSummaryService ?? throw new ArgumentNullException(nameof(conversationSummaryService));
        _documentService = documentService ?? throw new ArgumentNullException(nameof(documentService));
        _inboxService = inboxService ?? throw new ArgumentNullException(nameof(inboxService));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _log = logger?.ForContext<OperationsActionService>()
               ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<Outcome> EnableConnectorAsync(long pluginId, CancellationToken ct = default)
    {
        try
        {
            if (pluginId <= 0)
            {
                return Outcome.Failed(_localization.GetString("Ops_ActionSelectConnector"));
            }

            var plugins = await _pluginService.GetInstalledPluginsAsync().ConfigureAwait(false);
            var plugin = plugins.FirstOrDefault(candidate => candidate.Id == pluginId);
            if (plugin is null)
            {
                return Outcome.Failed(_localization.GetString("Ops_ActionConnectorGone"));
            }

            var displayName = string.IsNullOrWhiteSpace(plugin.Name)
                ? _localization.GetString("Ops_PluginTypeConnector")
                : plugin.Name;

            if (!string.Equals(plugin.PluginType, PluginType.DataConnector.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return Outcome.Failed(_localization.GetString("Ops_ActionEnableInPluginManager", displayName));
            }

            if (plugin.IsEnabled)
            {
                return Outcome.Done(_localization.GetString("Ops_ActionAlreadyEnabled", displayName));
            }

            ct.ThrowIfCancellationRequested();
            await _pluginService.EnablePluginAsync(pluginId).ConfigureAwait(false);
            return Outcome.Done(_localization.GetString("Ops_ActionEnabled", displayName));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Operations: connector enable failed for plugin {PluginId}", pluginId);
            return Outcome.Failed(_localization.GetString("Ops_ActionEnableFailed"));
        }
    }

    public async Task<Outcome> GenerateInboxPreviewsAsync(CancellationToken ct = default)
    {
        try
        {
            var run = await _inboxService.GenerateAllPreviewsAsync(ct).ConfigureAwait(false);
            return InboxPreviewText.Describe(run, _localization);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Operations: inbox preview generation failed");
            return Outcome.Failed(_localization.GetString("Inbox_PreviewsFailed"));
        }
    }

    public async Task<Outcome> ReindexImportedDocumentAsync(long documentId, CancellationToken ct = default)
    {
        try
        {
            if (documentId <= 0)
            {
                return Outcome.Failed(_localization.GetString("Ops_ActionSelectDocument"));
            }

            await _documentService.ReindexDocumentAsync(documentId, ct).ConfigureAwait(false);
            return Outcome.Done(_localization.GetString("Ops_ActionReindexQueued"));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Operations: imported document re-index failed for document {DocumentId}", documentId);
            return Outcome.Failed(_localization.GetString("Ops_ActionReindexFailed"));
        }
    }

    public async Task<Outcome> RefreshConversationSummariesAsync(
        int maxConversations = 4,
        CancellationToken ct = default)
    {
        try
        {
            var refreshed = await _conversationSummaryService
                .RefreshStaleSummariesAsync(maxConversations, ct)
                .ConfigureAwait(false);

            // The key is offered only while summaries are waiting, so writing none is a failure:
            // the service skips the work when no model answers, and logs each one that failed.
            return refreshed > 0
                ? Outcome.Done(_localization.GetString("Ops_ActionSummariesWritten", refreshed))
                : Outcome.Failed(_localization.GetString("Ops_ActionSummariesFailed"));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Operations: conversation summary refresh failed");
            return Outcome.Failed(_localization.GetString("Ops_ActionSummariesFailed"));
        }
    }

    public async Task<Outcome> RunManualSyncAsync(CancellationToken ct = default)
    {
        try
        {
            var config = await _syncService.GetConfigurationAsync().ConfigureAwait(false);
            if (config is null || string.IsNullOrWhiteSpace(config.SyncFolderPath))
            {
                return Outcome.Failed(_localization.GetString("Ops_ActionSyncNotConfigured"));
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(10));

            // One real pass: export local changes, then import every peer file.
            var result = await _syncService.SyncNowAsync(timeoutCts.Token).ConfigureAwait(false);

            return SyncResultText.Describe(result, _localization);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.Warning("Operations: manual sync timed out");
            return SyncResultText.TimedOut(_localization);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Operations: manual sync failed");
            return SyncResultText.Failed(_localization);
        }
    }
}
