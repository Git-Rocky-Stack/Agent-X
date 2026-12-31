using System.Text.Json;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Data.VectorDb;
using AgentX.Core.Documents.Models;
using AgentX.Core.Documents.Processors;
using AgentX.Core.Helpers;
using AgentX.Core.Search;
using AgentX.Core.Services.Plugins;
using AgentX.Core.Services.Search;
using AgentX.Core.Services.Settings;
using AgentX.Core.Services.Sync;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace AgentX.Core.Documents;

/// <summary>
/// Orchestrates document import: validates files, extracts text via the appropriate
/// <see cref="IDocumentProcessor"/>, and persists <see cref="DocumentEntity"/> records
/// with status "pending". Chunking and embedding are handled downstream by the indexing pipeline.
/// </summary>
public sealed class DocumentService : IDocumentService
{
    /// <summary>
    /// The metadata key under which an import records where the content came from. The web
    /// import uses the same key.
    /// </summary>
    private const string SourceUrlKey = "sourceUrl";

    private readonly AgentXDbContext _db;
    private readonly IReadOnlyList<IDocumentProcessor> _processors;
    private readonly IPluginDocumentProcessorSource? _pluginProcessors;
    private readonly ISettingsService _settingsService;
    private readonly IVectorStore? _vectorStore;
    private readonly IKeywordSearchService? _keywordSearchService;
    private readonly ISearchCacheService? _searchCacheService;
    private readonly ILogger _logger;

    /// <summary>
    /// Lazily computed union of all supported extensions across every registered processor.
    /// </summary>
    private readonly Lazy<IReadOnlySet<string>> _allSupportedExtensions;

    /// <inheritdoc />
    public event EventHandler<DocumentPendingIndexingEventArgs>? DocumentPendingIndexing;

