using AgentX.App.ViewModels;

namespace AgentX.App.Services;

/// <summary>
/// Carries out the actions the Operations page offers.
/// These actions are intentionally bounded so the page can trigger them
/// without needing to reach into view-specific orchestration code.
/// </summary>
public interface IOperationsActionService
{
    Task<Outcome> EnableConnectorAsync(long pluginId, CancellationToken ct = default);

    Task<Outcome> GenerateInboxPreviewsAsync(CancellationToken ct = default);

    Task<Outcome> ReindexImportedDocumentAsync(long documentId, CancellationToken ct = default);

    Task<Outcome> RefreshConversationSummariesAsync(
        int maxConversations = 4,
        CancellationToken ct = default);

    Task<Outcome> RunManualSyncAsync(CancellationToken ct = default);
}
