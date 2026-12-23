using System.Collections.ObjectModel;
using System.Diagnostics;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Audio;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class ModelManagerViewModel : ObservableObject, IDisposable
{
    // -- Services ----------------------------------------------
    private readonly IModelManager _modelManager;
    private readonly IAiService _aiService;
    private readonly ILocalizationService _localization;
    private CancellationTokenSource? _downloadCts;

    // -- Page Properties ----------------------------------------
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private string _downloadModelName = string.Empty;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private string _downloadStatus = string.Empty;

    /// <summary>How the last download ended.</summary>
    [ObservableProperty] private Outcome? _downloadOutcome;

    // "Checking..." in the user's language, set by the constructor.
    [ObservableProperty] private string _connectionStatus;
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private int _totalModels;
    [ObservableProperty] private string _totalModelSize = "0 MB";

    /// <summary>Why the list could not be read, or a model in it not deleted or made active.</summary>
    [ObservableProperty] private Outcome? _listOutcome;

    /// <summary>Asks before a model is deleted; set by the page.</summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    public ObservableCollection<ModelDisplayItem> InstalledModels { get; } = new();

    /// <summary>
    /// The Speech-to-Text Model section: the Whisper model that transcribes imported audio
    /// files and voice input, installed and removed from this page.
    /// </summary>
    public SpeechModelViewModel SpeechModel { get; }

    // -- Constructor --------------------------------------------
    public ModelManagerViewModel(
        IModelManager modelManager,
        IAiService aiService,
        ITranscriptionService transcriptionService,
        IDocumentService documentService,
        ILocalizationService localization,
        INotificationService? notifications = null)
    {
        _modelManager = modelManager;
        _aiService = aiService;
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _connectionStatus = _localization.GetString("ModelMgr_CheckingConnection");
        SpeechModel = new SpeechModelViewModel(transcriptionService, documentService, localization, notifications);
        Log.Debug("ModelManagerViewModel created with services");
    }

    // -- Initialization -----------------------------------------
    public async Task InitializeAsync()
    {
        Log.Information("ModelManager initializing...");

        // A local file check, so the section is filled in before the provider round-trips below.
        await SpeechModel.LoadAsync();

        try
        {
            await CheckConnectionAsync();
            await LoadModelsAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "ModelManager initialization failed");
            ConnectionStatus = _localization.GetString("ModelMgr_ConnectionFailed");
            IsConnected = false;
            ListOutcome = Outcome.Failed(_localization.GetString("ModelMgr_LoadModelsFailed"));
        }
    }

    /// <summary>
    /// Display name of the active provider (the built-in model, Ollama, OpenAI or Anthropic), so
    /// status and error text never name a provider that is not in use.
    /// </summary>
    private string ActiveProviderName()
    {
        var (providerId, displayName) = ProviderStatusText.IdentityOf(_aiService);
        return ProviderStatusText.NameOf(_localization, providerId, displayName);
    }

    // -- Connection Check ---------------------------------------
    // Worded like the status strip and the dashboard, through ProviderStatusText.
    private async Task CheckConnectionAsync()
    {
        var providerName = ActiveProviderName();
        try
        {
            var connected = await _aiService.ActiveProvider.CheckConnectionAsync();
            IsConnected = connected;
            ConnectionStatus = connected
                ? ProviderStatusText.Connected(_localization, providerName)
                : ProviderStatusText.NotAvailable(_localization, providerName);
        }
        catch
        {
            IsConnected = false;
            ConnectionStatus = ProviderStatusText.NotAvailable(_localization, providerName);
        }
    }

    // -- Load Models --------------------------------------------
    private async Task LoadModelsAsync()
    {
        IsLoading = true;
        ListOutcome = null;

        try
        {
            var models = await _modelManager.GetInstalledModelsAsync();
            var activeModelId = _aiService.ActiveModelId;
            var notReported = _localization.GetString("ModelMgr_NotReported");

            InstalledModels.Clear();
            long totalSize = 0;

            foreach (var model in models)
            {
                totalSize += model.SizeBytes;
                InstalledModels.Add(new ModelDisplayItem(
                    model,
                    isActive: model.IsNamed(activeModelId),
                    notReported));
            }

            TotalModels = InstalledModels.Count;
            TotalModelSize = FormatHelper.FormatBytes(totalSize);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load models");
            ListOutcome = Outcome.Failed(_localization.GetString("ModelMgr_LoadModelsFailed"));
        }
        finally
        {
            IsLoading = false;
        }
    }

    // -- Refresh Command ----------------------------------------
    [RelayCommand]
    private async Task RefreshModelsAsync()
    {
        Log.Debug("Refresh models requested");
        await InitializeAsync();
    }

    // -- Pull Model Command -------------------------------------
    [RelayCommand(CanExecute = nameof(CanPullModel))]
    private async Task PullModelAsync()
    {
        if (string.IsNullOrWhiteSpace(DownloadModelName)) return;

        var modelName = DownloadModelName.Trim().ToLowerInvariant();
        Log.Information("Pulling model: {ModelName}", modelName);

        IsDownloading = true;
        DownloadProgress = 0;
        DownloadStatus = _localization.GetString("ModelMgr_PreparingDownload", modelName);
        DownloadOutcome = null;

        _downloadCts = new CancellationTokenSource();

        try
        {
            var progressReporter = new Progress<ModelDownloadProgress>(p =>
            {
                DownloadStatus = DescribeDownload(p);
                DownloadProgress = p.PercentComplete;
            });
            await _modelManager.PullModelAsync(modelName, progressReporter, _downloadCts.Token);

            DownloadOutcome = Outcome.Done(_localization.GetString("ModelMgr_Downloaded", modelName));
            DownloadModelName = string.Empty;

            // Refresh model list after download
            await LoadModelsAsync();
        }
        catch (OperationCanceledException)
        {
            DownloadOutcome = Outcome.Stopped(_localization.GetString("ModelMgr_DownloadCancelled"));
            Log.Information("Model download cancelled: {ModelName}", modelName);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to pull model: {ModelName}", modelName);
            DownloadOutcome = Outcome.Failed(_localization.GetString("ModelMgr_DownloadFailed", modelName));
        }
        finally
        {
            IsDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
        }
    }

    private bool CanPullModel() => !string.IsNullOrWhiteSpace(DownloadModelName) && !IsDownloading;

    partial void OnDownloadModelNameChanged(string value)
    {
        PullModelCommand.NotifyCanExecuteChanged();
    }

    // -- Cancel Download Command --------------------------------
    [RelayCommand]
    private void CancelDownload()
    {
        _downloadCts?.Cancel();
        Log.Information("Download cancellation requested");
    }

    // -- Delete Model Command -----------------------------------
    [RelayCommand]
    private async Task DeleteModelAsync(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return;

        var size = InstalledModels.FirstOrDefault(model => model.Id == modelId)?.Size ?? string.Empty;
        var confirmed = await new ConfirmationRequest(
            _localization.GetString("ModelMgr_DeleteConfirmTitle", modelId),
            _localization.GetString("ModelMgr_DeleteConfirmMessage", size),
            _localization.GetString("ModelMgr_DeleteConfirmButton"),
            _localization.GetString("ModelMgr_DeleteConfirmCancel")).IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed) return;

        Log.Information("Deleting model: {ModelId}", modelId);
        ListOutcome = null;

        try
        {
            await _modelManager.DeleteModelAsync(modelId);

            // Refresh the model list
            await LoadModelsAsync();
            Log.Information("Model deleted: {ModelId}", modelId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete model: {ModelId}", modelId);
            ListOutcome = Outcome.Failed(_localization.GetString("ModelMgr_DeleteFailed", modelId));
        }
    }

    // -- Set Active Model Command -------------------------------
    [RelayCommand]
    private async Task SetActiveModelAsync(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return;

        Log.Information("Setting active model: {ModelId}", modelId);
        ListOutcome = null;

        try
        {
            // Persist the active model selection via the AI service
            await _aiService.SetActiveModelAsync(modelId);

            foreach (var model in InstalledModels)
            {
                model.IsActive = AiModel.IsSameName(model.Id, modelId);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to set active model: {ModelId}", modelId);
            ListOutcome = Outcome.Failed(_localization.GetString("ModelMgr_SetActiveFailed", modelId));
        }
    }

    // -- Set Download Model Name (for suggestion chips) ---------
    [RelayCommand]
    private void SetModelSuggestion(string? modelName)
    {
        if (!string.IsNullOrWhiteSpace(modelName))
        {
            DownloadModelName = modelName;
        }
    }

    // -- Open Ollama Library ------------------------------------
    [RelayCommand]
    private void OpenOllamaLibrary()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://ollama.com/library",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to open Ollama library URL");
        }
    }

    // -- Helpers ------------------------------------------------

    /// <summary>How much has arrived. A model comes in several files, each counted from the start.</summary>
    private string DescribeDownload(ModelDownloadProgress progress)
    {
        if (progress.TotalBytes > 0)
        {
            return _localization.GetString(
                "ModelMgr_DownloadedSoFar",
                FormatHelper.FormatBytes(progress.CompletedBytes),
                FormatHelper.FormatBytes(progress.TotalBytes),
                Figures.Percent(progress.PercentComplete));
        }

        // Before the first file there is nothing to count; after the last one the server checks them.
        return DownloadProgress > 0 ? _localization.GetString("ModelMgr_CheckingDownload") : DownloadStatus;
    }

    public void Dispose()
    {
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        SpeechModel.Dispose();
        Log.Debug("ModelManagerViewModel disposed");
    }
}

