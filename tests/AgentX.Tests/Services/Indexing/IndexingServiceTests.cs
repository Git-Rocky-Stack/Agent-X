using System.Collections.Concurrent;
using System.Diagnostics;
using AgentX.Core.AI;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Data.VectorDb;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Models;
using AgentX.Core.Helpers;
using AgentX.Core.Search;
using AgentX.Core.Services.Indexing;
using AgentX.Core.Services.Plugins;
using AgentX.Core.Services.Search;
using AgentX.Core.Services.Settings;
using AgentX.Core.Services.Tagging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services.Indexing;

/// <summary>
/// Covers the background indexing pipeline end to end: how work reaches the queue (the
/// DocumentService event, explicit requests, the pending sweep, startup recovery), what a
/// processed document looks like afterwards, and how failures and shutdowns are recorded.
///
/// <para><b>Harness design.</b> The service processes documents on a background loop, so the
/// database is a temporary SQLite FILE and every participant (the service, the document
/// service, the assertions) gets its own context and therefore its own connection. Sharing
/// one in-memory connection across threads is not safe. Assertions read the database only
/// after the service has been disposed, which stops the loop. The embedding service, vector
/// store, keyword index and auto-tagger are mocks; chunking is the real splitter.</para>
/// </summary>
public sealed class IndexingServiceTests : IDisposable
{
    private static readonly ILogger Silent = new LoggerConfiguration().CreateLogger();
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(15);

    private readonly string _tempDir;
    private readonly DbContextOptions<AgentXDbContext> _options;
    private readonly List<IDisposable> _disposables = new();

    private readonly Mock<IEmbeddingService> _embedding = new();
    private readonly Mock<IVectorStore> _vectorStore = new();
    private readonly Mock<ISettingsService> _settings = new();
    private readonly Mock<IKeywordSearchService> _keywordSearch = new();
    private readonly Mock<IAutoTagService> _autoTag = new();
    private readonly Mock<ISearchCacheService> _searchCache = new();
    private readonly CountingTextProcessor _processor = new();
    private long _nextVectorRowId;

    /// <summary>What the vector store mock holds, by chunk id.</summary>
    private readonly ConcurrentDictionary<long, float[]> _storedVectors = new();

