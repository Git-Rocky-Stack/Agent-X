using System.Collections.Concurrent;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Services.Settings;
using AgentX.Core.Services.Sync;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace AgentX.Core.Services.Indexing;

/// <summary>
/// Monitors registered watch folders for new or modified files using
/// <see cref="FileSystemWatcher"/>. Detected files are debounced (500ms)
/// to coalesce rapid multiple-event notifications from the OS, then
/// imported via <see cref="IDocumentService"/>.
/// </summary>
public sealed class FileWatcherService : IFileWatcherService
{
    private readonly AgentXDbContext _db;
    private readonly IDocumentService _documentService;
    private readonly ISettingsService? _settingsService;
    private readonly ILogger _logger;

    /// <summary>
    /// Maps watch folder entity IDs to their active <see cref="FileSystemWatcher"/> instances.
    /// </summary>
    private readonly ConcurrentDictionary<long, FileSystemWatcher> _watchers = new();

    /// <summary>
    /// Maps watch folder entity IDs to their associated metadata (for filtering and collection assignment).
    /// </summary>
    private readonly ConcurrentDictionary<long, WatchFolderContext> _watcherContexts = new();

    /// <summary>
    /// Per-file debounce timers to avoid processing the same file multiple times
    /// from rapid Created/Changed event pairs that Windows commonly emits.
    /// </summary>
    private readonly ConcurrentDictionary<string, Timer> _debounceTimers = new();

    // Startup and the Settings page can both start the watchers and the catch-up scan. One caller
    // at a time, so that each folder has one watcher and is not scanned twice in parallel.
    private readonly SemaphoreSlim _initializeLock = new(1, 1);

    // A file is saved again, or found by the catch-up scan, while its import still reads it. The
    // second import would not find the document of the first one yet and add another.
    private readonly SemaphoreSlim _importLock = new(1, 1);

    /// <summary>
    /// Debounce delay in milliseconds. FileSystemWatcher often fires multiple events
    /// for a single file operation; this delay coalesces them.
    /// </summary>
    private const int DebounceDelayMs = 500;

    private volatile bool _isWatching;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsWatching => _isWatching;

    /// <inheritdoc />
    public event EventHandler<string>? FileDetected;

    public FileWatcherService(
        AgentXDbContext db,
        IDocumentService documentService,
        ILogger logger,
        ISettingsService? settingsService = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _documentService = documentService ?? throw new ArgumentNullException(nameof(documentService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settingsService = settingsService;
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FileWatcherService));
        }

