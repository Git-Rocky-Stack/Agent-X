using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.AI.Providers;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// First-run setup: an overview, the built-in model, Ollama and its models, cloud keys, and a
/// summary. It starts from the saved settings, so walking through it again changes only what the
/// user changes, and it saves on the last step. The one exception is a finished download of the
/// built-in model, which becomes the active provider at once.
/// </summary>
public partial class OnboardingViewModel : ObservableObject
{
    /// <summary>How many steps there are; the last one saves.</summary>
    public const int StepCount = 5;

    private const int BuiltInModelStep = 1;
    private const int OllamaStep = 2;
    private const int SummaryStep = StepCount - 1;

    private readonly IAiService _aiService;
    private readonly ISettingsService _settingsService;
    private readonly IHardwareDetector _hardwareDetector;
    private readonly IBuiltInModelBootstrap _bootstrap;
    private readonly IOnboardingService _onboarding;
    private readonly ILocalizationService _localization;
    private readonly Func<Uri, IAiProvider> _ollamaAt;

    private string _activeProviderId = string.Empty;
    private string _savedChatModel = string.Empty;
    private string _savedEmbeddingModel = string.Empty;
    private HardwareCapability? _hardware;

    /// <param name="ollamaAt">Opens the Ollama server at an address; tests supply their own.</param>
    public OnboardingViewModel(
        IAiService aiService,
        ISettingsService settingsService,
        IHardwareDetector hardwareDetector,
        IBuiltInModelBootstrap builtInModelBootstrap,
        IOnboardingService onboarding,
        ILocalizationService localization,
        Func<Uri, IAiProvider>? ollamaAt = null)
    {
        _aiService = aiService;
        _settingsService = settingsService;
        _hardwareDetector = hardwareDetector;
        _bootstrap = builtInModelBootstrap;
        _onboarding = onboarding;
        _localization = localization;
        _ollamaAt = ollamaAt ?? (static address => new OllamaProvider(address, Log.Logger));
    }

    // -- Steps ------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepCountText), nameof(CanGoBack), nameof(ForwardText), nameof(ForwardCommand))]
    private int _currentStep;

    public string StepCountText => _localization.GetString("Onb_StepCount", CurrentStep + 1, StepCount);
    public bool CanGoBack => CurrentStep > 0;
    private bool IsLastStep => CurrentStep == SummaryStep;

    /// <summary>
    /// The one key that goes on: Next, and on the last step Finish Setup. Being one key, it keeps its
    /// place and the keyboard focus.
    /// </summary>
    public IAsyncRelayCommand ForwardCommand => IsLastStep ? FinishCommand : NextStepCommand;
    public string ForwardText => IsLastStep ? _localization.GetString("Onb_Finish") : _localization.GetString("Onb_Next");

