using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The Hardware Advisor page: what this computer has for running models, how large a model may
/// be, and the models of the Ollama library that fit.
/// </summary>
public sealed partial class HardwareAdvisorViewModel : ObservableObject, IDisposable
{
    private readonly IHardwareDetector _hardwareDetector;
    private readonly IModelManager _modelManager;
    private readonly IAiService _aiService;
    private readonly ILocalizationService _localization;

    public HardwareAdvisorViewModel(
        IHardwareDetector hardwareDetector,
        IModelManager modelManager,
        IAiService aiService,
        ILocalizationService localization)
    {
        _hardwareDetector = hardwareDetector;
        _modelManager = modelManager;
        _aiService = aiService;
        _localization = localization;
        Groups = ListModels();
    }

    /// <summary>What was read, or null before the first reading.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadings))]
    [NotifyPropertyChangedFor(nameof(IsFirstScan))]
    private HardwareReadings? _readings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstScan))]
    private bool _isScanning;

    /// <summary>Why the hardware could not be read.</summary>
    [ObservableProperty] private Outcome? _outcome;

    /// <summary>True while a provider other than Ollama is active, so that nothing can be installed here.</summary>
    [ObservableProperty] private bool _needsOllama;

    public bool HasReadings => Readings is not null;

    /// <summary>A later scan leaves the last readings on the page until it has new ones.</summary>
    public bool IsFirstScan => IsScanning && Readings is null;

    public IReadOnlyList<RecommendedModelGroup> Groups { get; }

    /// <summary>Reads the hardware and lists the models that fit; again on every visit and by Re-scan.</summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        IsScanning = true;
        Outcome = null;
        try
        {
            var hardware = await _hardwareDetector.RescanAsync();
            foreach (var group in Groups) group.OfferFor(hardware);
            await MarkInstalledAsync();
            Readings = Describe(hardware);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The hardware could not be read");
            Outcome = Outcome.Failed(_localization.GetString("HwAdvisor_DetectionFailedError"));
        }
        finally
        {
            IsScanning = false;
        }
    }

    private async Task MarkInstalledAsync()
    {
        NeedsOllama = ProviderStatusText.IdentityOf(_aiService).ProviderId is not (null or "ollama");

        IReadOnlyList<AiModel> installed = [];
        if (!NeedsOllama)
        {
            try
            {
                installed = await _modelManager.GetInstalledModelsAsync();
            }
            catch (Exception ex)
            {
                // The page is about the hardware; an install says it when Ollama does not answer.
                Log.Warning(ex, "The installed models could not be listed");
            }
        }

        foreach (var model in Groups.SelectMany(group => group.All))
        {
            model.CanInstall = !NeedsOllama;
            model.IsInstalled = installed.Any(present => present.IsNamed(model.Name));
        }
    }

    private HardwareReadings Describe(HardwareCapability hardware)
    {
        var hasCard = hardware.GpuVramBytes > 0;
        var ramKnown = hardware.TotalRamBytes > 0;
        var notDetected = _localization.GetString("HwAdvisor_RamNotDetected");

        return new HardwareReadings
        {
            VideoMemory = hasCard ? hardware.GpuVramFormatted : _localization.GetString("HwAdvisor_NoVideoMemory"),
            GpuName = hardware.IsGpuKnown ? hardware.GpuName : _localization.GetString("HwAdvisor_GpuNotDetected"),
            GpuSharesRam = hardware.IsGpuKnown && !hasCard,
            CpuCores = hardware.CpuCores > 0 ? hardware.CpuCores.ToString() : notDetected,
            CpuName = hardware.CpuName.Length > 0 ? hardware.CpuName : _localization.GetString("HwAdvisor_CpuNotDetected"),
            NeuralProcessor = hardware.HasNpu ? _localization.GetString("HwAdvisor_NpuFound", hardware.NpuName) : string.Empty,
            TotalRam = ramKnown ? hardware.TotalRamFormatted : notDetected,
            AvailableRam = ramKnown ? hardware.AvailableRamFormatted : notDetected,
            RamInUsePercent = ramKnown ? 100.0 - 100.0 * hardware.AvailableRamBytes / hardware.TotalRamBytes : 0,
            ModelMemory = hardware.ModelMemoryFormatted,
            ModelMemoryPlace = hasCard
                ? _localization.GetString("HwAdvisor_OnGraphicsCard")
                : _localization.GetString("HwAdvisor_InRam"),
            ModelSize = _localization.GetString("HwAdvisor_UpToModelSize", hardware.RecommendedMaxModelParameters),
            Advice = hasCard
                ? _localization.GetString("HwAdvisor_AdviceGpu")
                : _localization.GetString("HwAdvisor_AdviceNoGpu"),
        };
    }

    // The sizes are those in the Ollama registry's manifests, read on 2026-12-23.
    private IReadOnlyList<RecommendedModelGroup> ListModels() =>
    [
        new(_localization.GetString("HwAdvisor_ChatModels"), most: 4,
            Model("llama3.3:70b", 42_520_000_000, _localization.GetString("HwAdvisor_ModelLlama33_70b")),
            Model("qwen2.5:32b", 19_850_000_000, _localization.GetString("HwAdvisor_ModelQwen25_32b")),
            Model("qwen2.5:14b", 8_990_000_000, _localization.GetString("HwAdvisor_ModelQwen25_14b")),
            Model("phi3:medium", 7_900_000_000, _localization.GetString("HwAdvisor_ModelPhi3Medium")),
            Model("deepseek-r1:8b", 5_230_000_000, _localization.GetString("HwAdvisor_ModelDeepSeekR1_8b")),
            Model("llama3.1:8b", 4_920_000_000, _localization.GetString("HwAdvisor_ModelLlama31_8b")),
            Model("mistral:7b", 4_370_000_000, _localization.GetString("HwAdvisor_ModelMistral7b")),
            Model("phi3:mini", 2_180_000_000, _localization.GetString("HwAdvisor_ModelPhi3Mini")),
            Model("llama3.2:3b", 2_020_000_000, _localization.GetString("HwAdvisor_ModelLlama32")),
            Model("qwen2.5:0.5b", 400_000_000, _localization.GetString("HwAdvisor_ModelQwen25Tiny"))),
        new(_localization.GetString("HwAdvisor_CodeModels"), most: 2,
            Model("qwen2.5-coder:32b", 19_850_000_000, _localization.GetString("HwAdvisor_ModelQwen25Coder32b")),
            Model("deepseek-coder-v2:16b", 8_910_000_000, _localization.GetString("HwAdvisor_ModelDeepSeekCoderV2")),
            Model("qwen2.5-coder:7b", 4_680_000_000, _localization.GetString("HwAdvisor_ModelQwen25Coder7b")),
            Model("qwen2.5-coder:1.5b", 990_000_000, _localization.GetString("HwAdvisor_ModelQwen25Coder1_5b"))),
        new(_localization.GetString("HwAdvisor_EmbeddingModels"), most: 4,
            Model("bge-m3", 1_160_000_000, _localization.GetString("HwAdvisor_ModelBgeM3")),
            Model("mxbai-embed-large", 670_000_000, _localization.GetString("HwAdvisor_ModelMxbaiEmbedLarge")),
            Model("nomic-embed-text", 270_000_000, _localization.GetString("HwAdvisor_ModelNomicEmbed")),
            Model("all-minilm:l6-v2", 46_000_000, _localization.GetString("HwAdvisor_ModelAllMiniLm"))),
    ];

    private RecommendedModel Model(string name, long sizeBytes, string description) =>
        new(name, sizeBytes, description, new ModelDownload(_modelManager, _localization));

    public void Dispose()
    {
        foreach (var model in Groups.SelectMany(group => group.All)) model.Download.Dispose();
    }
}

/// <summary>The hardware as the page words it.</summary>
public sealed record HardwareReadings
{
    public required string VideoMemory { get; init; }
    public required string GpuName { get; init; }

    /// <summary>Graphics without a memory of their own, which borrow the computer's.</summary>
    public required bool GpuSharesRam { get; init; }

    public required string CpuCores { get; init; }
    public required string CpuName { get; init; }

    /// <summary>Empty when there is none: the models do not use it, so its absence is no news.</summary>
    public required string NeuralProcessor { get; init; }

    public required string TotalRam { get; init; }
    public required string AvailableRam { get; init; }
    public required double RamInUsePercent { get; init; }

    public required string ModelMemory { get; init; }
    public required string ModelMemoryPlace { get; init; }
    public required string ModelSize { get; init; }
    public required string Advice { get; init; }
}
