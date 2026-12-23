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

    // -- Page Properties ----------------------------------------
    [ObservableProperty] private bool _isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PullModelCommand))]
    private string _downloadModelName = string.Empty;

    public ModelDownload Download { get; }

    // "Checking" in the user's language, set by the constructor.
    [ObservableProperty] private string _connectionStatus;
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private int _totalModels;

    /// <summary>The room the listed models take together, at the end of the list's title line.</summary>
    [ObservableProperty] private string _sizeOnDisk = string.Empty;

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
        Download = new ModelDownload(modelManager, _localization);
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
            SizeOnDisk = _localization.GetString("ModelMgr_OnDisk", AiModel.FormatSize(totalSize));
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
        if (!await Download.RunAsync(DownloadModelName.Trim().ToLowerInvariant())) return;

        DownloadModelName = string.Empty;
        await LoadModelsAsync();
    }

    private bool CanPullModel() => !string.IsNullOrWhiteSpace(DownloadModelName);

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

    // -- Popular Models -----------------------------------------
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

    public void Dispose()
    {
        Download.Dispose();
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

    /// <summary>In millions or billions: 137M, 3.8B, 7B.</summary>
    public string Parameters { get; } = model.ParameterCount switch
    {
        0 => notReported,
        < 1000 => $"{model.ParameterCount}M",
        _ => $"{model.ParameterCount / 1000.0:0.#}B"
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
