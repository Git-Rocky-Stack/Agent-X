namespace AgentX.Core.AI;

/// <summary>
/// Download source and integrity expectations for a GGUF model the built-in provider can fetch.
/// </summary>
/// <param name="FileName">GGUF file name inside the models directory.</param>
/// <param name="DisplayName">Human-friendly model name for UI surfaces.</param>
/// <param name="DownloadUrl">Public download URL.</param>
/// <param name="ExpectedSizeBytes">Approximate size, for display and as a progress fallback.</param>
/// <param name="MinimumValidBytes">Size floor below which a file is treated as truncated.</param>
/// <param name="Sha256">
/// Expected SHA-256 (hex) of the file. When set, every download of this model is verified
/// against it before the file is published; null means only the size checks apply.
/// </param>
public sealed record BuiltInModelSource(
    string FileName,
    string DisplayName,
    string DownloadUrl,
    long ExpectedSizeBytes,
    long MinimumValidBytes,
    string? Sha256);

/// <summary>
/// The GGUF models the built-in provider knows how to download. Both the first-run bootstrap
/// (<see cref="BuiltInModelBootstrap"/>) and the Model Manager pull path use this single table,
/// so a download of the same file always goes through the same integrity checks.
/// <para>
/// Each URL names a commit and not a branch, so the file behind it stays the one the SHA-256 was
/// taken from. To move to another revision, download that file and change URL and hash together:
/// a hash comes from a download, never from memory. <c>scripts/download-model.ps1</c> reads both.
/// </para>
/// </summary>
public static class BuiltInModelCatalog
{
    /// <summary>Llama 3.2 3B Instruct, the default built-in model.</summary>
    public static BuiltInModelSource Llama32Instruct3B { get; } = new(
        FileName: "llama-3.2-3b-instruct-q4_k_m.gguf",
        DisplayName: "Llama 3.2 3B Instruct (Q4_K_M)",
        DownloadUrl: BuiltInModelBootstrap.DefaultDownloadUrl,
        ExpectedSizeBytes: 2_019_000_000L,
        MinimumValidBytes: 1_700_000_000L,
        Sha256: "c55a83bfb6396799337853ca69918a0b9bbb2917621078c34570bc17d20fd7a1");

    /// <summary>Llama 3.2 1B Instruct, the small alternative for low-memory machines.</summary>
    public static BuiltInModelSource Llama32Instruct1B { get; } = new(
        FileName: "llama-3.2-1b-instruct-q4_k_m.gguf",
        DisplayName: "Llama 3.2 1B Instruct (Q4_K_M)",
        DownloadUrl: "https://huggingface.co/hugging-quants/Llama-3.2-1B-Instruct-Q4_K_M-GGUF/resolve/7d1f70022fcab2038000074bd0342e03e1d8b755/llama-3.2-1b-instruct-q4_k_m.gguf",
        ExpectedSizeBytes: 808_000_000L,
        MinimumValidBytes: 700_000_000L,
        Sha256: "1d0e9419ec4e12aef73ccf4ffd122703e94c48344a96bc7c5f0f2772c2152ce3");

    /// <summary>All downloadable models.</summary>
    public static IReadOnlyList<BuiltInModelSource> All { get; } = [Llama32Instruct3B, Llama32Instruct1B];

    /// <summary>Finds the download source for a GGUF file name (case-insensitive), or null.</summary>
    public static BuiltInModelSource? Find(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        var trimmed = fileName.Trim();
        return All.FirstOrDefault(m => string.Equals(m.FileName, trimmed, StringComparison.OrdinalIgnoreCase));
    }
}