        await _initializeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!await IsAutoIndexEnabledAsync())
            {
                _logger.Information("Watch folder monitoring is turned off (AutoIndexWatchFolders); not starting");
                return;
            }

            await StartWatchingAsync(ct);

            var handled = await ScanWatchFoldersAsync(ct);
            _logger.Information("Watch folder catch-up scan imported or refreshed {Count} files", handled);
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    /// <summary>
    /// Imports files added to the enabled watch folders while the app was not running and
    /// re-indexes files that changed since they were imported. Returns how many files were
    /// imported or refreshed.
    /// </summary>
    internal async Task<int> ScanWatchFoldersAsync(CancellationToken ct = default)
    {
        var folders = await _db.WatchFolders
            .AsNoTracking()
            .Where(wf => wf.IsEnabled)
            .ToListAsync(ct);

        var handled = 0;
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder.FolderPath))
            {
                _logger.Warning("Watch folder path does not exist, skipping catch-up scan: {Path}", folder.FolderPath);
                continue;
            }

            var context = CreateContext(folder);
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = folder.IncludeSubfolders,
                IgnoreInaccessible = true
            };

            foreach (var filePath in Directory.EnumerateFiles(folder.FolderPath, "*", options))
            {
                ct.ThrowIfCancellationRequested();

                if (!ShouldHandle(filePath, context))
                {
                    continue;
                }

                try
                {
                    if (await ImportOrRefreshAsync(filePath, context, ct))
                    {
                        handled++;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Failed to import file from watch folder during catch-up: {FilePath}", filePath);
                }
            }

            await MarkScannedAsync(folder.Id);
        }

        return handled;
    }

    /// <summary>
    /// Reads the AutoIndexWatchFolders setting. Without a settings service the setting's
    /// default (on) applies; when settings cannot be read, watching stays off.
    /// </summary>
    private async Task<bool> IsAutoIndexEnabledAsync()
    {
        if (_settingsService is null)
        {
            return true;
        }

        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            return settings.AutoIndexWatchFolders;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read the AutoIndexWatchFolders setting; watch folders stay off");
            return false;
        }
    }

    /// <inheritdoc />
    public async Task StartWatchingAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FileWatcherService));
        }

        _logger.Information("Starting file watcher service");

        // Load all enabled watch folders from the database
        var watchFolders = await _db.WatchFolders
            .Where(wf => wf.IsEnabled)
            .ToListAsync(ct);

        var started = 0;
        foreach (var folder in watchFolders)
        {
            try
            {
                StartWatcherForFolder(folder);
                started++;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to start watcher for folder: {FolderPath}", folder.FolderPath);
            }
        }

        _isWatching = started > 0;
        _logger.Information("File watcher service started: {Count}/{Total} folders being monitored", started, watchFolders.Count);
    }

    /// <inheritdoc />
    public Task StopWatchingAsync()
    {
        _logger.Information("Stopping file watcher service");

        StopAllWatchers();
        _isWatching = false;

        _logger.Information("File watcher service stopped");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task AddWatchFolderAsync(
        string path,
        bool includeSubfolders = true,
        string? fileTypeFilter = null,
        long? collectionId = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Watch folder path cannot be empty.", nameof(path));
        }

        var normalizedPath = Path.GetFullPath(path);

        if (!Directory.Exists(normalizedPath))
        {
            throw new DirectoryNotFoundException($"Watch folder does not exist: {normalizedPath}");
        }

        // Check for duplicate paths. Windows paths are case-insensitive (C:\Docs and c:\docs
        // are one folder), and SQLite compares text case-sensitively, so compare here; the list
        // of watch folders is short.
        var existingFolder = (await _db.WatchFolders.AsNoTracking().ToListAsync())
            .FirstOrDefault(wf => string.Equals(wf.FolderPath, normalizedPath, StringComparison.OrdinalIgnoreCase));

        if (existingFolder is not null)
        {
            throw new InvalidOperationException($"Watch folder already registered: {normalizedPath} (ID {existingFolder.Id})");
        }

        // Validate collection exists if specified
        if (collectionId.HasValue)
        {
            var collectionExists = await _db.Collections.AnyAsync(c => c.Id == collectionId.Value);
            if (!collectionExists)
            {
                throw new InvalidOperationException($"Collection with ID {collectionId.Value} not found.");
            }
        }

        // Create the entity
        var entity = new WatchFolderEntity
        {
            FolderPath = normalizedPath,
            IsEnabled = true,
            IncludeSubfolders = includeSubfolders,
            FileTypeFilter = NormalizeFileTypeFilter(fileTypeFilter),
            TargetCollectionId = collectionId,
            CreatedAt = DateTime.UtcNow,
            FilesIndexed = 0
        };

        _db.WatchFolders.Add(entity);
        await _db.SaveChangesAsync();

        _logger.Information(
            "Added watch folder: {Path} (ID {Id}, subfolders: {Subfolders}, filter: {Filter}, collection: {CollectionId})",
            normalizedPath, entity.Id, includeSubfolders, entity.FileTypeFilter ?? "all", collectionId?.ToString() ?? "none");

        // Start watching immediately
        try
        {
            StartWatcherForFolder(entity);
            _isWatching = true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to start watcher for newly added folder: {Path}", normalizedPath);
        }
    }

    /// <inheritdoc />
    public async Task RemoveWatchFolderAsync(long watchFolderId)
    {
        // Stop the watcher if active
        StopWatcherForFolder(watchFolderId);

        // Remove from database
        var entity = await _db.WatchFolders.FindAsync(watchFolderId);
        if (entity is null)
        {
            _logger.Warning("Attempted to remove non-existent watch folder: {Id}", watchFolderId);
            return;
        }

        _db.WatchFolders.Remove(entity);
        await _db.SaveChangesAsync();

        _logger.Information("Removed watch folder: {Path} (ID {Id})", entity.FolderPath, watchFolderId);

        // Update watching state
        _isWatching = !_watchers.IsEmpty;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WatchFolderEntity>> GetWatchFoldersAsync()
    {
        return await _db.WatchFolders
            .OrderBy(wf => wf.CreatedAt)
            .ToListAsync();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _logger.Debug("Disposing FileWatcherService");

        StopAllWatchers();
        ClearDebounceTimers();
    }

    // --- Private Watcher Management ---------------------------------

    /// <summary>
    /// Creates and starts a <see cref="FileSystemWatcher"/> for the given watch folder entity.
    /// </summary>
    private void StartWatcherForFolder(WatchFolderEntity entity)
    {
        if (!Directory.Exists(entity.FolderPath))
        {
            _logger.Warning("Watch folder path does not exist, skipping: {Path}", entity.FolderPath);
            return;
        }

        // Stop any existing watcher for this folder
        StopWatcherForFolder(entity.Id);

        var watcher = new FileSystemWatcher(entity.FolderPath)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
            Filter = "*.*",
            IncludeSubdirectories = entity.IncludeSubfolders,
            EnableRaisingEvents = true,
            // Use a larger buffer to reduce the chance of missing events under heavy I/O
            InternalBufferSize = 65536
        };

        // Build the context for filtering decisions in the event handlers
        var context = CreateContext(entity);

        // Wire up event handlers
        watcher.Created += (_, e) => OnFileEvent(e.FullPath, context);
        watcher.Changed += (_, e) => OnFileEvent(e.FullPath, context);
        watcher.Renamed += (_, e) => OnFileEvent(e.FullPath, context);
        watcher.Error += (_, e) => OnWatcherError(entity.Id, entity.FolderPath, e.GetException());

        _watchers[entity.Id] = watcher;
        _watcherContexts[entity.Id] = context;

        _logger.Debug(
            "Started FileSystemWatcher for folder {Path} (ID {Id}, subfolders: {Subfolders})",
            entity.FolderPath, entity.Id, entity.IncludeSubfolders);
    }

    /// <summary>
    /// Stops and disposes the watcher for a specific folder.
    /// </summary>
    private void StopWatcherForFolder(long watchFolderId)
    {
        if (_watchers.TryRemove(watchFolderId, out var watcher))
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
            _logger.Debug("Stopped FileSystemWatcher for folder ID {Id}", watchFolderId);
        }

        _watcherContexts.TryRemove(watchFolderId, out _);
    }

    /// <summary>
    /// Stops and disposes all active watchers.
    /// </summary>
    private void StopAllWatchers()
    {
        foreach (var kvp in _watchers)
        {
            kvp.Value.EnableRaisingEvents = false;
            kvp.Value.Dispose();
        }

        _watchers.Clear();
        _watcherContexts.Clear();
    }

    /// <summary>
    /// Disposes all pending debounce timers.
    /// </summary>
    private void ClearDebounceTimers()
    {
        foreach (var kvp in _debounceTimers)
        {
            kvp.Value.Dispose();
        }

        _debounceTimers.Clear();
    }

    // --- Event Handlers ---------------------------------------------

    /// <summary>
    /// Handles Created/Changed/Renamed events with debouncing.
    /// Multiple events for the same file within <see cref="DebounceDelayMs"/> are coalesced.
    /// </summary>
    private void OnFileEvent(string filePath, WatchFolderContext context)
    {
        if (_disposed) return;

        // Quick filter: only process files (not directories)
        if (Directory.Exists(filePath)) return;

        if (!ShouldHandle(filePath, context)) return;

        // Debounce: reset the timer for this file path
        var normalizedPath = Path.GetFullPath(filePath).ToLowerInvariant();

        var timer = _debounceTimers.AddOrUpdate(
            normalizedPath,
            // Factory: create a new timer.
            // Wave 4a: fire-and-forget through SafeOnDebounceElapsedAsync - async-void in a
            // Timer callback would crash the process on unhandled exceptions; the safe wrapper
            // catches faults from BOTH the body and the dictionary/path-handling prelude.
            key => new Timer(
                (object? s) => { _ = SafeOnDebounceElapsedAsync((string)s!, context); },
                filePath,
                DebounceDelayMs,
                Timeout.Infinite),
            // Update: reset the existing timer
            (_, existingTimer) =>
            {
                existingTimer.Change(DebounceDelayMs, Timeout.Infinite);
                return existingTimer;
            });
    }

    /// <summary>
    /// Wraps <see cref="OnDebounceElapsedAsync"/> so the Timer callback can fire-and-forget
    /// without leaking exceptions to the thread-pool synchronization context.
    /// </summary>
    private async Task SafeOnDebounceElapsedAsync(string filePath, WatchFolderContext context)
    {
        try
        {
            await OnDebounceElapsedAsync(filePath, context).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Debounce elapsed callback faulted for {FilePath}", filePath);
        }
    }

    /// <summary>
    /// Called after the debounce period elapses for a file. Performs the actual import.
    /// </summary>
    private async Task OnDebounceElapsedAsync(string filePath, WatchFolderContext context)
    {
        var normalizedPath = Path.GetFullPath(filePath).ToLowerInvariant();

        // Remove the debounce timer. Wave 4a: DisposeAsync awaits any in-flight
        // callback before returning - safer than blocking the thread-pool thread.
        if (_debounceTimers.TryRemove(normalizedPath, out var timer))
        {
            await timer.DisposeAsync().ConfigureAwait(false);
        }

        if (_disposed) return;

        // Verify the file still exists (it may have been a transient event)
        if (!File.Exists(filePath)) return;

        _logger.Information("File detected in watch folder: {FilePath}", filePath);
        FileDetected?.Invoke(this, filePath);

        try
        {
            await ImportOrRefreshAsync(filePath, context, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to auto-import file from watch folder: {FilePath}", filePath);
        }
    }

    /// <summary>
    /// Brings one watched file into the vault. A new file is imported; a file that is already
    /// a document is re-indexed when its size or last-write time changed since its import,
    /// instead of being imported as a second, separate document; an unchanged one is left
    /// alone. Returns true when the file was imported or refreshed.
    /// </summary>
    private async Task<bool> ImportOrRefreshAsync(string filePath, WatchFolderContext context, CancellationToken ct)
    {
        await _importLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ImportOrRefreshCoreAsync(Path.GetFullPath(filePath), context, ct).ConfigureAwait(false);
        }
        finally
        {
            _importLock.Release();
        }
    }

    private async Task<bool> ImportOrRefreshCoreAsync(string fullPath, WatchFolderContext context, CancellationToken ct)
    {
        var existing = await _db.Documents
            .AsNoTracking()
            .Where(d => d.FilePath == fullPath)
            .OrderByDescending(d => d.ImportedAt)
            .Select(d => new { d.Id, d.FileSizeBytes, d.FileModifiedAt })
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            var fileInfo = new FileInfo(fullPath);
            if (fileInfo.Length == existing.FileSizeBytes
                && fileInfo.LastWriteTimeUtc.Ticks == existing.FileModifiedAt.Ticks)
            {
                return false;
            }

            await _documentService.ReindexDocumentAsync(existing.Id, ct).ConfigureAwait(false);
            _logger.Information(
                "Watched file changed; re-indexing document {DocumentId}: {FilePath}", existing.Id, fullPath);
            return true;
        }

        if (await WasDeletedSinceAsync(fullPath, context, ct).ConfigureAwait(false))
        {
            _logger.Debug("Skipped a file whose document was deleted: {FilePath}", fullPath);
            return false;
        }

        try
        {
            // Import the file through DocumentService
            var document = await _documentService.ImportFileAsync(fullPath, context.TargetCollectionId, ct).ConfigureAwait(false);

            // Update the watch folder's stats
            await UpdateWatchFolderStatsAsync(context.WatchFolderId).ConfigureAwait(false);

            _logger.Information(
                "Auto-imported file from watch folder: {FileName} (document ID {DocumentId})",
                document.FileName, document.Id);
            return true;
        }
        catch (DuplicateDocumentException)
        {
            // Duplicate file - this is expected and not an error
            _logger.Debug("Skipped duplicate file in watch folder: {FilePath}", fullPath);
            return false;
        }
    }

    /// <summary>
    /// Whether the document of this file was deleted, here or on another computer, while the file
    /// already lay in the watched folder. The file itself stays on disk, so without this every
    /// scan would bring the document back. A file that changed, or that was put there after the
    /// deletion, is new, and a folder added after the deletion is a wish to have its files.
    /// </summary>
    private async Task<bool> WasDeletedSinceAsync(string fullPath, WatchFolderContext context, CancellationToken ct)
    {
        var fileCreatedAt = File.GetCreationTimeUtc(fullPath);
        var since = fileCreatedAt > context.WatchedSince ? fileCreatedAt : context.WatchedSince;

        // The file is only read when a deletion could concern it
        if (!await _db.Deletions
                .AnyAsync(d => d.Kind == DeletedKinds.Document && d.DeletedAt > since, ct)
                .ConfigureAwait(false))
        {
            return false;
        }

        var file = await FileFingerprint.ReadAsync(fullPath, ct).ConfigureAwait(false);
        var key = SyncNaturalKeys.ForDocument(file.ContentHash, fullPath, Path.GetFileName(fullPath));
        var deletion = await DeletionLog
            .FindAsync(_db, DeletedKinds.Document, DeletionLog.DigestOf(key), ct)
            .ConfigureAwait(false);
        return deletion is not null && deletion.DeletedAt > since;
    }

    /// <summary>
    /// Whether a file in a watch folder should be imported: it has an extension, passes the
    /// folder's extension filter, and a processor can read it.
    /// </summary>
    private bool ShouldHandle(string filePath, WatchFolderContext context)
    {
        // Check extension against the watcher's filter
        var extension = Path.GetExtension(filePath);
        if (string.IsNullOrEmpty(extension))
        {
            return false;
        }

        // If the watch folder has an extension filter, check against it
        if (context.AllowedExtensions is not null && context.AllowedExtensions.Count > 0
            && !context.AllowedExtensions.Contains(extension))
        {
            return false;
        }

        // Check if any registered processor can handle this file type
        return _documentService.CanProcess(filePath);
    }

    private static WatchFolderContext CreateContext(WatchFolderEntity entity) => new()
    {
        WatchFolderId = entity.Id,
        TargetCollectionId = entity.TargetCollectionId,
        WatchedSince = entity.CreatedAt,
        AllowedExtensions = ParseFileTypeFilter(entity.FileTypeFilter)
    };

    /// <summary>
    /// Handles FileSystemWatcher errors (e.g., buffer overflow, access denied).
    /// </summary>
    private void OnWatcherError(long watchFolderId, string folderPath, Exception exception)
    {
        _logger.Error(exception, "FileSystemWatcher error for folder {Path} (ID {Id})", folderPath, watchFolderId);

        // Attempt to restart the watcher after a brief delay
        _ = Task.Run(async () =>
        {
            await Task.Delay(2000);

            if (_disposed) return;

            try
            {
                var entity = await _db.WatchFolders.FindAsync(watchFolderId);
                if (entity is not null && entity.IsEnabled)
                {
                    _logger.Information("Attempting to restart watcher for folder {Path}", folderPath);
                    StartWatcherForFolder(entity);
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to restart watcher for folder {Path}", folderPath);
            }
        });
    }

    // --- Private Helpers ---------------------------------------------

    /// <summary>
    /// Increments the FilesIndexed counter for a watch folder.
    /// </summary>
    private async Task UpdateWatchFolderStatsAsync(long watchFolderId)
    {
        try
        {
            var entity = await _db.WatchFolders.FindAsync(watchFolderId);
            if (entity is not null)
            {
                entity.FilesIndexed++;
                entity.LastScanAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to update stats for watch folder {Id}", watchFolderId);
        }
    }

    /// <summary>
    /// Records when a watch folder was last scanned.
    /// </summary>
    private async Task MarkScannedAsync(long watchFolderId)
    {
        try
        {
            var entity = await _db.WatchFolders.FindAsync(watchFolderId);
            if (entity is not null)
            {
                entity.LastScanAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to record the scan time of watch folder {Id}", watchFolderId);
        }
    }

    /// <summary>
    /// Normalizes a file type filter string (e.g., "pdf, docx, txt" -> "pdf,docx,txt").
    /// </summary>
    private static string? NormalizeFileTypeFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return null;
        }

        var extensions = filter
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ext => ext.TrimStart('.').ToLowerInvariant())
            .Where(ext => !string.IsNullOrEmpty(ext))
            .Distinct();

        var normalized = string.Join(",", extensions);
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    /// <summary>
    /// Parses a comma-separated file type filter into a set of extensions (with leading dots).
    /// Returns null if the filter is empty (meaning "accept all supported types").
    /// </summary>
    private static HashSet<string>? ParseFileTypeFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return null;
        }

        var extensions = filter
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ext =>
            {
                var trimmed = ext.TrimStart('.').ToLowerInvariant();
                return "." + trimmed;
            })
            .Where(ext => ext.Length > 1);

        var set = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
        return set.Count > 0 ? set : null;
    }

    // --- Internal Types ---------------------------------------------

    /// <summary>
    /// Holds runtime context for a watch folder, used by event handlers
    /// to make filtering and routing decisions without database access.
    /// </summary>
    private sealed class WatchFolderContext
    {
        public long WatchFolderId { get; init; }
        public long? TargetCollectionId { get; init; }
        public DateTime WatchedSince { get; init; }
        public HashSet<string>? AllowedExtensions { get; init; }
    }
}