    // -- Built-in model ---------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownloadLocalModel))]
    private bool _isLocalModelAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownloadLocalModel))]
    private bool _isDownloadingLocalModel;

    [ObservableProperty] private double _localModelDownloadProgress;
    [ObservableProperty] private string _localModelSize = string.Empty;
    [ObservableProperty] private string _localModelStatus = string.Empty;
    [ObservableProperty] private string _localModelStatusText = string.Empty;
    [ObservableProperty] private string _runsOn = string.Empty;
    [ObservableProperty] private string _runsOnReason = string.Empty;

    public string LocalModelName => _bootstrap.ModelDisplayName;
    public bool CanDownloadLocalModel => !IsLocalModelAvailable && !IsDownloadingLocalModel;

    // -- Ollama -----------------------------------------------

    [ObservableProperty] private string _ollamaEndpoint = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoModels))]
    private bool _isOllamaConnected;

    /// <summary>The state token of the last test (see StatusToneResolver); empty when there is nothing to report.</summary>
    [ObservableProperty] private string _connectionStatus = string.Empty;
    [ObservableProperty] private string _connectionStatusText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModels), nameof(HasNoModels))]
    private IReadOnlyList<OnboardingModelItem> _availableModels = [];

    /// <summary>The same models for the index, after the built-in one when it is installed.</summary>
    [ObservableProperty] private IReadOnlyList<OnboardingModelItem> _embeddingModels = [];

    [ObservableProperty] private string? _selectedChatModel;
    [ObservableProperty] private string? _selectedEmbeddingModel;
    [ObservableProperty] private string _suitableModels = string.Empty;

    public bool HasModels => AvailableModels.Count > 0;
    public bool HasNoModels => IsOllamaConnected && !HasModels;

    // -- Cloud keys -------------------------------------------

    [ObservableProperty] private string _openAiApiKey = string.Empty;
    [ObservableProperty] private string _anthropicApiKey = string.Empty;

    // -- Summary ----------------------------------------------

    [ObservableProperty] private string _summaryProvider = string.Empty;
    [ObservableProperty] private string _summaryLocalModel = string.Empty;
    [ObservableProperty] private string _summaryOllama = string.Empty;
    [ObservableProperty] private string _summaryCloudKeys = string.Empty;
    [ObservableProperty] private string _summaryEmbeddingModel = string.Empty;

    /// <summary>Why nothing can answer yet; empty when something can.</summary>
    [ObservableProperty] private string _noModelText = string.Empty;
    [ObservableProperty] private Outcome? _saveOutcome;

    public string DataFolder => PathHelper.AppDataRoot;

    // -- Steps --

    /// <summary>Starts from what is saved. Call it once, when the page opens.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            _activeProviderId = settings.ActiveProviderId;
            OllamaEndpoint = settings.OllamaEndpoint;
            _savedChatModel = settings.DefaultModel;
            _savedEmbeddingModel = settings.EmbeddingModel;
            OpenAiApiKey = settings.OpenAiApiKey ?? string.Empty;
            AnthropicApiKey = settings.AnthropicApiKey ?? string.Empty;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Setup could not read the saved settings");
        }
    }

    // Concurrent, so that Next stays live while the step it opened is still looking something up.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task NextStepAsync()
    {
        if (IsLastStep || (CurrentStep == OllamaStep && !IsOllamaAddressUsable())) return;

        CurrentStep++;

        switch (CurrentStep)
        {
            case BuiltInModelStep:
                await CheckBuiltInModelAsync();
                break;
            case OllamaStep when !IsOllamaConnected:
                // Ollama is optional: finding none is not a fault until the user asks for a test.
                await ProbeOllamaAsync(reportFailure: false);
                break;
            case SummaryStep:
                Summarize();
                break;
        }
    }

    [RelayCommand]
    private void PreviousStep()
    {
        if (CanGoBack) CurrentStep--;
    }

    // -- Built-in model --

    private async Task CheckBuiltInModelAsync()
    {
        if (!IsDownloadingLocalModel) ShowBuiltInModel();

        if (await DetectHardwareAsync() is { } hardware)
        {
            (RunsOn, RunsOnReason) = DescribeAcceleration(hardware);
        }
    }

    /// <summary>
    /// The SLIM installer ships without the model; the OFFLINE installer pre-places it. A truncated
    /// leftover counts as not installed, so the download is offered again.
    /// </summary>
    private void ShowBuiltInModel()
    {
        try
        {
            IsLocalModelAvailable = _bootstrap.IsInstalled();
            LocalModelSize = FormatHelper.FormatBytes(
                IsLocalModelAvailable ? new FileInfo(_bootstrap.ModelPath).Length : _bootstrap.ExpectedSizeBytes);
            LocalModelStatus = IsLocalModelAvailable ? "ready" : "inactive";
            LocalModelStatusText = IsLocalModelAvailable
                ? _localization.GetString("Onb_LocalModelReady")
                : _localization.GetString("Onb_LocalModelNotInstalled");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The built-in model file could not be checked");
            LocalModelStatus = "failed";
            LocalModelStatusText = _localization.GetString("Onb_LocalModelUnverified");
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task DownloadLocalModelAsync(CancellationToken ct)
    {
        IsDownloadingLocalModel = true;
        LocalModelDownloadProgress = 0;
        LocalModelStatus = "downloading";
        LocalModelStatusText = _localization.GetString("Onb_DownloadStarting");

        try
        {
            await _bootstrap.EnsureInstalledAsync(new Progress<ModelDownloadProgress>(ShowDownload), ct);
            IsDownloadingLocalModel = false;
            ShowBuiltInModel();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            IsDownloadingLocalModel = false;
            ShowBuiltInModel();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The built-in model could not be downloaded");
            IsDownloadingLocalModel = false;
            LocalModelStatus = "failed";
            LocalModelStatusText = _localization.GetString("Onb_DownloadFailed");
        }

        if (IsLocalModelAvailable) await UseBuiltInModelAsync();
        if (IsLastStep) Summarize();
    }

    private void ShowDownload(ModelDownloadProgress progress)
    {
        // A last report can arrive after the download has ended.
        if (!IsDownloadingLocalModel || progress.TotalBytes <= 0) return;

        LocalModelDownloadProgress = progress.PercentComplete;
        LocalModelStatusText = _localization.GetString(
            "Onb_DownloadProgress",
            FormatHelper.FormatBytes(progress.CompletedBytes),
            FormatHelper.FormatBytes(progress.TotalBytes));
    }

    /// <summary>
    /// Makes the downloaded model the active provider now, because the download can outlast the wizard.
    /// </summary>
    private async Task UseBuiltInModelAsync()
    {
        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            settings.ActiveProviderId = _activeProviderId = "local";
            await _settingsService.SaveSettingsAsync(settings);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The downloaded model could not be made the active provider");
            return;
        }

        await ReloadProvidersAsync();
    }

    private async Task<HardwareCapability?> DetectHardwareAsync()
    {
        try
        {
            return _hardware ??= await _hardwareDetector.DetectAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Hardware could not be detected during setup");
            return null;
        }
    }

    /// <summary>
    /// What the built-in model runs on, and why. Its layers reach an NVIDIA GPU only when LLamaSharp
    /// loads its CUDA 12 backend, which needs the NVIDIA CUDA 12 Toolkit (Agent-X does not ship the
    /// CUDA runtime), and the automatic layer count gives a GPU under 2 GB of video memory no layers.
    /// </summary>
    private (string RunsOn, string Reason) DescribeAcceleration(HardwareCapability hardware)
    {
        var processor = _localization.GetString("Onb_RunsOnProcessor");

        if (!hardware.IsNvidiaGpu)
            return (processor, _localization.GetString("Onb_GpuCpuOnly"));

        if (hardware.RecommendedGpuLayers <= 0)
            return (processor, _localization.GetString("Onb_GpuTooLittleMemory"));

        return IsCuda12ToolkitInstalled()
            ? (hardware.GpuName, _localization.GetString("Onb_GpuCudaAvailable", hardware.GpuVramFormatted, hardware.RecommendedGpuLayers))
            : (processor, _localization.GetString("Onb_GpuNeedsCudaToolkit", hardware.GpuName));
    }

    /// <summary>
    /// True when CUDA_PATH names a CUDA 12 toolkit, the one whose runtime (bin\cudart64_12.dll)
    /// LLamaSharp's CUDA 12 backend loads.
    /// </summary>
    private static bool IsCuda12ToolkitInstalled()
    {
        var cudaPath = Environment.GetEnvironmentVariable("CUDA_PATH");
        return !string.IsNullOrWhiteSpace(cudaPath)
            && File.Exists(Path.Combine(cudaPath, "bin", "cudart64_12.dll"));
    }

    // -- Ollama --

    /// <summary>A result belongs to the address it was read from.</summary>
    partial void OnOllamaEndpointChanged(string value)
    {
        IsOllamaConnected = false;
        AvailableModels = EmbeddingModels = [];
        ShowConnection(string.Empty, string.Empty);
    }

    [RelayCommand]
    private Task TestConnectionAsync() => ProbeOllamaAsync(reportFailure: true);

    /// <summary>
    /// Asks the typed address, not the active provider (usually the built-in model), and saves nothing.
    /// </summary>
    private async Task ProbeOllamaAsync(bool reportFailure)
    {
        if (!IsOllamaAddressUsable()) return;

        var tested = OllamaEndpoint;
        ShowConnection("running", _localization.GetString("Onb_TestingConnection"));

        var models = await ReadOllamaModelsAsync(new Uri(tested.Trim()));
        var hardware = await DetectHardwareAsync();

        // The address changed meanwhile: this answer is about another one.
        if (tested != OllamaEndpoint) return;

        IsOllamaConnected = models is not null;
        OfferModels(models ?? []);
        SuitableModels = hardware is null
            ? string.Empty
            : _localization.GetString("Onb_ModelSizeUpTo", hardware.RecommendedMaxModelParameters);

        if (IsOllamaConnected) ShowConnection("connected", _localization.GetString("Onb_OllamaConnected"));
        else if (reportFailure) ShowConnection("offline", _localization.GetString("Onb_OllamaNotReachable"));
        else ShowConnection(string.Empty, string.Empty);

        // The user may have gone on while Ollama was still answering.
        if (IsLastStep) Summarize();
    }

    /// <summary>The models the server has, or null when it does not answer.</summary>
    private async Task<IReadOnlyList<AiModel>?> ReadOllamaModelsAsync(Uri address)
    {
        try
        {
            using var ollama = _ollamaAt(address);
            return await ollama.CheckConnectionAsync() ? await ollama.ListModelsAsync() : null;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Ollama could not be read during setup");
            return null;
        }
    }

    /// <summary>
    /// Lists the models with the saved ones chosen, or else the first that suit the job. A choice made
    /// since is read before the list changes, because a drop-down clears its choice with its list.
    /// </summary>
    private void OfferModels(IReadOnlyList<AiModel> models)
    {
        var (chat, embedding) = (SelectedChatModel ?? _savedChatModel, SelectedEmbeddingModel ?? _savedEmbeddingModel);
        AvailableModels = models.Select(model => new OnboardingModelItem(model.Id, model.Name)).ToList();

        SelectedChatModel = Installed(chat)
            ?? AvailableModels.FirstOrDefault(model => model is { IsRecommendedForChat: true, IsForEmbeddings: false })?.ModelId
            ?? AvailableModels.FirstOrDefault(model => !model.IsForEmbeddings)?.ModelId;
        OfferEmbeddingModels(embedding);

        string? Installed(string? name) =>
            AvailableModels.FirstOrDefault(model => AiModel.IsSameName(model.ModelId, name))?.ModelId;
    }

    /// <summary>
    /// The setting that a fresh install has stands for the built-in model as soon as it is installed
    /// (<see cref="EmbeddingTargetResolver"/>), so that is what the list calls it. Naming Ollama's model
    /// instead would move the index to Ollama without a word.
    /// </summary>
    private void OfferEmbeddingModels(string? wanted)
    {
        EmbeddingModels = IsLocalModelAvailable && AvailableModels.Count > 0
            ? [new(EmbeddingTargetResolver.DefaultEmbeddingModelSetting, _localization.GetString("Onb_ProviderBuiltIn")), .. AvailableModels]
            : AvailableModels;

        SelectedEmbeddingModel =
            (EmbeddingModels.FirstOrDefault(model => AiModel.IsSameName(model.ModelId, wanted))
                ?? EmbeddingModels.FirstOrDefault(model => model.IsForEmbeddings))?.ModelId;
    }

    /// <summary>A download can end after Ollama has answered, whose model stood in until then.</summary>
    partial void OnIsLocalModelAvailableChanged(bool value)
    {
        var picked = SelectedEmbeddingModel;
        OfferEmbeddingModels(
            picked is null || AiModel.IsSameName(picked, _savedEmbeddingModel) ? _savedEmbeddingModel : picked);
    }

    private bool IsOllamaAddressUsable()
    {
        if (AiService.TryParseHttpEndpoint(OllamaEndpoint, out _)) return true;

        ShowConnection("failed", _localization.GetString("Onb_EndpointInvalid"));
        return false;
    }

    private void ShowConnection(string status, string text) => (ConnectionStatus, ConnectionStatusText) = (status, text);

    // -- Summary --

    private void Summarize()
    {
        var cloudKeys = new[] { ("openai", "OpenAI"), ("anthropic", "Anthropic") }
            .Where(provider => CanAnswer(provider.Item1))
            .Select(provider => provider.Item2)
            .ToList();

        SummaryLocalModel = IsLocalModelAvailable ? _localization.GetString("Onb_LocalModelReady")
            : IsDownloadingLocalModel ? _localization.GetString("Onb_SummaryDownloading")
            : _localization.GetString("Onb_LocalModelNotInstalled");
        SummaryOllama = IsOllamaConnected ? OllamaEndpoint.Trim() : _localization.GetString("Onb_SummaryNotConnected");
        SummaryEmbeddingModel =
            EmbeddingModels.FirstOrDefault(model => model.ModelId == SelectedEmbeddingModel)?.DisplayName ?? string.Empty;
        SummaryCloudKeys = cloudKeys.Count > 0
            ? string.Join(", ", cloudKeys)
            : _localization.GetString("Onb_SummaryNone");

        var provider = ChooseProvider();
        SummaryProvider = provider switch
        {
            "local" => _localization.GetString("Onb_ProviderBuiltIn"),
            "ollama" => "Ollama",
            "openai" => "OpenAI",
            "anthropic" => "Anthropic",
            _ => _localization.GetString("Onb_SummaryNone"),
        };
        NoModelText = provider is not null ? string.Empty
            : IsDownloadingLocalModel ? _localization.GetString("Onb_NoModelUntilDownloaded")
            : _localization.GetString("Onb_NoModel");
    }

    /// <summary>
    /// The provider already in use if it can answer, otherwise the first that can, the local ones
    /// first. Null when none can.
    /// </summary>
    private string? ChooseProvider() =>
        new[] { _activeProviderId, "local", "ollama", "openai", "anthropic" }.FirstOrDefault(CanAnswer);

    private bool CanAnswer(string providerId) => providerId switch
    {
        "local" => IsLocalModelAvailable,
        "ollama" => IsOllamaConnected,
        "openai" => !string.IsNullOrWhiteSpace(OpenAiApiKey),
        "anthropic" => !string.IsNullOrWhiteSpace(AnthropicApiKey),
        _ => false,
    };

    [RelayCommand]
    private async Task FinishAsync()
    {
        SaveOutcome = null;

        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            settings.OllamaEndpoint = OllamaEndpoint.Trim();
            settings.OpenAiApiKey = KeyOrNull(OpenAiApiKey);
            settings.AnthropicApiKey = KeyOrNull(AnthropicApiKey);
            settings.ActiveProviderId = ChooseProvider() ?? settings.ActiveProviderId;
            if (!string.IsNullOrEmpty(SelectedChatModel)) settings.DefaultModel = SelectedChatModel;
            if (!string.IsNullOrEmpty(SelectedEmbeddingModel)) settings.EmbeddingModel = SelectedEmbeddingModel;
            await _settingsService.SaveSettingsAsync(settings);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Setup choices could not be saved");
            SaveOutcome = Outcome.Failed(_localization.GetString("Onb_SaveFailed"));
            return;
        }

        await ReloadProvidersAsync();
        await _onboarding.CompleteOnboardingAsync();

        static string? KeyOrNull(string key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }

    /// <summary>Has the AI service read the new settings. A failure shows on the Dashboard as the provider's state.</summary>
    private async Task ReloadProvidersAsync()
    {
        try
        {
            await _aiService.InitializeAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The AI service could not be reloaded after setup");
        }
    }
}

/// <summary>A model on the Ollama server. What it is for is read from its name; Ollama does not say.</summary>
public sealed record OnboardingModelItem(string ModelId, string DisplayName)
{
    public bool IsForEmbeddings => AiModel.IsEmbeddingName(DisplayName);
    public bool IsRecommendedForChat => NameHasAny("llama3", "mistral", "phi");

    private bool NameHasAny(params string[] parts) =>
        Array.Exists(parts, part => DisplayName.Contains(part, StringComparison.OrdinalIgnoreCase));

    /// <summary>What a screen reader says for this choice.</summary>
    public override string ToString() => DisplayName;
}
