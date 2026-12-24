using System;
using System.Threading;
using AgentX.Core.AI;
using AgentX.Core.Documents;
using AgentX.Core.Services.Indexing;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Workspace;
using Serilog;

namespace AgentX.App.Services;

/// <summary>
/// Periodically polls the AI service, indexing service, and document service
/// to produce <see cref="StatusBarState"/> snapshots. Raises <see cref="StateChanged"/>
/// on each cycle so the UI layer can update status bar elements without holding
/// service references directly.
/// </summary>
public sealed class StatusBarService : IStatusBarService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILocalizationService _localization;

    private bool _isConnected;
    private string _activeModelName = string.Empty;
    private bool _disposed;
    private CancellationTokenSource? _pollingCts;

    /// <summary>
    /// Creates a new StatusBarService.
    /// The <paramref name="serviceProvider"/> is used to resolve IAiService, IIndexingService,
    /// IDocumentService and IActiveProfileService on each poll cycle.
    /// </summary>
    public StatusBarService(IServiceProvider serviceProvider, ILocalizationService localization)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
    }

    /// <inheritdoc />
    public bool IsConnected => _isConnected;

    /// <inheritdoc />
    public string ActiveModelName => _activeModelName;

    /// <inheritdoc />
    public event EventHandler<StatusBarState>? StateChanged;

    /// <inheritdoc />
    public void StartPolling(int intervalMs = 30_000)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(intervalMs);

        StopPolling();

        _pollingCts = new CancellationTokenSource();
        _ = RunPollingLoopAsync(intervalMs, _pollingCts.Token);

        Log.Debug("StatusBarService polling started (interval={IntervalMs}ms)", intervalMs);
    }

    /// <inheritdoc />
    public void StopPolling()
    {
        _pollingCts?.Cancel();
        _pollingCts?.Dispose();
        _pollingCts = null;

        Log.Debug("StatusBarService polling stopped");
    }

    /// <inheritdoc/>
    public async Task PollAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var connected = false;
        var modelId = string.Empty;
        // The status names the active provider; it used to say Ollama whatever was active.
        var providerName = ProviderStatusText.GenericName(_localization);
        var isIndexing = false;
        var indexingQueueLength = 0;
        var docCount = 0L;

        // --- Connection status ---
        try
        {
            var aiService = (IAiService)_serviceProvider.GetService(typeof(IAiService))!;
            var activeProvider = aiService.ActiveProvider;
            providerName = ProviderStatusText.NameOf(_localization, activeProvider.ProviderId, activeProvider.DisplayName);

            connected = await activeProvider.CheckConnectionAsync();

            if (connected)
            {
                if (!_isConnected && aiService.ProfileModelId is { } asked)
                {
                    // The provider is back, so it can say now whether it has the profile's model
                    await aiService.UseProfileModelAsync(asked);
                }

                modelId = aiService.ActiveModelId ?? string.Empty;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Status bar connection check failed");
        }

        // --- Indexing status ---
        try
        {
            var indexingService = (IIndexingService)_serviceProvider.GetService(typeof(IIndexingService))!;
            if (indexingService.IsProcessing)
            {
                isIndexing = true;
                indexingQueueLength = await indexingService.GetQueueLengthAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Indexing status check failed");
        }

        // --- Document count ---
        try
        {
            var docService = (IDocumentService)_serviceProvider.GetService(typeof(IDocumentService))!;
            docCount = await docService.GetTotalDocumentCountAsync();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Document count check failed");
        }

        _isConnected = connected;
        _activeModelName = modelId;

        var state = new StatusBarState(
            connected,
            connected
                ? ProviderStatusText.Connected(_localization, string.IsNullOrEmpty(modelId) ? providerName : modelId)
                : ProviderStatusText.NotAvailable(_localization, providerName),
            modelId,
            isIndexing,
            indexingQueueLength,
            docCount,
            (_serviceProvider.GetService(typeof(IActiveProfileService)) as IActiveProfileService)?.Current?.Name ?? string.Empty);

        StateChanged?.Invoke(this, state);
    }

    public void Dispose()
    {
        if (_disposed) return;
        StopPolling();
        _disposed = true;
    }

    // -- Private --------------------------------------------------

    private async Task RunPollingLoopAsync(int intervalMs, CancellationToken ct)
    {
        try
        {
            do
            {
                await PollAsync();

                if (intervalMs == 0)
                {
                    return;
                }

                await Task.Delay(intervalMs, ct);
            }
            while (!ct.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "StatusBarService polling loop failed");
        }
    }
}
