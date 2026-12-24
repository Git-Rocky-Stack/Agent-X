using Serilog;

namespace AgentX.Core.Services.Sync.Transport;

/// <summary>
/// File-system implementation of <see cref="ISyncTransport"/>.
/// </summary>
public sealed class SyncTransport : ISyncTransport
{
    // -- Constants -------------------------------------------------------------

    private const string SyncFileExtension = ".axs";
    private const string SyncFilePrefix = "agentx-sync-";
    private const string UnfinishedExtension = ".tmp";

    // -- Fields ----------------------------------------------------------------

    private readonly ILogger _log;

    // -- Constructor -----------------------------------------------------------

    /// <summary>
    /// Initialises a new <see cref="SyncTransport"/>.
    /// </summary>
    /// <param name="logger">Serilog logger instance.</param>
    public SyncTransport(ILogger logger)
    {
        _log = (logger ?? throw new ArgumentNullException(nameof(logger)))
               .ForContext<SyncTransport>();

        _log.Debug("SyncTransport initialised");
    }

    // -- ISyncTransport: WriteSyncFileAsync ------------------------------------

    /// <inheritdoc />
    public async Task<string> WriteSyncFileAsync(
        string syncFolderPath,
        string deviceId,
        DateTime exportedAt,
        byte[] data,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);

        EnsureFolderExists(syncFolderPath);

        var fileName = BuildSyncFileName(deviceId, exportedAt);
        var filePath = Path.Combine(syncFolderPath, fileName);

        // Written under another name first: a computer that scans the folder meanwhile, or a cloud
        // client that uploads it, must not meet half a package
        var unfinishedPath = filePath + UnfinishedExtension;
        try
        {
            await File.WriteAllBytesAsync(unfinishedPath, data, ct).ConfigureAwait(false);
            File.Move(unfinishedPath, filePath);
        }
        catch
        {
            DeleteQuietly(unfinishedPath);
            throw;
        }

        _log.Debug(
            "SyncTransport.WriteSyncFileAsync: wrote {FileName} ({Bytes} bytes)",
            fileName, data.Length);

        return filePath;
    }

    // -- ISyncTransport: ListPeerFiles, ReadSyncFileAsync ----------------------

    /// <inheritdoc />
    public IReadOnlyList<string> ListPeerFiles(string syncFolderPath, string localDeviceId)
    {
        if (!Directory.Exists(syncFolderPath))
        {
            _log.Warning(
                "SyncTransport.ListPeerFiles: sync folder does not exist. Path={Path}",
                syncFolderPath);
            return [];
        }

        return Directory
            .EnumerateFiles(syncFolderPath, $"{SyncFilePrefix}*{SyncFileExtension}")
            .Select(path => Path.GetFileName(path))
            .Where(name => !name.Contains(localDeviceId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name[(name.LastIndexOf('-') + 1)..], StringComparer.Ordinal) // the time it was written
            .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <inheritdoc />
    public Task<byte[]> ReadSyncFileAsync(string syncFolderPath, string fileName, CancellationToken ct) =>
        File.ReadAllBytesAsync(Path.Combine(syncFolderPath, fileName), ct);

    // -- ISyncTransport: EnsureFolderExists ------------------------------------

    /// <inheritdoc />
    public void EnsureFolderExists(string syncFolderPath)
    {
        try
        {
            Directory.CreateDirectory(syncFolderPath);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Cannot create or access the sync folder at '{syncFolderPath}'.", ex);
        }
    }

    private void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "SyncTransport: could not delete the unfinished {File}", Path.GetFileName(path));
        }
    }

    // -- Private: file naming --------------------------------------------------

    /// <summary>
    /// Builds the canonical sync file name:
    /// <c>agentx-sync-{deviceId}-{exportedAt:yyyyMMddHHmmssffff}.axs</c>
    /// The sub-second component avoids collisions when multiple exports occur within
    /// the same second.
    /// </summary>
    internal static string BuildSyncFileName(string deviceId, DateTime exportedAt) =>
        $"{SyncFilePrefix}{deviceId}-{exportedAt:yyyyMMddHHmmssffff}{SyncFileExtension}";
}
