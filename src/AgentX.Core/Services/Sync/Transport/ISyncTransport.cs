namespace AgentX.Core.Services.Sync.Transport;

/// <summary>
/// The shared folder of Collaborative Sync: writes this computer's packages (.axs files) into it
/// and finds and reads those of the others. A package stays where it is once it is written, because
/// every other computer has to read it; which ones were read is remembered on each computer.
/// </summary>
public interface ISyncTransport
{
    /// <summary>
    /// Writes the given encrypted payload to a new package named
    /// <c>agentx-sync-{deviceId}-{timestamp:yyyyMMddHHmmssffff}.axs</c>. It appears under that name
    /// only when it is complete.
    /// </summary>
    /// <param name="syncFolderPath">Absolute path to the shared sync folder.</param>
    /// <param name="deviceId">Stable device identifier for file naming.</param>
    /// <param name="exportedAt">UTC timestamp to embed in the filename.</param>
    /// <param name="data">Fully encrypted file payload (header + ciphertext).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The full path of the written file.</returns>
    Task<string> WriteSyncFileAsync(
        string syncFolderPath,
        string deviceId,
        DateTime exportedAt,
        byte[] data,
        CancellationToken ct);

    /// <summary>
    /// The names of the packages in the folder that other devices wrote, oldest first. Empty when the
    /// folder does not exist.
    /// </summary>
    /// <param name="syncFolderPath">Absolute path to the shared sync folder.</param>
    /// <param name="localDeviceId">This installation's device ID, whose own packages are left out.</param>
    IReadOnlyList<string> ListPeerFiles(string syncFolderPath, string localDeviceId);

    /// <summary>Reads the encrypted content of a package.</summary>
    /// <param name="syncFolderPath">Absolute path to the shared sync folder.</param>
    /// <param name="fileName">A name <see cref="ListPeerFiles"/> returned.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<byte[]> ReadSyncFileAsync(string syncFolderPath, string fileName, CancellationToken ct);

    /// <summary>
    /// Validates that the sync folder exists (creates it if necessary) and is
    /// accessible for read/write operations.
    /// </summary>
    /// <param name="syncFolderPath">Absolute path to validate.</param>
    void EnsureFolderExists(string syncFolderPath);
}