    public IndexingServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "agentx-indexing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _options = new DbContextOptionsBuilder<AgentXDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_tempDir, "index.db")};Pooling=False")
            .Options;

        using (var context = new AgentXDbContext(_options))
        {
            context.Database.EnsureCreated();
        }

        _embedding.SetupGet(e => e.ModelVersion).Returns("test-embed:1.0");
        _embedding
            .Setup(e => e.EmbedBatchAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IEnumerable<string> texts, CancellationToken _) =>
                (IReadOnlyList<float[]>)texts.Select(_ => new[] { 0.1f, 0.2f, 0.3f }).ToList());

        _vectorStore
            .Setup(v => v.InsertEmbeddingAsync(It.IsAny<long>(), It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((long chunkId, float[] vector, CancellationToken _) => StoreVector(chunkId, vector));
        _vectorStore
            .Setup(v => v.DeleteEmbeddingAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Callback((long chunkId, CancellationToken ct) => _storedVectors.TryRemove(chunkId, out _))
            .Returns(Task.CompletedTask);
        _vectorStore
            .Setup(v => v.DeleteEmbeddingsForDocumentAsync(It.IsAny<long>(), It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()))
            .Callback((long _, IReadOnlyList<long> chunkIds, CancellationToken _) =>
            {
                foreach (var chunkId in chunkIds)
                {
                    _storedVectors.TryRemove(chunkId, out _);
                }
            })
            .Returns(Task.CompletedTask);

        _settings.Setup(s => s.GetSettingsAsync())
            .ReturnsAsync(new AppSettings { ChunkSize = 512, ChunkOverlap = 50 });
    }

    public void Dispose()
    {
        // Services first (stops the loops), then contexts, then the database file.
        foreach (var disposable in _disposables)
        {
            try { disposable.Dispose(); } catch { /* best effort */ }
        }

        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
    }

    // Work reaching the queue

    [Fact]
    public async Task ImportedDocument_IsIndexedDuringTheSession()
    {
        // The defect: imports only created "pending" rows and nothing queued them until the
        // next startup. The DocumentService event must hand them to the running indexer.
        var documentService = NewDocumentService();
        var service = NewService(documentService: documentService);
        await service.InitializeAsync();

        var indexed = WhenIndexed(service);
        var path = WriteFile("note.txt", "quarterly revenue grew across every region this year");

        var imported = await documentService.ImportFileAsync(path);

        (await indexed.WaitAsync(WaitLimit)).Should().Be(imported.Id);
        await StopAsync(service);

        using var db = NewContext();
        var document = await db.Documents.SingleAsync(d => d.Id == imported.Id);
        document.IndexingStatus.Should().Be("completed");
        document.ChunkCount.Should().BeGreaterThan(0);
        _keywordSearch.Verify(k => k.IndexDocumentChunksAsync(imported.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ImportedDocument_ReusesTheImportExtractionInsteadOfExtractingTwice()
    {
        var documentService = NewDocumentService();
        var service = NewService(documentService: documentService);
        await service.InitializeAsync();

        var indexed = WhenIndexed(service);
        await documentService.ImportFileAsync(WriteFile("once.txt", "extract me exactly one time"));

        await indexed.WaitAsync(WaitLimit);
        await StopAsync(service);

        _processor.Calls.Should().Be(1, "the indexer reuses the extraction the import already did");
    }

    [Fact]
    public async Task ImportedFileChangedBeforeIndexing_IsExtractedAgain()
    {
        var documentService = NewDocumentService();
        var service = NewService(documentService: documentService);

        // The loop is not running yet, so the change lands before the document is processed.
        var path = WriteFile("draft.txt", "first draft wording");
        await documentService.ImportFileAsync(path);
        await File.WriteAllTextAsync(path, "second draft wording that is noticeably longer");

        var indexed = WhenIndexed(service);
        await service.InitializeAsync();
        var id = await indexed.WaitAsync(WaitLimit);
        await StopAsync(service);

        _processor.Calls.Should().Be(2);
        using var db = NewContext();
        (await db.DocumentChunks.Where(c => c.DocumentId == id).Select(c => c.Content).ToListAsync())
            .Should().ContainSingle().Which.Should().Contain("second draft");
    }

    [Fact]
    public async Task ReindexRequestedThroughDocumentService_IsQueuedAndProcessed()
    {
        var path = WriteFile("policy.txt", "updated travel policy text");
        var id = SeedDocument("policy.txt", path, status: "completed", chunkContents: "stale travel policy text");

        var documentService = NewDocumentService();
        var service = NewService(documentService: documentService);
        await service.InitializeAsync();

        var indexed = WhenIndexed(service);
        await documentService.ReindexDocumentAsync(id);

        (await indexed.WaitAsync(WaitLimit)).Should().Be(id);
        await StopAsync(service);

        using var db = NewContext();
        (await db.Documents.SingleAsync(d => d.Id == id)).IndexingStatus.Should().Be("completed");
        (await db.DocumentChunks.Where(c => c.DocumentId == id).Select(c => c.Content).ToListAsync())
            .Should().ContainSingle().Which.Should().Be("updated travel policy text");
    }

    [Fact]
    public async Task PendingDocumentWrittenWithoutASignal_IsPickedUpByTheSweep()
    {
        // Sync and the local API write "pending" rows directly. The idle loop
        // sweeps for them instead of leaving them for the next startup.
        var service = NewService();
        service.PendingSweepInterval = TimeSpan.FromMilliseconds(100);
        await service.InitializeAsync();

        var indexed = WhenIndexed(service);
        var id = SeedDocument("web.txt", WriteFile("web.txt", "article saved from the web"), status: "pending");

        (await indexed.WaitAsync(WaitLimit)).Should().Be(id);
        await StopAsync(service);
    }

    [Fact]
    public async Task InitializeAsync_QueuesDocumentsThatWereLeftPending()
    {
        var id = SeedDocument("left.txt", WriteFile("left.txt", "imported while the app was closing"), status: "pending");
        var service = NewService();
        var indexed = WhenIndexed(service);

        await service.InitializeAsync();

        (await indexed.WaitAsync(WaitLimit)).Should().Be(id);
        await StopAsync(service);
    }

    [Fact]
    public async Task PendingDocumentOfAPluginFormat_IsExtractedByThePluginProcessor()
    {
        // Only an active plugin reads ".sample" files. A pending document of that format (for
        // example after a restart, when the import extraction is gone) must be extracted by the
        // plugin's processor instead of failing with "No processor found".
        var pluginProcessor = new CountingTextProcessor(".sample");
        var plugins = new Mock<IPluginDocumentProcessorSource>();
        plugins.Setup(p => p.GetDocumentProcessors()).Returns(new IDocumentProcessor[] { pluginProcessor });

        var id = SeedDocument("notes.sample", WriteFile("notes.sample", "notes in a plugin format"), status: "pending");
        var service = NewService(pluginProcessors: plugins.Object);
        var indexed = WhenIndexed(service);

        await service.InitializeAsync();

        (await indexed.WaitAsync(WaitLimit)).Should().Be(id);
        await StopAsync(service);

        pluginProcessor.Calls.Should().Be(1);
        using var db = NewContext();
        (await db.Documents.SingleAsync(d => d.Id == id)).IndexingStatus.Should().Be("completed");
    }

    [Fact]
    public async Task DocumentExtractedByTheIndexer_GetsItsWordCountRefreshed_ButKeepsItsTitle()
    {
        // Audio queued again once the speech model is installed (and anything recovered at
        // startup) is extracted by the indexer itself. Its counts used to keep describing the
        // previous extraction, so a transcribed recording still showed 0 words.
        var id = SeedDocument("talk.txt", WriteFile("talk.txt", "four words right here"), status: "pending");
        using (var db = NewContext())
        {
            var seeded = await db.Documents.SingleAsync(d => d.Id == id);
            seeded.WordCount = 0;
            seeded.ExtractedTitle = "Title recorded at import";
            await db.SaveChangesAsync();
        }

        var service = NewService();
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();

        (await indexed.WaitAsync(WaitLimit)).Should().Be(id);
        await StopAsync(service);

        using var check = NewContext();
        var document = await check.Documents.SingleAsync(d => d.Id == id);
        document.WordCount.Should().Be(4);
        document.PageCount.Should().Be(1);
        document.ExtractedTitle.Should().Be("Title recorded at import");
    }

    [Fact]
    public async Task DocumentExtractedByTheIndexer_IsRecordedWithTheHashAndSizeOfTheFileItRead()
    {
        // The file changed between its import and its turn in the queue. With the old hash the
        // vault would take the indexed version for a new file, and the watcher for a changed one.
        var path = WriteFile("late.txt", "the version that was imported");
        var id = SeedDocument("late.txt", path, status: "pending");
        using (var db = NewContext())
        {
            await db.Documents.ExecuteUpdateAsync(set => set.SetProperty(d => d.Summary, "About the imported version."));
        }

        string imported;
        using (var db = NewContext())
        {
            imported = await db.Documents.Where(d => d.Id == id).Select(d => d.ContentHash).SingleAsync();
        }

        File.WriteAllText(path, "the version that is indexed, which is longer");

        var service = NewService();
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();
        await indexed.WaitAsync(WaitLimit);
        await StopAsync(service);

        using var fresh = NewContext();
        var document = await fresh.Documents.SingleAsync(d => d.Id == id);
        var file = new FileInfo(path);
        document.ContentHash.Should().Be(await HashHelper.ComputeFileHashAsync(path));
        document.EarlierHashes.Should().Be(imported, "sync may have sent the imported version");
        document.FileSizeBytes.Should().Be(file.Length);
        document.FileModifiedAt.Ticks.Should().Be(file.LastWriteTimeUtc.Ticks);
        document.Summary.Should().BeNull("it described the other version");
    }

    // Recovery and queue state

    [Fact]
    public async Task InitializeAsync_RecoversADocumentInterruptedMidPipeline()
    {
        // A shutdown mid-document left it (and its job) in "processing". Previously the job
        // was reset to "queued" but never enqueued, and only "pending" documents were picked
        // up, so the document was stuck forever.
        var id = SeedDocument("stuck.txt", WriteFile("stuck.txt", "interrupted content"), status: "processing");
        using (var db = NewContext())
        {
            db.IndexingJobs.Add(new IndexingJobEntity
            {
                DocumentId = id,
                Status = "processing",
                QueuedAt = DateTime.UtcNow,
                StartedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var service = NewService();
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();

        (await indexed.WaitAsync(WaitLimit)).Should().Be(id);
        await StopAsync(service);

        using var check = NewContext();
        (await check.Documents.SingleAsync(d => d.Id == id)).IndexingStatus.Should().Be("completed");
        (await check.IndexingJobs.Where(j => j.DocumentId == id).Select(j => j.Status).ToListAsync())
            .Should().Equal("completed");
    }

    [Fact]
    public async Task ShutdownMidDocument_ReturnsTheDocumentToPending()
    {
        var embeddingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _embedding
            .Setup(e => e.EmbedBatchAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns(async (IEnumerable<string> _, CancellationToken ct) =>
            {
                embeddingStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return (IReadOnlyList<float[]>)Array.Empty<float[]>();
            });

        var id = SeedDocument("slow.txt", WriteFile("slow.txt", "content that never finishes embedding"), status: "pending");
        var service = NewService();
        await service.InitializeAsync();
        await embeddingStarted.Task.WaitAsync(WaitLimit);

        service.Dispose();

        using var db = NewContext();
        (await db.Documents.SingleAsync(d => d.Id == id)).IndexingStatus.Should().Be("pending");
        (await db.IndexingJobs.SingleAsync(j => j.DocumentId == id)).Status.Should().Be("queued");
    }

    [Fact]
    public async Task GetIndexedDocumentCountAsync_CountsDocumentsNotJobs()
    {
        // It used to count finished jobs: a document indexed twice counted twice.
        var id = SeedDocument("twice.txt", WriteFile("twice.txt", "a"), status: "completed");
        SeedDocument("failed.txt", WriteFile("failed.txt", "b"), status: "failed");
        SeedDocument("waiting.txt", WriteFile("waiting.txt", "c"), status: "pending");
        using (var db = NewContext())
        {
            db.IndexingJobs.AddRange(
                new IndexingJobEntity { DocumentId = id, Status = "completed", QueuedAt = DateTime.UtcNow },
                new IndexingJobEntity { DocumentId = id, Status = "completed", QueuedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        (await NewService().GetIndexedDocumentCountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task GetQueueLengthAsync_CountsTheInMemoryBacklog()
    {
        // It used to count indexing_jobs rows, which reads 0 or 1 whatever the backlog.
        var documents = new Mock<IDocumentService>();
        var service = NewService(documentService: documents.Object); // not initialized: nothing drains the queue

        foreach (var id in new[] { 1L, 2L, 3L, 1L }) // the last is already queued: not counted twice
        {
            documents.Raise(d => d.DocumentPendingIndexing += null, new DocumentPendingIndexingEventArgs(id, null));
        }

        (await service.GetQueueLengthAsync()).Should().Be(3);
    }

    // What an indexed document looks like

    [Fact]
    public async Task IndexedChunks_AreStampedWithTheEmbeddingModelVersionAndDimensions()
    {
        var id = SeedDocument("stamp.txt", WriteFile("stamp.txt", "versioned embedding content"), status: "pending");
        var service = NewService();
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();
        await indexed.WaitAsync(WaitLimit);
        await StopAsync(service);

        using var db = NewContext();
        var chunks = await db.DocumentChunks.Where(c => c.DocumentId == id).ToListAsync();
        chunks.Should().NotBeEmpty();
        chunks.Should().OnlyContain(c =>
            c.IsEmbedded
            && c.EmbeddingModelVersion == "test-embed:1.0"
            && c.EmbeddingDimensions == 3
            && c.EmbeddedAt != null);
    }

    [Fact]
    public async Task IndexedChunks_AreStampedWithTheVersionKnownAfterTheFirstEmbedding()
    {
        // The version carries the vector size, which a provider only reveals with its first
        // answer. A version read before that never matches the one a search compares with.
        var embedded = false;
        _embedding.SetupGet(e => e.ModelVersion).Returns(() => embedded ? "test:model:3" : "test:model:768");
        _embedding
            .Setup(e => e.EmbedBatchAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IEnumerable<string> texts, CancellationToken _) =>
            {
                embedded = true;
                return (IReadOnlyList<float[]>)texts.Select(_ => new[] { 0.1f, 0.2f, 0.3f }).ToList();
            });
        var id = SeedDocument("first.txt", WriteFile("first.txt", "the first text of the session"), status: "pending");
        var service = NewService();
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();
        await indexed.WaitAsync(WaitLimit);
        await StopAsync(service);

        using var db = NewContext();
        (await db.DocumentChunks.Where(c => c.DocumentId == id).Select(c => c.EmbeddingModelVersion).Distinct().ToListAsync())
            .Should().Equal("test:model:3");
    }

    [Fact]
    public async Task IndexedChunks_AreNotKeptInTheSharedContext()
    {
        // One context serves the whole session: every chunk left in it keeps its text in memory
        // and is compared again by each later save, on whichever thread that runs.
        SeedDocument("again.txt", WriteFile("again.txt", "text of the new version"), status: "pending", "text of the old version");
        var service = NewService();
        var context = _disposables.OfType<AgentXDbContext>().First();
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();
        await indexed.WaitAsync(WaitLimit);
        await StopAsync(service);

        context.ChangeTracker.Entries<DocumentChunkEntity>().Should().BeEmpty();
        context.ChangeTracker.Entries<DocumentEntity>().Should().OnlyContain(e => e.Entity.Chunks.Count == 0);
    }

    [Fact]
    public async Task Document_IsIndexedWhileAnotherQueryIsHalfwayThroughItsRows()
    {
        // The app shares one context, and a list being read does not hold the gate between its
        // rows. At startup the file watcher reads its folders while the indexer claims the first
        // document. SQLite refuses to register a function on a connection in that state, which is
        // what a new context did with it, and the document stayed on "processing".
        SeedDocument("other.txt", WriteFile("other.txt", "another row to read"), "completed");
        var documentId = SeedDocument("busy.txt", WriteFile("busy.txt", "indexed while the app reads"), "pending");
        var shared = NewContext();
        await using var reader = shared.Documents.AsNoTracking().AsAsyncEnumerable().GetAsyncEnumerator();
        (await reader.MoveNextAsync()).Should().BeTrue();

        var service = NewService(sharedContext: shared);
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();

        (await indexed.WaitAsync(WaitLimit)).Should().Be(documentId);
    }

    [Fact]
    public async Task IndexedDocument_InvalidatesEveryCachedSearch()
    {
        // Cached result sets computed before the document existed are stale too, not only
        // the ones that referenced it.
        SeedDocument("fresh.txt", WriteFile("fresh.txt", "brand new searchable text"), status: "pending");
        var service = NewService();
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();
        await indexed.WaitAsync(WaitLimit);
        await StopAsync(service);

        _searchCache.Verify(c => c.InvalidateAll(), Times.AtLeastOnce);
    }

    // Failures

    [Fact]
    public async Task VectorStoreThatCannotInitialize_FailsDocumentsWithTheReason()
    {
        _vectorStore
            .Setup(v => v.InitializeAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("disk full"));

        var id = SeedDocument("blocked.txt", WriteFile("blocked.txt", "cannot be embedded"), status: "pending");
        var service = NewService();

        await service.InitializeAsync(); // logs, does not throw
        await WaitUntilIdleAsync(service);
        await StopAsync(service);

        using var db = NewContext();
        var document = await db.Documents.SingleAsync(d => d.Id == id);
        document.IndexingStatus.Should().Be("failed");
        document.IndexingError.Should().Contain("vector store").And.Contain("disk full");
    }

    [Fact]
    public async Task FailedDocument_RaisesDocumentIndexingFailedWithTheSavedReason()
    {
        // Only success was announced, so a page showing the document could not tell that
        // indexing had failed and kept showing it as pending.
        var missing = Path.Combine(_tempDir, "gone.txt");
        var id = SeedDocument("gone.txt", WriteFile("gone.txt", "soon deleted"), status: "pending");
        File.Delete(missing);

        var service = NewService();
        var failed = new TaskCompletionSource<DocumentIndexingFailedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.DocumentIndexingFailed += (_, e) => failed.TrySetResult(e);
        await service.InitializeAsync();

        var args = await failed.Task.WaitAsync(WaitLimit);
        await StopAsync(service);

        args.DocumentId.Should().Be(id);
        using var db = NewContext();
        var document = await db.Documents.SingleAsync(d => d.Id == id);
        document.IndexingStatus.Should().Be("failed");
        args.Error.Should().Be(document.IndexingError).And.Contain("no longer exists");
    }

    [Fact]
    public async Task ThrowingDocumentIndexedSubscriber_NeitherFailsTheDocumentNorSilencesOtherSubscribers()
    {
        // The event is raised inside the pipeline's try block: a subscriber's exception used
        // to land in the failure handler and mark a correctly indexed document as failed.
        var id = SeedDocument("fine.txt", WriteFile("fine.txt", "perfectly indexable text"), status: "pending");
        var service = NewService();
        service.DocumentIndexed += (_, _) => throw new InvalidOperationException("subscriber bug");
        var indexed = WhenIndexed(service);
        await service.InitializeAsync();

        (await indexed.WaitAsync(WaitLimit)).Should().Be(id);
        await StopAsync(service);

        using var db = NewContext();
        var document = await db.Documents.SingleAsync(d => d.Id == id);
        document.IndexingStatus.Should().Be("completed");
        document.IndexingError.Should().BeNull();
    }

    // Documents that change hands while they are being indexed. As in the app, the document
    // service and the indexer work on one shared context here.

    [Fact]
    public async Task DocumentDeletedWhileItsVectorsAreStored_LeavesNoVectorBehind()
    {
        // A vector without a chunk is never cleaned up again and takes a place in every
        // later search.
        _settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(new AppSettings { ChunkSize = 128, ChunkOverlap = 0 });
        var words = string.Join(' ', Enumerable.Range(0, 600).Select(i => $"word{i}"));
        var id = SeedDocument("gone.txt", WriteFile("gone.txt", words), status: "pending");
        var shared = NewContext();
        var documentService = NewDocumentService(shared);
        AfterFirstVector(() => documentService.DeleteDocumentAsync(id));

        var service = NewService(documentService: documentService, sharedContext: shared);
        var failures = new ConcurrentQueue<string>();
        service.DocumentIndexingFailed += (_, e) => failures.Enqueue(e.Error);
        service.DocumentIndexed += (_, _) => failures.Enqueue("reported as indexed");
        await service.InitializeAsync();
        await StopAsync(service);

        _storedVectors.Should().BeEmpty();
        failures.Should().BeEmpty("the user deleted the document; that is not an indexing failure");
        using var db = NewContext();
        (await db.Documents.CountAsync()).Should().Be(0);
        (await db.DocumentChunks.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DocumentReindexedWhileItsVectorsAreStored_EndsWithTheVectorsOfTheNewVersionOnly()
    {
        _settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(new AppSettings { ChunkSize = 128, ChunkOverlap = 0 });
        var words = string.Join(' ', Enumerable.Range(0, 600).Select(i => $"word{i}"));
        var path = WriteFile("changed.txt", words);
        var id = SeedDocument("changed.txt", path, status: "pending");
        var shared = NewContext();
        var documentService = NewDocumentService(shared);
        AfterFirstVector(async () =>
        {
            File.WriteAllText(path, "a much shorter second version");
            await documentService.ReindexDocumentAsync(id);
        });

        var service = NewService(documentService: documentService, sharedContext: shared);
        var failures = new ConcurrentQueue<string>();
        service.DocumentIndexingFailed += (_, e) => failures.Enqueue(e.Error);
        await service.InitializeAsync();
        await StopAsync(service);

        failures.Should().BeEmpty();
        using var db = NewContext();
        var chunks = await db.DocumentChunks.Where(c => c.DocumentId == id).ToListAsync();
        chunks.Select(c => c.Content).Should().Equal("a much shorter second version");
        _storedVectors.Keys.Should().BeEquivalentTo(chunks.Select(c => c.Id));
        (await db.Documents.SingleAsync(d => d.Id == id)).IndexingStatus.Should().Be("completed");
        (await db.IndexingJobs.Where(j => j.DocumentId == id).Select(j => j.Status).ToListAsync())
            .Should().Equal("completed");
    }

    // Chunks embedded before embedding model versions were recorded
    // They carry no version or "all-minilm:1.0", whatever provider really embedded them.
    // Retrieval drops chunks whose version differs from the current "provider:model:dims",
    // and HNSW serves only vectors of the current size, so these documents had silently
    // fallen out of semantic search until someone re-indexed each one by hand.

    [Fact]
    public async Task LegacyChunks_AreEmbeddedAgainFromTheirStoredText_AndStampedWithTheCurrentVersion()
    {
        var legacyDoc = SeedEmbeddedDocument("old.txt", "completed",
            ("first stored chunk", null),
            ("second stored chunk", IndexingService.LegacyEmbeddingModelVersion));
        var currentDoc = SeedEmbeddedDocument("new.txt", "completed", ("already current", "test-embed:1.0"));
        long[] legacyChunkIds;
        using (var db = NewContext())
        {
            legacyChunkIds = await db.DocumentChunks.Where(c => c.DocumentId == legacyDoc)
                .OrderBy(c => c.ChunkIndex).Select(c => c.Id).ToArrayAsync();
        }

        var service = NewService();
        var reembedded = await service.ReembedLegacyChunksAsync(CancellationToken.None);

        reembedded.Should().Be(1);
        _embedding.Verify(e => e.EmbedBatchAsync(
            It.Is<IEnumerable<string>>(texts => texts.SequenceEqual(new[] { "first stored chunk", "second stored chunk" })),
            It.IsAny<CancellationToken>()), Times.Once);
        _vectorStore.Verify(v => v.DeleteEmbeddingsForDocumentAsync(
            legacyDoc, It.Is<IReadOnlyList<long>>(ids => ids.SequenceEqual(legacyChunkIds)), It.IsAny<CancellationToken>()), Times.Once);
        foreach (var chunkId in legacyChunkIds)
        {
            _vectorStore.Verify(v => v.InsertEmbeddingAsync(chunkId, It.IsAny<float[]>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        _vectorStore.Verify(v => v.DeleteEmbeddingsForDocumentAsync(currentDoc, It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()), Times.Never);
        _processor.Calls.Should().Be(0, "the stored chunk text is embedded again; nothing is extracted");
        _keywordSearch.Verify(k => k.IndexDocumentChunksAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
        _keywordSearch.Verify(k => k.RemoveDocumentFromFtsAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);

        using var check = NewContext();
        var chunks = await check.DocumentChunks.Where(c => c.DocumentId == legacyDoc).OrderBy(c => c.ChunkIndex).ToListAsync();
        chunks.Select(c => c.Id).Should().Equal(legacyChunkIds, "the chunks are kept, only their vectors change");
        chunks.Select(c => c.Content).Should().Equal("first stored chunk", "second stored chunk");
        chunks.Should().OnlyContain(c =>
            c.IsEmbedded
            && c.EmbeddingModelVersion == "test-embed:1.0"
            && c.EmbeddingDimensions == 3
            && c.EmbeddedAt != null
            && c.VectorRowId != null);
        (await check.Documents.SingleAsync(d => d.Id == legacyDoc)).IndexingStatus.Should().Be("completed");
    }

    [Fact]
    public async Task LegacyChunks_WhenEmbeddingFails_StayAsTheyWereAndAreNotRetriedAtOnce()
    {
        var legacyDoc = SeedEmbeddedDocument("old.txt", "completed", ("stored chunk", null));
        _embedding
            .Setup(e => e.EmbedBatchAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Ollama is not running"));
        var service = NewService();

        (await service.ReembedLegacyChunksAsync(CancellationToken.None)).Should().Be(0);
        (await service.ReembedLegacyChunksAsync(CancellationToken.None)).Should().Be(0);

        _embedding.Verify(e => e.EmbedBatchAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Once,
            "a failure pauses re-embedding instead of hammering an unavailable provider");
        _vectorStore.Verify(v => v.DeleteEmbeddingsForDocumentAsync(It.IsAny<long>(), It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()), Times.Never);
        using var check = NewContext();
        (await check.DocumentChunks.SingleAsync(c => c.DocumentId == legacyDoc)).EmbeddingModelVersion.Should().BeNull();
    }

    [Fact]
    public async Task LegacyChunks_OfDocumentsNotYetIndexed_AreLeftToThePipeline()
    {
        SeedEmbeddedDocument("queued.txt", "pending", ("stored chunk", null));
        var service = NewService();

        (await service.ReembedLegacyChunksAsync(CancellationToken.None)).Should().Be(0);

        _embedding.Verify(e => e.EmbedBatchAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task IdleSweep_ReembedsLegacyChunks()
    {
        var legacyDoc = SeedEmbeddedDocument("old.txt", "completed", ("stored chunk", IndexingService.LegacyEmbeddingModelVersion));
        var service = NewService();
        service.PendingSweepInterval = TimeSpan.FromMilliseconds(100);
        await service.InitializeAsync();

        var stopwatch = Stopwatch.StartNew();
        string? version = IndexingService.LegacyEmbeddingModelVersion;
        while (stopwatch.Elapsed < WaitLimit && version != "test-embed:1.0")
        {
            await Task.Delay(50);
            using var check = NewContext();
            version = await check.DocumentChunks.Where(c => c.DocumentId == legacyDoc)
                .Select(c => c.EmbeddingModelVersion).SingleAsync();
        }

        await StopAsync(service);
        version.Should().Be("test-embed:1.0");
    }

    // Helpers

    private AgentXDbContext NewContext()
    {
        var context = new AgentXDbContext(_options);
        return context;
    }

    private IndexingService NewService(
        IDocumentService? documentService = null,
        IPluginDocumentProcessorSource? pluginProcessors = null,
        AgentXDbContext? sharedContext = null)
    {
        var context = sharedContext ?? NewContext();
        var service = new IndexingService(
            context,
            new IDocumentProcessor[] { _processor },
            new ChunkingService(Silent),
            _embedding.Object,
            _vectorStore.Object,
            _settings.Object,
            _keywordSearch.Object,
            _autoTag.Object,
            ragConfiguration: null,
            Silent,
            _searchCache.Object,
            documentService,
            pluginProcessors);

        // Disposed before the context it uses.
        _disposables.Insert(0, context);
        _disposables.Insert(0, service);
        return service;
    }

    private DocumentService NewDocumentService(AgentXDbContext? sharedContext = null)
    {
        var context = sharedContext ?? NewContext();
        _disposables.Add(context);
        return new DocumentService(context, new IDocumentProcessor[] { _processor }, _settings.Object, Silent, _vectorStore.Object);
    }

    private long StoreVector(long chunkId, float[] vector)
    {
        _storedVectors[chunkId] = vector;
        return Interlocked.Increment(ref _nextVectorRowId);
    }

    /// <summary>Runs <paramref name="action"/> right after the first vector of the session is stored.</summary>
    private void AfterFirstVector(Func<Task> action)
    {
        var stored = 0;
        _vectorStore
            .Setup(v => v.InsertEmbeddingAsync(It.IsAny<long>(), It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
            .Returns(async (long chunkId, float[] vector, CancellationToken _) =>
            {
                var rowId = StoreVector(chunkId, vector);
                if (Interlocked.Increment(ref stored) == 1)
                {
                    await action();
                }

                return rowId;
            });
    }

    private static Task<long> WhenIndexed(IndexingService service)
    {
        var indexed = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.DocumentIndexed += (_, id) => indexed.TrySetResult(id);
        return indexed.Task;
    }

    /// <summary>Waits for the loop to go idle, then disposes the service so the database can be read.</summary>
    private static async Task StopAsync(IndexingService service)
    {
        await WaitUntilIdleAsync(service);
        service.Dispose();
    }

    private static async Task WaitUntilIdleAsync(IndexingService service)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < WaitLimit)
        {
            if (!service.IsProcessing && await service.GetQueueLengthAsync() == 0)
            {
                return;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("The indexing queue did not drain in time.");
    }

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private long SeedDocument(string fileName, string filePath, string status, params string[] chunkContents)
    {
        using var db = NewContext();
        var fileInfo = new FileInfo(filePath);
        var document = new DocumentEntity
        {
            FileName = fileName,
            FilePath = filePath,
            FileType = "txt",
            ContentHash = Guid.NewGuid().ToString("N"),
            FileSizeBytes = fileInfo.Length,
            ImportedAt = DateTime.UtcNow,
            FileModifiedAt = fileInfo.LastWriteTimeUtc,
            IndexingStatus = status,
        };

        for (var i = 0; i < chunkContents.Length; i++)
        {
            document.Chunks.Add(new DocumentChunkEntity { ChunkIndex = i, Content = chunkContents[i] });
        }

        db.Documents.Add(document);
        db.SaveChanges();
        return document.Id;
    }

    /// <summary>
    /// Seeds a document whose chunks are already embedded, each with the given text and
    /// embedding model version. Returns the document id.
    /// </summary>
    private long SeedEmbeddedDocument(string fileName, string status, params (string Content, string? Version)[] chunks)
    {
        using var db = NewContext();
        var document = new DocumentEntity
        {
            FileName = fileName,
            FilePath = Path.Combine(_tempDir, fileName),
            FileType = "txt",
            ContentHash = Guid.NewGuid().ToString("N"),
            ImportedAt = DateTime.UtcNow,
            FileModifiedAt = DateTime.UtcNow,
            IndexingStatus = status,
            ChunkCount = chunks.Length,
        };

        for (var i = 0; i < chunks.Length; i++)
        {
            document.Chunks.Add(new DocumentChunkEntity
            {
                ChunkIndex = i,
                Content = chunks[i].Content,
                IsEmbedded = true,
                VectorRowId = 1_000 + i,
                EmbeddingModelVersion = chunks[i].Version,
            });
        }

        db.Documents.Add(document);
        db.SaveChanges();
        return document.Id;
    }

    /// <summary>Reads .txt files verbatim and counts how often it was asked to.</summary>
    private sealed class CountingTextProcessor(string extension = ".txt") : IDocumentProcessor
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public IReadOnlySet<string> SupportedExtensions { get; } =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { extension };

        public bool CanProcess(string filePath) => SupportedExtensions.Contains(Path.GetExtension(filePath));

        public async Task<ProcessedDocument> ProcessAsync(string filePath, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            var text = await File.ReadAllTextAsync(filePath, ct);
            return new ProcessedDocument
            {
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                ExtractedText = text,
                PageCount = 1,
                WordCount = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length,
            };
        }
    }
}
