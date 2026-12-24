using System.Globalization;

namespace AgentX.Core.AI.Models;

/// <summary>
/// What was found out about the computer. A name is empty when Windows did not report it. Memory
/// is worded in the binary gigabytes Windows itself shows, so a 64 GB computer reads as 64 GB.
/// </summary>
public sealed record HardwareCapability
{
    /// <summary>
    /// The memory a model may take on a computer without a graphics card. More RAM would hold a
    /// larger model, but a processor works through one too slowly to be of use.
    /// </summary>
    private const long ProcessorModelMemory = 7_500_000_000;

    /// <summary>What a model needs besides its file: the conversation, and the runtime itself.</summary>
    private const double WorkingShare = 1.15;
    private const long WorkingMemory = 500_000_000;

    /// <summary>The usual download of a model with this many parameters, largest first.</summary>
    private static readonly (string Parameters, long Bytes)[] TypicalModels =
    [
        ("70B", 42_500_000_000),
        ("32B", 19_900_000_000),
        ("14B", 9_000_000_000),
        ("8B", 4_900_000_000),
    ];

    /// <summary>The graphics adapter models run on, or the only one there is.</summary>
    public string GpuName { get; init; } = string.Empty;

    /// <summary>The graphics card's own memory; 0 for graphics that borrow the computer's.</summary>
    public long GpuVramBytes { get; init; }

    public bool HasNpu { get; init; }
    public string NpuName { get; init; } = string.Empty;

    /// <summary>The processor's physical cores.</summary>
    public int CpuCores { get; init; }
    public string CpuName { get; init; } = string.Empty;

    public long TotalRamBytes { get; init; }
    public long AvailableRamBytes { get; init; }

    public string GpuVramFormatted => InGigabytes(GpuVramBytes, "F1");
    public string TotalRamFormatted => InGigabytes(TotalRamBytes, "F0");
    public string AvailableRamFormatted => InGigabytes(AvailableRamBytes, "F1");
    public string ModelMemoryFormatted => InGigabytes(ModelMemoryBytes, "F1");

    /// <summary>False when no adapter was reported, or only Windows' stand-in driver answered.</summary>
    public bool IsGpuKnown =>
        !string.IsNullOrWhiteSpace(GpuName)
        && !GpuName.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase);

    /// <summary>The memory a model has to fit into to run at a useful speed.</summary>
    public long ModelMemoryBytes => GpuVramBytes > 0
        ? GpuVramBytes
        : Math.Min(AvailableRamBytes, ProcessorModelMemory);

    /// <summary>Whether a model file of this size fits into <see cref="ModelMemoryBytes"/> with room to work.</summary>
    public bool Holds(long modelBytes) => modelBytes * WorkingShare + WorkingMemory <= ModelMemoryBytes;

    /// <summary>
    /// The largest usual model, in parameters ("3B", "8B", "14B", "32B" or "70B"), that this
    /// computer <see cref="Holds"/>. It is shown inside a localized sentence.
    /// </summary>
    public string RecommendedMaxModelParameters =>
        Array.Find(TypicalModels, model => Holds(model.Bytes)).Parameters ?? "3B";

    /// <summary>Whether the detected GPU is an NVIDIA GPU (CUDA-capable).</summary>
    public bool IsNvidiaGpu => GpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// How many layers of the built-in model the graphics card takes. 0 for a card that is not
    /// NVIDIA's or has too little memory; 33 is every layer of the 3B model.
    /// </summary>
    public int RecommendedGpuLayers => IsNvidiaGpu ? GpuVramBytes switch
    {
        < 2_000_000_000L => 0,
        < 4_000_000_000L => 16,
        < 6_000_000_000L => 28,
        _ => 33
    } : 0;

    private static string InGigabytes(long bytes, string format) =>
        (bytes / (1024.0 * 1024 * 1024)).ToString(format, CultureInfo.CurrentCulture) + " GB";
}