    public DocumentService(
        AgentXDbContext db,
        IEnumerable<IDocumentProcessor> processors,
        ISettingsService settingsService,
        ILogger logger,
        IVectorStore? vectorStore = null,
        IKeywordSearchService? keywordSearchService = null,
        ISearchCacheService? searchCacheService = null,
        IPluginDocumentProcessorSource? pluginProcessors = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _processors = (processors ?? throw new ArgumentNullException(nameof(processors))).ToList().AsReadOnly();
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _vectorStore = vectorStore;
        _keywordSearchService = keywordSearchService;
        _searchCacheService = searchCacheService;
        _pluginProcessors = pluginProcessors;

        _allSupportedExtensions = new Lazy<IReadOnlySet<string>>(() =>
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var processor in _processors)
            {
                foreach (var ext in processor.SupportedExtensions)
                {
                    set.Add(ext);
                }
            }
            return set;
        });
    }

    /// <inheritdoc />
    public Task<DocumentEntity> ImportFileAsync(
        string filePath,
        long? collectionId = null,
        CancellationToken ct = default)
        => ImportFileCoreAsync(filePath, collectionId, allowDuplicate: false, ct);

    /// <summary>
    /// Imports one file. When <paramref name="allowDuplicate"/> is false, a file whose content
    /// matches an existing document throws <see cref="DuplicateDocumentException"/>; when true
    /// (the user explicitly chose to import duplicates) it is imported as a separate document.
    /// </summary>
    private async Task<DocumentEntity> ImportFileCoreAsync(
        string filePath,
        long? collectionId,
        bool allowDuplicate,
        CancellationToken ct)
    {
        // 1. Validate file exists
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"The file does not exist: {filePath}", filePath);
        }

        var extension = Path.GetExtension(filePath);
        if (string.IsNullOrEmpty(extension))
        {
            throw new InvalidOperationException($"Cannot determine file type for: {filePath}");
        }

        // 2. Compute file hash for duplicate detection
        _logger.Debug("Computing hash for file: {FilePath}", filePath);
        var file = await FileFingerprint.ReadAsync(filePath, ct);

        // 3. Check for duplicate by content hash
        if (!allowDuplicate)
        {
            await ThrowIfDuplicateAsync(file.ContentHash, filePath);
        }

        // 4. Find the appropriate processor
        var processor = FindProcessorFor(filePath);
        if (processor is null)
        {
            throw new NotSupportedException(
                $"No processor found for file type '{extension}'. Supported types: {string.Join(", ", GetSupportedExtensions())}");
        }

        // 5. Extract text and metadata. A file the processor cannot read (encrypted, corrupt,
        //    no text layer) is still recorded, as a failed document carrying the reason, so
        //    the problem is visible in the vault instead of importing as a zero-word success.
        _logger.Debug("Processing file with {Processor}: {FilePath}", processor.GetType().Name, filePath);
        var (processed, extractionError) = await TryExtractAsync(processor, filePath, ct);

        // 6. Create DocumentEntity
        var entity = new DocumentEntity
        {
            FileName = Path.GetFileName(filePath),
            FilePath = Path.GetFullPath(filePath),
            FileType = extension.TrimStart('.').ToLowerInvariant(),
            MimeType = GetMimeType(extension),
            FileSizeBytes = file.SizeBytes,
            ContentHash = file.ContentHash,
            ImportedAt = DateTime.UtcNow,
            FileModifiedAt = file.ModifiedAtUtc,
            IndexingStatus = extractionError is null ? "pending" : "failed",
            IndexingError = extractionError,
            PageCount = processed?.PageCount ?? 0,
            WordCount = processed?.WordCount ?? 0,
            ExtractedTitle = processed?.ExtractedTitle,
            Language = processed?.Language,
            MetadataJson = SerializeMetadata(processed?.Metadata)
        };

        using (_db.EnterDatabaseGate())
        {
            // Another import of the same content can have finished while the text was read
            if (!allowDuplicate)
            {
                await ThrowIfDuplicateAsync(file.ContentHash, filePath).ConfigureAwait(false);
            }

            _db.Documents.Add(entity);
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        if (extractionError is null)
        {
            _logger.Information(
                "Imported document: {FileName} (ID {DocumentId}, {FileType}, {WordCount} words, {PageCount} pages)",
                entity.FileName, entity.Id, entity.FileType, entity.WordCount, entity.PageCount);
        }
        else
        {
            _logger.Warning(
                "Imported document {FileName} (ID {DocumentId}) as failed: {Error}",
                entity.FileName, entity.Id, extractionError);
        }

        // 7. Associate with collection if specified
        if (collectionId.HasValue)
        {
            if (!await AddToCollectionAsync(entity.Id, collectionId.Value, ct))
            {
                _logger.Warning("Collection {CollectionId} not found; skipping collection association", collectionId.Value);
            }
            else
            {
                _logger.Debug(
                    "Associated document {DocumentId} with collection {CollectionId}",
                    entity.Id, collectionId.Value);
            }
        }

        if (processed is not null)
        {
            RaisePendingIndexing(entity.Id, processed);
        }

        return entity;
    }

    /// <inheritdoc />
    public async Task<DocumentEntity> ImportExternalContentAsync(
        string filePath,
        string fileTypeOverride,
        string displayName,
        string? sourceUrl = null,
        long? collectionId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileTypeOverride);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"The file does not exist: {filePath}", filePath);
        }

        // Find a processor for the file (typically TextProcessor for .txt temp files)
        var processor = FindProcessorFor(filePath);
        if (processor is null)
        {
            throw new NotSupportedException(
                $"No processor found for file '{filePath}'. Supported types: {string.Join(", ", GetSupportedExtensions())}");
        }

        var file = await FileFingerprint.ReadAsync(filePath, ct);
        var (processed, extractionError) = await TryExtractAsync(processor, filePath, ct);

        // Store the source URL in metadata if provided
        var metadata = processed?.Metadata ?? new DocumentMetadata();
        if (!string.IsNullOrWhiteSpace(sourceUrl))
        {
            metadata.Custom[SourceUrlKey] = sourceUrl;
        }

        var metadataJson = SerializeMetadata(metadata);

        var entity = new DocumentEntity
        {
            FileName = displayName,
            FilePath = Path.GetFullPath(filePath),
            FileType = fileTypeOverride, // Preserve semantic type (CalendarEvent, EmailMessage, etc.)
            MimeType = "text/plain",
            FileSizeBytes = file.SizeBytes,
            ContentHash = file.ContentHash,
            ImportedAt = DateTime.UtcNow,
            FileModifiedAt = file.ModifiedAtUtc,
            IndexingStatus = extractionError is null ? "pending" : "failed",
            IndexingError = extractionError,
            PageCount = processed?.PageCount ?? 0,
            WordCount = processed?.WordCount ?? 0,
            ExtractedTitle = displayName,
            Language = processed?.Language,
            MetadataJson = metadataJson,
        };

        _db.Documents.Add(entity);
        await _db.SaveChangesAsync(ct);

        _logger.Information(
            "Imported external content: {DisplayName} (ID {DocumentId}, Type={FileType}, {WordCount} words, status {Status})",
            displayName, entity.Id, entity.FileType, entity.WordCount, entity.IndexingStatus);

        // Associate with collection if specified
        if (collectionId.HasValue)
        {
            await AddToCollectionAsync(entity.Id, collectionId.Value, ct);
        }

        if (processed is not null)
        {
            RaisePendingIndexing(entity.Id, processed);
        }

        return entity;
    }

    /// <inheritdoc />
    public async Task<DocumentEntity> ImportPreparedDocumentAsync(
        DocumentEntity document,
        long? collectionId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(document.ContentHash);

        CollectionEntity? collection = null;

        // One gate from the check to the save, so that no other import adds the same content
        using (_db.EnterDatabaseGate())
        {
            // The same duplicate rule as file imports: identical content is one document.
            await ThrowIfDuplicateAsync(document.ContentHash, document.FileName).ConfigureAwait(false);

            if (collectionId.HasValue)
            {
                collection = await _db.Collections.FirstOrDefaultAsync(c => c.Id == collectionId.Value, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Collection {collectionId.Value} was not found.");
            }

            _db.Documents.Add(document);

            if (collection is not null)
            {
                _db.DocumentCollections.Add(new DocumentCollectionEntity
                {
                    Document = document,
                    CollectionId = collection.Id,
                    AddedAt = DateTime.UtcNow
                });

                collection.DocumentCount += 1;
                collection.UpdatedAt = DateTime.UtcNow;
            }

            // One save for the document, its link and the count. A failed save is discarded by
            // the context, so nothing of this import stays pending for a later save.
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        _logger.Information(
            "Imported document {FileName} (ID {DocumentId}, {FileType}), collection {CollectionId}",
            document.FileName, document.Id, document.FileType, collection?.Id);

        if (document.IndexingStatus == "pending")
        {
            RaisePendingIndexing(document.Id, extracted: null);
        }

        return document;
    }

    private async Task ThrowIfDuplicateAsync(string contentHash, string source)
    {
        var existing = await GetDocumentByHashAsync(contentHash).ConfigureAwait(false);
        if (existing is not null)
        {
            _logger.Information(
                "Duplicate detected: {Source} matches existing document {DocumentId} ({FileName})",
                source, existing.Id, existing.FileName);
            throw new DuplicateDocumentException(existing.Id, existing.FileName);
        }
    }

    /// <summary>
    /// Links a document to a collection and keeps the collection's denormalized
    /// <see cref="CollectionEntity.DocumentCount"/> in step. Returns false when the collection
    /// does not exist.
    /// </summary>
    private async Task<bool> AddToCollectionAsync(long documentId, long collectionId, CancellationToken ct)
    {
        var collection = await _db.Collections.FirstOrDefaultAsync(c => c.Id == collectionId, ct);
        if (collection is null)
        {
            return false;
        }

        _db.DocumentCollections.Add(new DocumentCollectionEntity
        {
            DocumentId = documentId,
            CollectionId = collectionId,
            AddedAt = DateTime.UtcNow
        });

        collection.DocumentCount += 1;
        collection.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Runs the processor, turning an extraction failure into an error message instead of an
    /// exception so the caller can record the document as failed with that reason.
    /// Cancellation still propagates.
    /// </summary>
    private async Task<(ProcessedDocument? Processed, string? Error)> TryExtractAsync(
        IDocumentProcessor processor,
        string filePath,
        CancellationToken ct)
    {
        try
        {
            return (await processor.ProcessAsync(filePath, ct), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning(ex, "Text extraction failed for {FilePath}", filePath);
            return (null, DescribeExtractionFailure(ex));
        }
    }

    /// <summary>
    /// User-facing reason for a failed extraction. Processor messages are already written
    /// for the user; anything else gets a prefix that says which step failed.
    /// </summary>
    private static string DescribeExtractionFailure(Exception ex)
        => ex is DocumentExtractionException ? ex.Message : $"Text extraction failed: {ex.Message}";

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentEntity>> ImportFilesAsync(
        IReadOnlyList<string> filePaths,
        long? collectionId = null,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        var report = await ImportFilesWithReportAsync(filePaths, collectionId, allowDuplicates: false, progress, ct);
        return report.Imported.AsReadOnly();
    }

    /// <inheritdoc />
    public async Task<DocumentImportReport> ImportFilesWithReportAsync(
        IReadOnlyList<string> filePaths,
        long? collectionId = null,
        bool allowDuplicates = false,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        var report = new DocumentImportReport();
        if (filePaths is null || filePaths.Count == 0)
        {
            return report;
        }

        var completed = 0;

        foreach (var filePath in filePaths)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var entity = await ImportFileCoreAsync(filePath, collectionId, allowDuplicates, ct);
                report.Imported.Add(entity);
            }
            catch (DuplicateDocumentException ex)
            {
                report.Duplicates.Add(new DocumentImportDuplicate(filePath, ex.ExistingDocumentId, ex.ExistingFileName));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Record and continue with the remaining files rather than aborting the batch
                _logger.Warning(ex, "Failed to import file: {FilePath}", filePath);
                report.Failed.Add(DocumentImportFailure.From(filePath, ex));
            }

            completed++;
            progress?.Report(completed);
        }

        _logger.Information(
            "Batch import completed: {Imported}/{Total} files imported ({ExtractionFailed} without readable text), {Duplicates} duplicates skipped, {Failed} failed",
            report.Imported.Count, filePaths.Count, report.ExtractionFailedCount, report.Duplicates.Count, report.Failed.Count);
        return report;
    }

    /// <inheritdoc />
    public async Task<DocumentEntity?> GetDocumentAsync(long documentId)
    {
        return await _db.Documents
            .Include(d => d.DocumentCollections)
            .Include(d => d.DocumentTags)
            .FirstOrDefaultAsync(d => d.Id == documentId);
    }

    /// <inheritdoc />
    public async Task<string?> GetDocumentPreviewTextAsync(long documentId, int maxChars = 1800, CancellationToken ct = default)
    {
        var boundedChars = Math.Clamp(maxChars, 200, 4000);

        var summary = await _db.Documents
            .AsNoTracking()
            .Where(document => document.Id == documentId)
            .Select(document => document.Summary)
            .FirstOrDefaultAsync(ct);

        if (!string.IsNullOrWhiteSpace(summary))
        {
            return Excerpt.Cut(summary.Trim(), boundedChars);
        }

        var chunkContent = await _db.DocumentChunks
            .AsNoTracking()
            .Where(chunk => chunk.DocumentId == documentId)
            .OrderBy(chunk => chunk.ChunkIndex)
            .Select(chunk => chunk.Content)
            .FirstOrDefaultAsync(ct);

        return string.IsNullOrWhiteSpace(chunkContent) ? null : Excerpt.Cut(chunkContent.Trim(), boundedChars);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DocumentEntity>> GetAllDocumentsAsync(
        string? fileTypeFilter = null,
        string? statusFilter = null)
    {
        // Delegate to the extended overload with default parameters
        return GetAllDocumentsAsync(fileTypeFilter, statusFilter,
            tagFilter: null, collectionId: null,
            importedAfter: null, importedBefore: null,
            sortBy: null, ct: default);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentEntity>> GetAllDocumentsAsync(
        string? fileTypeFilter = null,
        string? statusFilter = null,
        string? tagFilter = null,
        long? collectionId = null,
        DateTime? importedAfter = null,
        DateTime? importedBefore = null,
        string? sortBy = null,
        CancellationToken ct = default)
    {
        IQueryable<DocumentEntity> query = _db.Documents.AsNoTracking();

        // File type filter: one type, or a family of them (DocumentFileTypeFilter).
        if (!string.IsNullOrWhiteSpace(fileTypeFilter))
        {
            var fileTypes = DocumentFileTypeFilter.Resolve(fileTypeFilter).ToArray();
            query = query.Where(d => fileTypes.Contains(d.FileType.ToLower()));
        }

        // Status filter
        if (!string.IsNullOrWhiteSpace(statusFilter))
        {
            var normalizedStatus = statusFilter.ToLowerInvariant();
            query = normalizedStatus == DocumentStatusFilter.NotIndexed
                ? query.Where(d => d.IndexingStatus != "completed")
                : query.Where(d => d.IndexingStatus == normalizedStatus);
        }

        // Tag filter: join through DocumentTags -> Tags
        if (!string.IsNullOrWhiteSpace(tagFilter))
        {
            var normalizedTag = tagFilter.Trim().ToLowerInvariant();
            query = query.Where(d =>
                d.DocumentTags.Any(dt => dt.Tag.Name.ToLower() == normalizedTag));
        }

        // Collection filter: join through DocumentCollections
        if (collectionId.HasValue)
        {
            query = query.Where(d =>
                d.DocumentCollections.Any(dc => dc.CollectionId == collectionId.Value));
        }

        // Date range filters
        if (importedAfter.HasValue)
        {
            query = query.Where(d => d.ImportedAt >= importedAfter.Value);
        }

        if (importedBefore.HasValue)
        {
            query = query.Where(d => d.ImportedAt <= importedBefore.Value);
        }

        // Sorting
        var sort = (sortBy ?? "date").ToLowerInvariant();
        query = sort switch
        {
            "name" => query.OrderBy(d => d.FileName),
            "size" => query.OrderByDescending(d => d.FileSizeBytes),
            "type" => query.OrderBy(d => d.FileType).ThenByDescending(d => d.ImportedAt),
            _ => query.OrderByDescending(d => d.ImportedAt), // "date" or default
        };

        return await query.ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentEntity>> GetRecentDocumentsAsync(int limit = 5, CancellationToken ct = default)
    {
        var normalizedLimit = Math.Max(1, limit);

        return await _db.Documents
            .AsNoTracking()
            .OrderByDescending(d => d.ImportedAt)
            .Take(normalizedLimit)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public Task DeleteDocumentAsync(long documentId) => DeleteDocumentAsync(documentId, deletedElsewhereAt: null);

    /// <inheritdoc />
    public Task<bool> DeleteDocumentForSyncAsync(long documentId, DateTime deletedAt) =>
        DeleteDocumentAsync(documentId, deletedElsewhereAt: deletedAt);

    private async Task<bool> DeleteDocumentAsync(long documentId, DateTime? deletedElsewhereAt)
    {
        var deletedHere = deletedElsewhereAt is null;
        var document = await _db.Documents
            .FirstOrDefaultAsync(d => d.Id == documentId);

        if (document is null)
        {
            _logger.Warning("Attempted to delete non-existent document: {DocumentId}", documentId);
            return true;
        }

        // One gate from reading the chunk ids to deleting the rows: the indexer writes a
        // document's chunks and keyword rows in the background, and whatever it added in
        // between would survive the document.
        List<long> chunkIds;
        using (_db.EnterDatabaseGate())
        {
            // Asked here and not before, or a note made in between would go with the document
            if (deletedElsewhereAt is { } at
                && (await _db.Documents.AnyAsync(d => d.Id == documentId && d.ImportedAt > at).ConfigureAwait(false)
                    || await _db.Annotations.AnyAsync(a => a.DocumentId == documentId && a.UpdatedAt > at).ConfigureAwait(false)))
            {
                return false;
            }

            chunkIds = await GetChunkIdsAsync(documentId).ConfigureAwait(false);

            // Keyword hits carry their indexed text straight into search results and RAG
            // prompts, so FTS rows left behind would keep serving the deleted document's text.
            await RemoveFromKeywordIndexAsync(documentId, "delete").ConfigureAwait(false);

            // Keep the denormalized document count of every collection it belonged to in step.
            var collectionIds = await _db.DocumentCollections
                .AsNoTracking()
                .Where(dc => dc.DocumentId == documentId)
                .Select(dc => dc.CollectionId)
                .ToListAsync().ConfigureAwait(false);

            if (collectionIds.Count > 0)
            {
                var collections = await _db.Collections
                    .Where(c => collectionIds.Contains(c.Id))
                    .ToListAsync().ConfigureAwait(false);

                foreach (var collection in collections)
                {
                    collection.DocumentCount = Math.Max(0, collection.DocumentCount - 1);
                    if (deletedHere)
                    {
                        collection.UpdatedAt = DateTime.UtcNow;
                    }
                }
            }

            if (deletedHere)
            {
                await DeletionLog.StageDocumentAsync(_db, document).ConfigureAwait(false);
            }

            // Tracked dependents are removed by EF, the rest by the database cascade.
            _db.Documents.Remove(document);
            await _db.SaveChangesAsync().ConfigureAwait(false);

            // The cascade only runs when the connection enforces foreign keys, so sweep up any
            // rows that survived. Tracked instances were already removed by SaveChanges above,
            // so these set-based deletes cannot conflict with the change tracker.
            await _db.DocumentChunks.Where(c => c.DocumentId == documentId).ExecuteDeleteAsync().ConfigureAwait(false);
            await _db.DocumentCollections.Where(dc => dc.DocumentId == documentId).ExecuteDeleteAsync().ConfigureAwait(false);
            await _db.DocumentTags.Where(dt => dt.DocumentId == documentId).ExecuteDeleteAsync().ConfigureAwait(false);
            await _db.Annotations.Where(a => a.DocumentId == documentId).ExecuteDeleteAsync().ConfigureAwait(false);
        }

        await RemoveVectorsAsync(documentId, chunkIds, "delete");

        // Cached result sets may still reference the deleted document.
        _searchCacheService?.InvalidateForDocument(documentId);

        _logger.Information("Deleted document: {FileName} (ID {DocumentId})", document.FileName, documentId);
        return true;
    }

    private Task<List<long>> GetChunkIdsAsync(long documentId, CancellationToken ct = default) =>
        _db.DocumentChunks
            .AsNoTracking()
            .Where(c => c.DocumentId == documentId)
            .Select(c => c.Id)
            .ToListAsync(ct);

    /// <summary>
    /// Removes the vectors of chunks whose rows are already gone. The order matters: the indexer
    /// stores a vector first and then marks its chunk, and takes the vector back when the chunk
    /// no longer exists. With the rows deleted first, every vector is removed either here or
    /// there. That is also why all chunks count, not only those marked as embedded. Non-fatal:
    /// the caller's primary operation has succeeded.
    /// </summary>
    private async Task RemoveVectorsAsync(
        long documentId, IReadOnlyList<long> chunkIds, string operation, CancellationToken ct = default)
    {
        if (_vectorStore is null || chunkIds.Count == 0)
        {
            return;
        }

        try
        {
            await _vectorStore.DeleteEmbeddingsForDocumentAsync(documentId, chunkIds, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.Error(ex, "Failed to delete the vectors of document {DocumentId} during {Operation}", documentId, operation);
        }
    }

    /// <summary>
    /// Removes a document's rows from the FTS5 keyword index. Non-fatal: the caller's
    /// primary operation proceeds even when the index cannot be updated.
    /// </summary>
    private async Task RemoveFromKeywordIndexAsync(long documentId, string operation, CancellationToken ct = default)
    {
        if (_keywordSearchService is null)
        {
            return;
        }

        try
        {
            await _keywordSearchService.RemoveDocumentFromFtsAsync(documentId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to remove document {DocumentId} from the keyword index during {Operation}",
                documentId, operation);
        }
    }

    /// <inheritdoc />
    public async Task<bool> SetExtractedTitleAsync(long documentId, string title, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var document = await _db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document is null)
        {
            return false;
        }

        document.ExtractedTitle = title.Trim();
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <inheritdoc />
    public async Task ReindexDocumentAsync(long documentId, CancellationToken ct = default)
    {
        var document = await _db.Documents
            .FirstOrDefaultAsync(d => d.Id == documentId, ct);

        if (document is null)
        {
            throw new InvalidOperationException($"Document with ID {documentId} not found.");
        }

        // Verify the source file still exists
        if (!File.Exists(document.FilePath))
        {
            await MarkFailedAsync(document, $"Source file no longer exists: {document.FilePath}");
            throw new FileNotFoundException($"Source file no longer exists: {document.FilePath}", document.FilePath);
        }

        var processor = FindProcessorFor(document.FilePath);
        if (processor is null)
        {
            var error = $"No processor found for file type: {Path.GetExtension(document.FilePath)}";
            await MarkFailedAsync(document, error);
            throw new NotSupportedException(error);
        }

        // Hash and extract BEFORE touching the existing index data. If either throws, the
        // document keeps its current chunks and vectors, and no half-finished deletes are
        // left pending in the shared change tracker for some later SaveChanges to flush.
        FileFingerprint file;
        ProcessedDocument processed;
        try
        {
            file = await FileFingerprint.ReadAsync(document.FilePath, ct);
            processed = await processor.ProcessAsync(document.FilePath, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning(ex, "Re-index of document {DocumentId} failed during text extraction", documentId);
            await MarkFailedAsync(document, DescribeExtractionFailure(ex));
            throw;
        }

        // Extraction succeeded: remove the previous version's index data and hand the document
        // back to the queue in one step, so a failure keeps the previous version searchable and
        // the indexer, which may be working on this document, sees either all of it or nothing.
        List<long> chunkIds;
        using (_db.EnterDatabaseGate())
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

            chunkIds = await GetChunkIdsAsync(documentId, ct).ConfigureAwait(false);
            await RemoveFromKeywordIndexAsync(documentId, "re-index", ct).ConfigureAwait(false);
            await _db.DocumentChunks.Where(c => c.DocumentId == documentId).ExecuteDeleteAsync(ct).ConfigureAwait(false);

            // A summary describes the text it was written from
            if (document.ContentHash != file.ContentHash)
            {
                document.Summary = null;
            }

            DocumentVersions.SetContentHash(document, file.ContentHash);
            document.FileSizeBytes = file.SizeBytes;
            document.FileModifiedAt = file.ModifiedAtUtc;
            document.PageCount = processed.PageCount;
            document.WordCount = processed.WordCount;
            document.Language = processed.Language;

            // The title can be the subject of an email, the name of a web page or one the user
            // chose, and the file cannot give those back. The same goes for the address of
            // the source in the metadata.
            if (string.IsNullOrWhiteSpace(document.ExtractedTitle))
            {
                document.ExtractedTitle = processed.ExtractedTitle;
            }

            if (document.MetadataJson?.Contains(SourceUrlKey, StringComparison.Ordinal) != true)
            {
                document.MetadataJson = SerializeMetadata(processed.Metadata);
            }

            document.ChunkCount = 0;
            document.IndexingStatus = "pending";
            document.IndexingError = null;
            document.LastIndexedAt = null;

            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }

        // Not cancellable: the rows that name these vectors are gone.
        await RemoveVectorsAsync(documentId, chunkIds, "re-index");

        _searchCacheService?.InvalidateForDocument(documentId);

        _logger.Information("Document {DocumentId} ({FileName}) reset to pending for re-indexing", documentId, document.FileName);

        // Hand the document to the indexing pipeline; without this it would sit in "pending"
        // until the next startup even though every caller reports it as queued.
        RaisePendingIndexing(documentId, processed);
    }

    /// <summary>
    /// Records a failure on the document. Saved without the caller's token so the status
    /// persists even when the failure was raised on the way out of a cancelled operation.
    /// </summary>
    private async Task MarkFailedAsync(DocumentEntity document, string error)
    {
        document.IndexingStatus = "failed";
        document.IndexingError = error;
        await _db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>
    /// Notifies subscribers (the indexing pipeline) that a document is waiting in "pending".
    /// A failing handler must not fail the import that raised the event.
    /// </summary>
    private void RaisePendingIndexing(long documentId, ProcessedDocument? extracted)
    {
        try
        {
            DocumentPendingIndexing?.Invoke(this, new DocumentPendingIndexingEventArgs(documentId, extracted));
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "A DocumentPendingIndexing handler failed for document {DocumentId}", documentId);
        }
    }

    /// <inheritdoc />
    public async Task<DocumentEntity?> GetDocumentByHashAsync(string contentHash)
    {
        if (string.IsNullOrWhiteSpace(contentHash))
        {
            return null;
        }

        // Duplicate checks only read the match, so it is not tracked in the shared context.
        return await _db.Documents
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.ContentHash == contentHash);
    }

    /// <inheritdoc />
    public async Task<long> GetTotalDocumentCountAsync()
    {
        return await _db.Documents.LongCountAsync();
    }

    /// <inheritdoc />
    public async Task<long> GetTotalStorageBytesAsync()
    {
        return await _db.Documents.SumAsync(d => d.FileSizeBytes);
    }

    /// <inheritdoc />
    public async Task<Dictionary<string, int>> GetFileTypeDistributionAsync()
    {
        return await _db.Documents
            .GroupBy(d => d.FileType)
            .Select(g => new { FileType = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.FileType, x => x.Count);
    }

    /// <inheritdoc />
    public bool CanProcess(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        return FindProcessorFor(filePath) is not null;
    }

    /// <inheritdoc />
    public IReadOnlySet<string> GetSupportedExtensions()
    {
        // Plugins activate and deactivate at run time, so their formats are added per call
        // instead of being cached with the built-in ones.
        var pluginProcessors = _pluginProcessors?.GetDocumentProcessors();
        if (pluginProcessors is null || pluginProcessors.Count == 0)
        {
            return _allSupportedExtensions.Value;
        }

        var extensions = new HashSet<string>(_allSupportedExtensions.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var processor in pluginProcessors)
        {
            extensions.UnionWith(processor.SupportedExtensions);
        }

        return extensions;
    }

    // --- Duplicate Detection --------------------------------------------

    /// <inheritdoc />
    public async Task<DuplicateCheckResult> CheckForDuplicateAsync(string filePath, CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                _logger.Warning("Duplicate check skipped - file does not exist: {FilePath}", filePath);
                return new DuplicateCheckResult { IsDuplicate = false };
            }

            // Calculate hash of the incoming file using the same helper as ImportFileAsync
            var hash = await HashHelper.ComputeFileHashAsync(filePath, ct);

            // Check for exact hash match against existing documents
            var exactMatch = await _db.Documents
                .FirstOrDefaultAsync(d => d.ContentHash == hash, ct);

            if (exactMatch is not null)
            {
                _logger.Information(
                    "Duplicate check: {FilePath} matches existing document {DocumentId} ({FileName})",
                    filePath, exactMatch.Id, exactMatch.FileName);

                return new DuplicateCheckResult
                {
                    IsDuplicate = true,
                    IsExactMatch = true,
                    ExistingDocumentId = exactMatch.Id,
                    ExistingFileName = exactMatch.FileName,
                    MatchScore = 1.0f
                };
            }

            return new DuplicateCheckResult { IsDuplicate = false };
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Duplicate check failed for {FilePath}", filePath);
            return new DuplicateCheckResult { IsDuplicate = false };
        }
    }

    // --- Bulk Operations ----------------------------------------------

    /// <inheritdoc />
    public Task<IReadOnlyList<long>> BulkDeleteAsync(IReadOnlyList<long> documentIds, CancellationToken ct = default) =>
        ForEachDocumentAsync(documentIds, "delete", DeleteDocumentAsync, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<long>> BulkReindexAsync(IReadOnlyList<long> documentIds, CancellationToken ct = default) =>
        ForEachDocumentAsync(documentIds, "re-index", id => ReindexDocumentAsync(id, ct), ct);

    /// <summary>Works through the documents one by one and returns those it failed for.</summary>
    private async Task<IReadOnlyList<long>> ForEachDocumentAsync(
        IReadOnlyList<long> documentIds, string operation, Func<long, Task> work, CancellationToken ct)
    {
        if (documentIds is null || documentIds.Count == 0)
        {
            return [];
        }

        var failed = new List<long>();
        foreach (var id in documentIds)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await work(id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Warning(ex, "Bulk {Operation} failed for document {Id}", operation, id);
                failed.Add(id);
            }
        }

        _logger.Information(
            "Bulk {Operation} finished: {Done} of {Count} documents", operation, documentIds.Count - failed.Count, documentIds.Count);
        return failed;
    }

    /// <inheritdoc />
    public async Task<int> RequeueAudioAwaitingSpeechModelAsync(CancellationToken ct = default)
    {
        var audioFileTypes = AudioProcessor.FileTypes;
        var legacyMarker = AudioProcessor.LegacyTranscriptionErrorMarker;

        // Failed for want of the model, or kept by an earlier version with a placeholder
        // transcript and the transcription error in its metadata. Documents that are pending or
        // being indexed are already on their way through the pipeline.
        var documents = await _db.Documents
            .Where(d => audioFileTypes.Contains(d.FileType))
            .Where(d =>
                (d.IndexingStatus == "failed" && d.IndexingError == AudioProcessor.SpeechModelMissingError) ||
                ((d.IndexingStatus == "completed" || d.IndexingStatus == "failed") &&
                 d.MetadataJson != null && d.MetadataJson.Contains(legacyMarker)))
            .ToListAsync(ct);

        if (documents.Count == 0)
        {
            return 0;
        }

        foreach (var document in documents)
        {
            document.IndexingStatus = "pending";
            document.IndexingError = null;

            // The placeholder's error record describes a transcript that is about to be made, and
            // left in place it would select the document again after every later download.
            if (document.MetadataJson?.Contains(legacyMarker, StringComparison.Ordinal) == true)
            {
                document.MetadataJson = null;
            }
        }

        await _db.SaveChangesAsync(ct);

        _logger.Information(
            "Queued {Count} audio documents that were waiting for the speech-to-text model", documents.Count);

        foreach (var document in documents)
        {
            RaisePendingIndexing(document.Id, extracted: null);
        }

        return documents.Count;
    }

    /// <inheritdoc />
    public async Task BulkAssignToCollectionAsync(IReadOnlyList<long> documentIds, long collectionId, CancellationToken ct = default)
    {
        if (documentIds is null || documentIds.Count == 0) return;

        _logger.Information("Starting bulk assign of {Count} documents to collection {CollectionId}",
            documentIds.Count, collectionId);

        // Verify collection exists first
        var collectionExists = await _db.Collections
            .AnyAsync(c => c.Id == collectionId, ct);

        if (!collectionExists)
        {
            _logger.Warning("Collection {CollectionId} not found; aborting bulk assign", collectionId);
            return;
        }

        foreach (var id in documentIds)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // Check if association already exists
                var alreadyAssigned = await _db.DocumentCollections
                    .AnyAsync(dc => dc.DocumentId == id && dc.CollectionId == collectionId, ct);

                if (alreadyAssigned) continue;

                var documentExists = await _db.Documents.AnyAsync(d => d.Id == id, ct);
                if (!documentExists)
                {
                    _logger.Warning("Document {Id} not found; skipping in bulk assign", id);
                    continue;
                }

                await AddToCollectionAsync(id, collectionId, ct);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to assign document {Id} to collection in bulk operation", id);
            }
        }

        _logger.Information("Bulk assign completed for {Count} documents to collection {CollectionId}",
            documentIds.Count, collectionId);
    }

    // --- Private Helpers ---------------------------------------------

    /// <summary>
    /// Finds the first registered processor that can handle the given file path. Built-in
    /// processors win; a processor contributed by an active plugin handles only formats that
    /// no built-in processor accepts.
    /// </summary>
    private IDocumentProcessor? FindProcessorFor(string filePath)
    {
        foreach (var processor in _processors)
        {
            if (processor.CanProcess(filePath))
            {
                return processor;
            }
        }

        return _pluginProcessors?.GetDocumentProcessors().FirstOrDefault(p => p.CanProcess(filePath));
    }

    /// <summary>
    /// Serializes document metadata to JSON, returning null if the metadata is empty.
    /// </summary>
    private static string? SerializeMetadata(Documents.Models.DocumentMetadata? metadata)
    {
        if (metadata is null)
        {
            return null;
        }

        // Only serialize if there is meaningful metadata
        if (metadata.Author is null
            && metadata.Subject is null
            && metadata.CreatedDate is null
            && metadata.ModifiedDate is null
            && metadata.Custom.Count == 0)
        {
            return null;
        }

        return JsonSerializer.Serialize(metadata, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        });
    }

    /// <summary>
    /// Maps common file extensions to MIME types.
    /// </summary>
    private static string? GetMimeType(string extension)
    {
        return extension.ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".txt" => "text/plain",
            ".csv" => "text/csv",
            ".log" => "text/plain",
            ".xml" => "application/xml",
            ".json" => "application/json",
            ".md" or ".mdx" or ".markdown" => "text/markdown",
            ".html" => "text/html",
            ".css" => "text/css",
            ".js" => "application/javascript",
            ".ts" => "application/typescript",
            ".py" => "text/x-python",
            ".cs" => "text/x-csharp",
            ".java" => "text/x-java-source",
            ".cpp" or ".c" or ".h" => "text/x-c",
            ".go" => "text/x-go",
            ".rs" => "text/x-rust",
            ".swift" => "text/x-swift",
            ".kt" => "text/x-kotlin",
            ".rb" => "text/x-ruby",
            ".php" => "text/x-php",
            ".sql" => "application/sql",
            ".sh" => "application/x-sh",
            ".yaml" or ".yml" => "application/x-yaml",
            ".toml" => "application/toml",
            ".ini" or ".cfg" => "text/plain",
            ".xaml" => "application/xaml+xml",
            ".scss" => "text/x-scss",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".bmp" => "image/bmp",
            ".tiff" => "image/tiff",
            _ => null
        };
    }
}
