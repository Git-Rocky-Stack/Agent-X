using AgentX.Core.Helpers;

namespace AgentX.Core.Documents;

/// <summary>
/// What a document records about the version of its source file that was read: duplicates are
/// found by the hash, changes by the size and write time.
/// </summary>
internal sealed record FileFingerprint(string ContentHash, long SizeBytes, DateTime ModifiedAtUtc)
{
    /// <summary>
    /// Reads the fingerprint of a file. Take it before extracting the text: a file saved
    /// meanwhile then differs from its document and is recognised as changed.
    /// </summary>
    public static async Task<FileFingerprint> ReadAsync(string filePath, CancellationToken ct)
    {
        var info = new FileInfo(filePath);
        var size = info.Length;
        var modifiedAt = info.LastWriteTimeUtc;
        var hash = await HashHelper.ComputeFileHashAsync(filePath, ct).ConfigureAwait(false);
        return new FileFingerprint(hash, size, modifiedAt);
    }
}