// -- Display Item -----------------------------------------------
/// <summary>An installed model as its card shows it; a figure the provider leaves out says so.</summary>
public sealed partial class ModelDisplayItem(AiModel model, bool isActive, string notReported) : ObservableObject
{
    [ObservableProperty] private bool _isActive = isActive;

    public string Id { get; } = model.Id;
    public string Name { get; } = model.Name;
    public string Family { get; } = model.Family;
    public string Size { get; } = model.SizeFormatted;
    public string ModifiedAt { get; } = FormatHelper.TimeAgoWithMonths(model.ModifiedAt);

    /// <summary>In millions or billions: 137M, 7.0B.</summary>
    public string Parameters { get; } = model.ParameterCount switch
    {
        0 => notReported,
        < 1000 => $"{model.ParameterCount}M",
        _ => $"{model.ParameterCount / 1000.0:F1}B"
    };

    /// <summary>In thousands of tokens: 8K, 128K.</summary>
    public string Context { get; } = model.ContextLength switch
    {
        0 => notReported,
        < 1000 => $"{model.ContextLength}",
        _ => $"{model.ContextLength / 1000}K"
    };

    public string Quantization { get; } = string.IsNullOrEmpty(model.QuantizationLevel) ? notReported : model.QuantizationLevel;

    /// <summary>The first 12 characters, enough to tell two builds of a model apart.</summary>
    public string Digest { get; } = model.Digest is { Length: > 12 } digest ? digest[..12] : model.Digest ?? string.Empty;
}
