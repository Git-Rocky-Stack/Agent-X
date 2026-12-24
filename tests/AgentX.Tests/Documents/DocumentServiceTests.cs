using System.Text.Json;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Data.VectorDb;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Models;
using AgentX.Core.Documents.Processors;
using AgentX.Core.Helpers;
using AgentX.Core.Search;
using AgentX.Core.Services.Plugins;
using AgentX.Core.Services.Search;
using AgentX.Core.Services.Settings;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Documents;

/// <summary>
/// Behavioural coverage for <see cref="DocumentService"/> - the full import / query / delete /
/// reindex / duplicate-detection / bulk-operation surface of the knowledge-vault ingestion pipeline.
///
/// <para><b>Harness design.</b> The service is a straight EF-Core orchestrator over the shared
/// <see cref="AgentXDbContext"/>, fronted by an in-memory SQLite database (<see cref="TestDbContextFactory"/>).
/// Text extraction is delegated to <see cref="IDocumentProcessor"/>; the harness supplies a fully
/// deterministic <see cref="StubProcessor"/> so a real <see cref="ProcessedDocument"/> flows through
/// without touching any PDF/DOCX engine. Import paths read the file from disk (hash + <see cref="FileInfo"/>),
/// so every fixture writes a real temp file into a per-test temp directory that is torn down on dispose.
/// The optional <see cref="IVectorStore"/> is a loose mock used to assert (or refute) embedding cleanup.</para>
/// </summary>
public sealed class DocumentServiceTests : IDisposable
{
    private readonly List<DocHarness> _harnesses = new();

    private DocHarness NewHarness(
        StubProcessor? processor = null,
        bool withVectorStore = true,
        IEnumerable<IDocumentProcessor>? processors = null)
    {
        var h = new DocHarness(processor, withVectorStore, processors);
        _harnesses.Add(h);
        return h;
    }

    public void Dispose()
    {
        foreach (var h in _harnesses)
        {
            h.Dispose();
        }
    }

    // --- Harness --------------------------------------------------------------

    private sealed class DocHarness : IDisposable
    {
        public TestDbContextFactory Factory { get; } = new();
        public AgentXDbContext Db { get; }
        public StubProcessor Processor { get; }
        public Mock<IVectorStore> VectorStore { get; } = new();
        public Mock<IKeywordSearchService> KeywordSearch { get; } = new();
        public Mock<ISearchCacheService> SearchCache { get; } = new();
        public Mock<ISettingsService> Settings { get; } = new();
        public Mock<ILogger> Logger { get; } = new();
        public DocumentService Service { get; }
        public string TempDir { get; }

        public DocHarness(StubProcessor? processor, bool withVectorStore, IEnumerable<IDocumentProcessor>? processors)
        {
            Db = Factory.CreateContext();
            Processor = processor ?? new StubProcessor(new[] { ".txt", ".md", ".pdf", ".xyz" });
            var procList = processors ?? new IDocumentProcessor[] { Processor };

            TempDir = Path.Combine(Path.GetTempPath(), "agentx-doc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(TempDir);

            Service = new DocumentService(
                Db,
                procList,
                Settings.Object,
                Logger.Object,
                withVectorStore ? VectorStore.Object : null,
                KeywordSearch.Object,
                SearchCache.Object);
        }

        /// <summary>Writes a real file into the per-test temp directory and returns its full path.</summary>
        public string WriteFile(string name, string content = "the quick brown fox jumps over the lazy dog")
        {
            var path = Path.Combine(TempDir, name);
            File.WriteAllText(path, content);
            return path;
        }

        /// <summary>Applies a seed action against a fresh context that shares the in-memory database.</summary>
        public void Seed(Action<AgentXDbContext> seed)
        {
            using var ctx = Factory.CreateContext();
            seed(ctx);
            ctx.SaveChanges();
        }

        /// <summary>A fresh context over the same in-memory database for assertions.</summary>
        public AgentXDbContext Fresh() => Factory.CreateContext();

        public void Dispose()
        {
            Db.Dispose();
            Factory.Dispose();
            try
            {
                if (Directory.Exists(TempDir))
                {
                    Directory.Delete(TempDir, recursive: true);
                }
            }
            catch
            {
                /* best-effort temp cleanup */
            }
        }
    }

    /// <summary>
    /// Deterministic <see cref="IDocumentProcessor"/> double: routes by extension membership and
    /// returns a configurable <see cref="ProcessedDocument"/> (freshly built per call so callers may
    /// safely mutate its metadata).
    /// </summary>
    private sealed class StubProcessor : IDocumentProcessor
    {
        private readonly Func<string, ProcessedDocument> _factory;

        public IReadOnlySet<string> SupportedExtensions { get; }
        public List<string> ProcessedPaths { get; } = new();
        public Exception? ThrowOnProcess { get; set; }

        public StubProcessor(IEnumerable<string> extensions, Func<string, ProcessedDocument>? factory = null)
        {
            SupportedExtensions = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
            _factory = factory ?? (path => new ProcessedDocument
            {
                FilePath = path,
                FileName = Path.GetFileName(path),
                ExtractedText = "stub extracted text",
                ExtractedTitle = "Stub Title",
                PageCount = 3,
                WordCount = 42,
                Language = "en",
                Metadata = new DocumentMetadata()
            });
        }

        public bool CanProcess(string filePath)
        {
            var ext = Path.GetExtension(filePath);
            return !string.IsNullOrEmpty(ext) && SupportedExtensions.Contains(ext);
        }

        public Task<ProcessedDocument> ProcessAsync(string filePath, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (ThrowOnProcess is not null)
            {
                throw ThrowOnProcess;
            }

            ProcessedPaths.Add(filePath);
            return Task.FromResult(_factory(filePath));
        }
    }

    // --- Seed helpers ---------------------------------------------------------

    private static DocumentEntity NewDoc(
        string fileName = "doc.txt",
        string fileType = "txt",
        string? hash = null,
        long size = 100,
        string status = "completed",
        DateTime? importedAt = null,
        string? filePath = null)
    {
        return new DocumentEntity
        {
            FileName = fileName,
            FilePath = filePath ?? $"C:\\vault\\{fileName}",
            FileType = fileType,
            ContentHash = hash ?? Guid.NewGuid().ToString("N"),
            FileSizeBytes = size,
            ImportedAt = importedAt ?? DateTime.UtcNow,
            FileModifiedAt = DateTime.UtcNow,
            IndexingStatus = status
        };
    }

    // -- Constructor guards --

    [Fact]
    public void Ctor_NullDb_Throws()
    {
        var act = () => new DocumentService(
            null!, Array.Empty<IDocumentProcessor>(), new Mock<ISettingsService>().Object, new Mock<ILogger>().Object);

        act.Should().Throw<ArgumentNullException>().WithParameterName("db");
    }

    [Fact]
    public void Ctor_NullProcessors_Throws()
    {
        using var factory = new TestDbContextFactory();
        using var db = factory.CreateContext();

        var act = () => new DocumentService(
            db, null!, new Mock<ISettingsService>().Object, new Mock<ILogger>().Object);

        act.Should().Throw<ArgumentNullException>().WithParameterName("processors");
    }

    [Fact]
    public void Ctor_NullSettings_Throws()
    {
        using var factory = new TestDbContextFactory();
        using var db = factory.CreateContext();

        var act = () => new DocumentService(
            db, Array.Empty<IDocumentProcessor>(), null!, new Mock<ILogger>().Object);

        act.Should().Throw<ArgumentNullException>().WithParameterName("settingsService");
    }

    [Fact]
    public void Ctor_NullLogger_Throws()
    {
        using var factory = new TestDbContextFactory();
        using var db = factory.CreateContext();

        var act = () => new DocumentService(
            db, Array.Empty<IDocumentProcessor>(), new Mock<ISettingsService>().Object, null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("logger");
    }

    // -- ImportFileAsync --

    [Fact]
    public async Task ImportFileAsync_FileMissing_ThrowsFileNotFound()
    {
        var h = NewHarness();
        var missing = Path.Combine(h.TempDir, "nope.txt");

        var act = () => h.Service.ImportFileAsync(missing);

        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    [Fact]
    public async Task ImportFileAsync_NoExtension_ThrowsInvalidOperation()
    {
        var h = NewHarness();
        var path = h.WriteFile("extensionless");

        var act = () => h.Service.ImportFileAsync(path);

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*Cannot determine file type*");
    }

    [Fact]
    public async Task ImportFileAsync_UnsupportedType_ThrowsNotSupported()
    {
        // Processor only handles .txt; a .zzz file has a valid extension but no processor.
        var h = NewHarness(new StubProcessor(new[] { ".txt" }));
        var path = h.WriteFile("data.zzz");

        var act = () => h.Service.ImportFileAsync(path);

        await act.Should().ThrowAsync<NotSupportedException>();
    }

    [Fact]
    public async Task ImportFileAsync_FormatOnlyAnActivePluginHandles_UsesThePluginProcessor()
    {
        // Plugins that implement IDocumentProcessorPlugin contribute processors through
        // IPluginDocumentProcessorSource; they cover formats no built-in processor accepts.
        var h = NewHarness(new StubProcessor(new[] { ".txt" }));
        var pluginProcessor = new StubProcessor(new[] { ".zzz", ".txt" });
        var plugins = new Mock<IPluginDocumentProcessorSource>();
        plugins.Setup(p => p.GetDocumentProcessors()).Returns(new IDocumentProcessor[] { pluginProcessor });
        var service = new DocumentService(
            h.Db,
            new IDocumentProcessor[] { h.Processor },
            h.Settings.Object,
            h.Logger.Object,
            vectorStore: null,
            h.KeywordSearch.Object,
            h.SearchCache.Object,
            plugins.Object);

        service.CanProcess("report.zzz").Should().BeTrue();
        service.GetSupportedExtensions().Should().Contain(new[] { ".txt", ".zzz" });

        await service.ImportFileAsync(h.WriteFile("data.zzz", "plugin format"));
        await service.ImportFileAsync(h.WriteFile("notes.txt", "built-in format"));

        pluginProcessor.ProcessedPaths.Should().ContainSingle().Which.Should().EndWith("data.zzz");
        h.Processor.ProcessedPaths.Should().ContainSingle().Which.Should().EndWith("notes.txt",
            "a built-in processor keeps the formats it handles");
    }

    [Fact]
    public async Task ImportFileAsync_Valid_PersistsPendingDocument()
    {
        var h = NewHarness();
        var path = h.WriteFile("notes.txt", "alpha beta gamma");

        var entity = await h.Service.ImportFileAsync(path);

        entity.Id.Should().BeGreaterThan(0);
        entity.FileName.Should().Be("notes.txt");
        entity.FileType.Should().Be("txt");
        entity.MimeType.Should().Be("text/plain");
        entity.IndexingStatus.Should().Be("pending");
        entity.WordCount.Should().Be(42);
        entity.PageCount.Should().Be(3);
        entity.ExtractedTitle.Should().Be("Stub Title");
        entity.Language.Should().Be("en");
        entity.ContentHash.Should().NotBeNullOrWhiteSpace();
        entity.FilePath.Should().Be(Path.GetFullPath(path));
        h.Processor.ProcessedPaths.Should().ContainSingle();

        using var fresh = h.Fresh();
        (await fresh.Documents.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ImportFileAsync_Valid_QueuesTheDocumentForIndexing()
    {
        // Imports used to create "pending" rows that nothing picked up until the next start.
        var h = NewHarness();
        var path = h.WriteFile("queued.txt", "alpha beta gamma");
        var raised = new List<DocumentPendingIndexingEventArgs>();
        h.Service.DocumentPendingIndexing += (_, e) => raised.Add(e);

        var entity = await h.Service.ImportFileAsync(path);

        raised.Should().ContainSingle();
        raised[0].DocumentId.Should().Be(entity.Id);
        raised[0].Extracted!.ExtractedText.Should().Be("stub extracted text");
    }

    [Fact]
    public async Task ImportExternalContentAsync_QueuesTheDocumentForIndexing()
    {
        var h = NewHarness();
        var path = h.WriteFile("event.txt", "calendar body");
        var raised = new List<long>();
        h.Service.DocumentPendingIndexing += (_, e) => raised.Add(e.DocumentId);

        var entity = await h.Service.ImportExternalContentAsync(path, "CalendarEvent", "Standup");

        raised.Should().Equal(entity.Id);
    }

    [Fact]
    public async Task ImportFileAsync_ExtractionFails_RecordsAFailedDocumentWithTheReason()
    {
        // An encrypted or corrupt file used to import as a "successful" zero-word document.
        // It is now kept as a failed document that says why, and is not queued for indexing.
        var h = NewHarness();
        h.Processor.ThrowOnProcess = new DocumentExtractionException("'locked.pdf' is password protected.");
        var raised = 0;
        h.Service.DocumentPendingIndexing += (_, _) => raised++;

        var entity = await h.Service.ImportFileAsync(h.WriteFile("locked.pdf", "%PDF-encrypted"));

        entity.IndexingStatus.Should().Be("failed");
        entity.IndexingError.Should().Be("'locked.pdf' is password protected.");
        entity.WordCount.Should().Be(0);
        raised.Should().Be(0);

        using var fresh = h.Fresh();
        (await fresh.Documents.SingleAsync()).IndexingStatus.Should().Be("failed");
    }

    [Fact]
    public async Task ImportFileAsync_UnexpectedProcessorError_IsRecordedWithAPrefix()
    {
        var h = NewHarness();
        h.Processor.ThrowOnProcess = new IOException("sharing violation");

        var entity = await h.Service.ImportFileAsync(h.WriteFile("busy.txt", "content"));

        entity.IndexingStatus.Should().Be("failed");
        entity.IndexingError.Should().Be("Text extraction failed: sharing violation");
    }

    [Fact]
    public async Task ImportExternalContentAsync_ExtractionFails_RecordsAFailedDocument()
    {
        var h = NewHarness();
        h.Processor.ThrowOnProcess = new DocumentExtractionException("unreadable");

        var entity = await h.Service.ImportExternalContentAsync(
            h.WriteFile("mail.txt", "body"), "EmailMessage", "Weekly update", sourceUrl: "https://mail.example.com/1");

        entity.IndexingStatus.Should().Be("failed");
        entity.IndexingError.Should().Be("unreadable");
        entity.MetadataJson.Should().Contain("mail.example.com");
    }

    [Fact]
    public async Task ImportFileAsync_FailingIndexingSubscriber_DoesNotFailTheImport()
    {
        var h = NewHarness();
        h.Service.DocumentPendingIndexing += (_, _) => throw new InvalidOperationException("subscriber bug");

        var entity = await h.Service.ImportFileAsync(h.WriteFile("safe.txt", "content"));

        entity.Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task ImportFileAsync_UnknownExtension_HasNullMimeType()
    {
        var h = NewHarness(new StubProcessor(new[] { ".xyz" }));
        var path = h.WriteFile("blob.xyz");

        var entity = await h.Service.ImportFileAsync(path);

        entity.FileType.Should().Be("xyz");
        entity.MimeType.Should().BeNull();
    }

    [Fact]
    public async Task ImportFileAsync_WithMetadata_SerializesMetadataJson()
    {
        var processor = new StubProcessor(new[] { ".txt" }, path => new ProcessedDocument
        {
            FilePath = path,
            WordCount = 10,
            Metadata = new DocumentMetadata
            {
                Author = "Ada Lovelace",
                Subject = "Analytical Engine",
                Custom = { ["pages"] = "5" }
            }
        });
        var h = NewHarness(processor);
        var path = h.WriteFile("paper.txt");

        var entity = await h.Service.ImportFileAsync(path);

        entity.MetadataJson.Should().NotBeNull();
        entity.MetadataJson.Should().Contain("Ada Lovelace");
        using var doc = JsonDocument.Parse(entity.MetadataJson!);
        doc.RootElement.GetProperty("author").GetString().Should().Be("Ada Lovelace");
    }

    [Fact]
    public async Task ImportFileAsync_EmptyMetadata_LeavesMetadataJsonNull()
    {
        var h = NewHarness(); // default processor -> empty DocumentMetadata
        var path = h.WriteFile("plain.txt");

        var entity = await h.Service.ImportFileAsync(path);

        entity.MetadataJson.Should().BeNull();
    }

    [Fact]
    public async Task ImportFileAsync_DuplicateContent_ThrowsInvalidOperation()
    {
        var h = NewHarness();
        var path = h.WriteFile("dup.txt", "identical bytes");

        await h.Service.ImportFileAsync(path); // first import succeeds

        var act = () => h.Service.ImportFileAsync(path); // same content hash

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*identical content already exists*");
    }

    [Fact]
    public async Task ImportFileAsync_WithExistingCollection_CreatesAssociation()
    {
        var h = NewHarness();
        long collectionId = 0;
        h.Seed(ctx =>
        {
            var c = new CollectionEntity { Name = "Research", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Collections.Add(c);
            ctx.SaveChanges();
            collectionId = c.Id;
        });
        var path = h.WriteFile("inbox.txt");

        var entity = await h.Service.ImportFileAsync(path, collectionId);

        using var fresh = h.Fresh();
        var link = await fresh.DocumentCollections.FindAsync(entity.Id, collectionId);
        link.Should().NotBeNull();
    }

    [Fact]
    public async Task ImportFileAsync_WithMissingCollection_SkipsAssociation()
    {
        var h = NewHarness();
        var path = h.WriteFile("orphan.txt");

        var entity = await h.Service.ImportFileAsync(path, collectionId: 9999);

        using var fresh = h.Fresh();
        (await fresh.DocumentCollections.CountAsync()).Should().Be(0);
        entity.Id.Should().BeGreaterThan(0);
    }

    // --- ImportPreparedDocumentAsync (web import) ---

    [Fact]
    public async Task ImportPreparedDocumentAsync_SavesTheDocumentWithItsCollectionLinkAndQueuesIt()
    {
        var h = NewHarness();
        long collectionId = 0;
        h.Seed(ctx =>
        {
            var collection = new CollectionEntity { Name = "Reading", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Collections.Add(collection);
            ctx.SaveChanges();
            collectionId = collection.Id;
        });
        var raised = new List<DocumentPendingIndexingEventArgs>();
        h.Service.DocumentPendingIndexing += (_, e) => raised.Add(e);

        var document = await h.Service.ImportPreparedDocumentAsync(
            NewDoc(fileName: "page.md", fileType: "web", hash: "page-hash", status: "pending"), collectionId);

        raised.Should().ContainSingle().Which.DocumentId.Should().Be(document.Id);
        raised[0].Extracted.Should().BeNull("the indexer reads the saved file itself");
        using var fresh = h.Fresh();
        fresh.Documents.Should().ContainSingle(d => d.Id == document.Id && d.FileType == "web");
        fresh.DocumentCollections.Should().ContainSingle(l => l.DocumentId == document.Id && l.CollectionId == collectionId);
        (await fresh.Collections.SingleAsync(c => c.Id == collectionId)).DocumentCount.Should().Be(1);
    }

    [Fact]
    public async Task ImportPreparedDocumentAsync_DuplicateContent_ThrowsTheVaultsDuplicateError()
    {
        var h = NewHarness();
        long existingId = 0;
        h.Seed(ctx =>
        {
            var existing = NewDoc(fileName: "saved.pdf", hash: "same-hash");
            ctx.Documents.Add(existing);
            ctx.SaveChanges();
            existingId = existing.Id;
        });

        var act = () => h.Service.ImportPreparedDocumentAsync(NewDoc(fileName: "page.md", hash: "same-hash", status: "pending"));

        (await act.Should().ThrowAsync<DuplicateDocumentException>()).Which.ExistingDocumentId.Should().Be(existingId);
        using var fresh = h.Fresh();
        fresh.Documents.Should().ContainSingle();
    }

    [Fact]
    public async Task ImportPreparedDocumentAsync_MissingCollection_SavesNothing()
    {
        var h = NewHarness();
        var raised = 0;
        h.Service.DocumentPendingIndexing += (_, _) => raised++;

        var act = () => h.Service.ImportPreparedDocumentAsync(NewDoc(fileName: "page.md", status: "pending"), collectionId: 404);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Collection 404 was not found*");
        raised.Should().Be(0);
        using var fresh = h.Fresh();
        fresh.Documents.Should().BeEmpty();
        h.Db.ChangeTracker.Entries().Should().BeEmpty();
    }

    // -- ImportExternalContentAsync --

    [Theory]
    [InlineData("", "CalendarEvent", "My Event")]
    [InlineData("   ", "CalendarEvent", "My Event")]
    public async Task ImportExternalContentAsync_BlankFilePath_Throws(string filePath, string type, string name)
    {
        var h = NewHarness();
        var act = () => h.Service.ImportExternalContentAsync(filePath, type, name);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task ImportExternalContentAsync_BlankFileType_Throws()
    {
        var h = NewHarness();
        var path = h.WriteFile("event.txt");
        var act = () => h.Service.ImportExternalContentAsync(path, "  ", "My Event");
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task ImportExternalContentAsync_BlankDisplayName_Throws()
    {
        var h = NewHarness();
        var path = h.WriteFile("event.txt");
        var act = () => h.Service.ImportExternalContentAsync(path, "CalendarEvent", "");
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task ImportExternalContentAsync_FileMissing_ThrowsFileNotFound()
    {
        var h = NewHarness();
        var missing = Path.Combine(h.TempDir, "ghost.txt");
        var act = () => h.Service.ImportExternalContentAsync(missing, "CalendarEvent", "Ghost");
        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    [Fact]
    public async Task ImportExternalContentAsync_NoProcessor_ThrowsNotSupported()
    {
        var h = NewHarness(new StubProcessor(new[] { ".txt" }));
        var path = h.WriteFile("payload.zzz");
        var act = () => h.Service.ImportExternalContentAsync(path, "CalendarEvent", "Z");
        await act.Should().ThrowAsync<NotSupportedException>();
    }

    [Fact]
    public async Task ImportExternalContentAsync_PreservesSemanticTypeAndDisplayName()
    {
        var h = NewHarness();
        var path = h.WriteFile("temp-event.txt");

        var entity = await h.Service.ImportExternalContentAsync(path, "CalendarEvent", "Quarterly Review");

        entity.FileType.Should().Be("CalendarEvent");
        entity.FileName.Should().Be("Quarterly Review");
        entity.ExtractedTitle.Should().Be("Quarterly Review");
        entity.MimeType.Should().Be("text/plain");
        entity.IndexingStatus.Should().Be("pending");
    }

    [Fact]
    public async Task ImportExternalContentAsync_WithSourceUrl_StoresUrlInMetadata()
    {
        var h = NewHarness();
        var path = h.WriteFile("temp-mail.txt");

        var entity = await h.Service.ImportExternalContentAsync(
            path, "EmailMessage", "Inbox Item", sourceUrl: "https://mail.example.com/123");

        entity.MetadataJson.Should().NotBeNull();
        entity.MetadataJson.Should().Contain("sourceUrl");
        entity.MetadataJson.Should().Contain("https://mail.example.com/123");
    }

    [Fact]
    public async Task ImportExternalContentAsync_WithExistingCollection_CreatesAssociation()
    {
        var h = NewHarness();
        long collectionId = 0;
        h.Seed(ctx =>
        {
            var c = new CollectionEntity { Name = "Mail", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Collections.Add(c);
            ctx.SaveChanges();
            collectionId = c.Id;
        });
        var path = h.WriteFile("temp.txt");

        var entity = await h.Service.ImportExternalContentAsync(
            path, "EmailMessage", "Item", collectionId: collectionId);

        using var fresh = h.Fresh();
        (await fresh.DocumentCollections.FindAsync(entity.Id, collectionId)).Should().NotBeNull();
    }

    [Fact]
    public async Task ImportExternalContentAsync_WithMissingCollection_SkipsAssociation()
    {
        var h = NewHarness();
        var path = h.WriteFile("temp.txt");

        await h.Service.ImportExternalContentAsync(path, "EmailMessage", "Item", collectionId: 4242);

        using var fresh = h.Fresh();
        (await fresh.DocumentCollections.CountAsync()).Should().Be(0);
    }

    // -- ImportFilesAsync (batch) --

    [Fact]
    public async Task ImportFilesAsync_NullList_ReturnsEmpty()
    {
        var h = NewHarness();
        var result = await h.Service.ImportFilesAsync(null!);
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task ImportFilesAsync_EmptyList_ReturnsEmpty()
    {
        var h = NewHarness();
        var result = await h.Service.ImportFilesAsync(Array.Empty<string>());
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task ImportFilesAsync_AllValid_ImportsAllAndReportsProgress()
    {
        var h = NewHarness();
        var paths = new[]
        {
            h.WriteFile("a.txt", "content a"),
            h.WriteFile("b.txt", "content b"),
            h.WriteFile("c.txt", "content c")
        };
        var progress = new List<int>();

        var result = await h.Service.ImportFilesAsync(paths, progress: new SyncProgress<int>(progress.Add));

        result.Should().HaveCount(3);
        progress.Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task ImportFilesAsync_OneFails_SkipsAndContinues()
    {
        var h = NewHarness(new StubProcessor(new[] { ".txt" }));
        var paths = new[]
        {
            h.WriteFile("ok1.txt", "one"),
            h.WriteFile("bad.zzz", "unsupported"),
            h.WriteFile("ok2.txt", "two")
        };
        var progress = new List<int>();

        var result = await h.Service.ImportFilesAsync(paths, progress: new SyncProgress<int>(progress.Add));

        result.Should().HaveCount(2); // bad.zzz skipped
        progress.Should().Equal(1, 2, 3); // progress still reported for every attempt
    }

    [Fact]
    public async Task ImportFilesAsync_CancelledToken_Throws()
    {
        var h = NewHarness();
        var paths = new[] { h.WriteFile("x.txt") };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => h.Service.ImportFilesAsync(paths, ct: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // The vault reported "Successfully imported N file(s)" for any batch, although files
    // that failed were only logged and duplicates were silently dropped. The report says
    // what actually happened to each file.

    [Fact]
    public async Task ImportFilesWithReportAsync_ReportsImportedUnreadableDuplicateAndFailedFiles()
    {
        var processor = new StubProcessor(new[] { ".txt", ".pdf" }, path =>
            path.EndsWith("locked.pdf", StringComparison.Ordinal)
                ? throw new DocumentExtractionException("The PDF is password protected.")
                : new ProcessedDocument
                {
                    FilePath = path,
                    FileName = Path.GetFileName(path),
                    ExtractedText = "text",
                    WordCount = 1,
                    Metadata = new DocumentMetadata()
                });
        var h = NewHarness(processor);
        var existing = h.WriteFile("existing.txt", "already in the vault");
        var existingDocument = await h.Service.ImportFileAsync(existing);

        var fresh = h.WriteFile("fresh.txt", "new content");
        var copy = h.WriteFile("copy.txt", "already in the vault");
        var locked = h.WriteFile("locked.pdf", "encrypted bytes");
        var unsupported = h.WriteFile("notes.zzz", "no processor");
        var missing = Path.Combine(h.TempDir, "gone.txt");
        var progress = new List<int>();

        var report = await h.Service.ImportFilesWithReportAsync(
            new[] { fresh, copy, locked, unsupported, missing },
            progress: new SyncProgress<int>(progress.Add));

        report.Imported.Select(d => d.FileName).Should().BeEquivalentTo(new[] { "fresh.txt", "locked.pdf" });
        report.ExtractionFailedCount.Should().Be(1);
        report.Imported.Single(d => d.FileName == "locked.pdf").IndexingError.Should().Be("The PDF is password protected.");
        // The duplicate names the document it matched, so a caller can use that document
        // (Collections adds it to the collection instead of skipping the file).
        report.Duplicates.Should().Equal(new DocumentImportDuplicate(copy, existingDocument.Id, "existing.txt"));
        report.Failed.Should().Equal(
            new DocumentImportFailure(unsupported, DocumentImportProblem.UnsupportedType),
            new DocumentImportFailure(missing, DocumentImportProblem.FileMissing));
        progress.Should().Equal(1, 2, 3, 4, 5);
    }

    [Theory]
    [InlineData(typeof(FileNotFoundException), DocumentImportProblem.FileMissing)]
    [InlineData(typeof(DirectoryNotFoundException), DocumentImportProblem.FileMissing)]
    [InlineData(typeof(NotSupportedException), DocumentImportProblem.UnsupportedType)]
    [InlineData(typeof(UnauthorizedAccessException), DocumentImportProblem.Unreadable)]
    [InlineData(typeof(IOException), DocumentImportProblem.Unreadable)]
    [InlineData(typeof(InvalidOperationException), DocumentImportProblem.Other)]
    public void DocumentImportFailure_TellsWhatTheUserCanDoSomethingAbout(Type exception, DocumentImportProblem problem) =>
        DocumentImportFailure.From("a.pdf", (Exception)Activator.CreateInstance(exception)!)
            .Should().Be(new DocumentImportFailure("a.pdf", problem));

    [Fact]
    public async Task ImportFilesWithReportAsync_AllowDuplicates_ImportsTheCopyAsASeparateDocument()
    {
        // "Import all anyway" re-submitted the duplicates through the normal import, which
        // rejected them again, so they could never be imported.
        var h = NewHarness();
        var original = h.WriteFile("original.txt", "same bytes");
        var copy = h.WriteFile("copy.txt", "same bytes");
        var first = await h.Service.ImportFileAsync(original);

        var report = await h.Service.ImportFilesWithReportAsync(new[] { copy }, allowDuplicates: true);

        report.Duplicates.Should().BeEmpty();
        report.Imported.Should().ContainSingle();
        report.Imported[0].Id.Should().NotBe(first.Id);
        report.Imported[0].ContentHash.Should().Be(first.ContentHash);

        using var fresh = h.Fresh();
        (await fresh.Documents.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task ImportFileAsync_DuplicateContent_ThrowsATypedExceptionNamingTheExistingDocument()
    {
        var h = NewHarness();
        var first = await h.Service.ImportFileAsync(h.WriteFile("first.txt", "twin"));

        var act = () => h.Service.ImportFileAsync(h.WriteFile("second.txt", "twin"));

        var thrown = (await act.Should().ThrowAsync<DuplicateDocumentException>()).Which;
        thrown.ExistingDocumentId.Should().Be(first.Id);
        thrown.ExistingFileName.Should().Be("first.txt");
    }

    // -- GetDocumentAsync / GetDocumentByHashAsync --

    [Fact]
    public async Task GetDocumentAsync_Existing_ReturnsWithIncludes()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        var doc = await h.Service.GetDocumentAsync(id);

        doc.Should().NotBeNull();
        doc!.Id.Should().Be(id);
        doc.DocumentCollections.Should().NotBeNull();
        doc.DocumentTags.Should().NotBeNull();
    }

    [Fact]
    public async Task GetDocumentAsync_Missing_ReturnsNull()
    {
        var h = NewHarness();
        (await h.Service.GetDocumentAsync(123)).Should().BeNull();
    }

    [Fact]
    public async Task GetDocumentByHashAsync_BlankHash_ReturnsNull()
    {
        var h = NewHarness();
        (await h.Service.GetDocumentByHashAsync("   ")).Should().BeNull();
    }

    [Fact]
    public async Task GetDocumentByHashAsync_Found_ReturnsDocument()
    {
        var h = NewHarness();
        h.Seed(ctx => { ctx.Documents.Add(NewDoc(hash: "deadbeef")); ctx.SaveChanges(); });

        var doc = await h.Service.GetDocumentByHashAsync("deadbeef");

        doc.Should().NotBeNull();
        doc!.ContentHash.Should().Be("deadbeef");
    }

    [Fact]
    public async Task GetDocumentByHashAsync_NotFound_ReturnsNull()
    {
        var h = NewHarness();
        (await h.Service.GetDocumentByHashAsync("nomatch")).Should().BeNull();
    }

    // -- GetDocumentPreviewTextAsync --

    [Fact]
    public async Task GetDocumentPreviewTextAsync_ShortSummary_ReturnsTrimmed()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            d.Summary = "  A concise summary.  ";
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        var preview = await h.Service.GetDocumentPreviewTextAsync(id);

        preview.Should().Be("A concise summary.");
    }

    [Fact]
    public async Task GetDocumentPreviewTextAsync_LongSummary_TruncatesWithEllipsis()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            d.Summary = new string('x', 500);
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        var preview = await h.Service.GetDocumentPreviewTextAsync(id, maxChars: 200);

        preview.Should().EndWith("...");
        preview!.Length.Should().Be(203); // 200 chars + "..."
    }

    [Fact]
    public async Task GetDocumentPreviewTextAsync_BelowMinClampsTo200()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            d.Summary = new string('y', 400);
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        // maxChars below the 200 floor -> clamped up to 200.
        var preview = await h.Service.GetDocumentPreviewTextAsync(id, maxChars: 5);

        preview!.Length.Should().Be(203);
    }

    [Fact]
    public async Task GetDocumentPreviewTextAsync_NoSummary_FallsBackToFirstChunk()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            // Out-of-order chunk indices to exercise the OrderBy(ChunkIndex) projection.
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 1, Content = "second chunk" });
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "  first chunk  " });
            ctx.SaveChanges();
        });

        var preview = await h.Service.GetDocumentPreviewTextAsync(id);

        preview.Should().Be("first chunk");
    }

    [Fact]
    public async Task GetDocumentPreviewTextAsync_LongChunk_Truncates()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = new string('z', 600) });
            ctx.SaveChanges();
        });

        var preview = await h.Service.GetDocumentPreviewTextAsync(id, maxChars: 300);

        preview.Should().EndWith("...");
        preview!.Length.Should().Be(303);
    }

    [Fact]
    public async Task GetDocumentPreviewTextAsync_NoSummaryNoChunk_ReturnsNull()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        (await h.Service.GetDocumentPreviewTextAsync(id)).Should().BeNull();
    }

    // -- GetAllDocumentsAsync (filters + sorting) --

    [Fact]
    public async Task GetAllDocumentsAsync_NoFilters_ReturnsAllNewestFirst()
    {
        var h = NewHarness();
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "old.txt", importedAt: t0));
            ctx.Documents.Add(NewDoc(fileName: "new.txt", importedAt: t0.AddDays(5)));
            ctx.SaveChanges();
        });

        // sortBy: null pins resolution to the extended overload (no shared-signature ambiguity).
        var result = await h.Service.GetAllDocumentsAsync(sortBy: null);

        result.Should().HaveCount(2);
        result[0].FileName.Should().Be("new.txt"); // newest first
    }

    [Fact]
    public async Task GetAllDocumentsAsync_SimpleOverload_DelegatesWithFilters()
    {
        var h = NewHarness();
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "a.pdf", fileType: "pdf", status: "completed"));
            ctx.Documents.Add(NewDoc(fileName: "b.txt", fileType: "txt", status: "pending"));
            ctx.SaveChanges();
        });

        // The 2-arg overload delegates into the extended overload.
        var result = await h.Service.GetAllDocumentsAsync(".PDF", "COMPLETED");

        result.Should().ContainSingle();
        result[0].FileType.Should().Be("pdf");
    }

    [Theory]
    [InlineData("word", new[] { "letter.docx" })]
    [InlineData("text", new[] { "notes.md", "log.txt" })]
    [InlineData("code", new[] { "Program.cs", "script.py", "page.html" })]
    [InlineData("image", new[] { "photo.jpg", "scan.png" })]
    [InlineData("audio", new[] { "memo.mp3" })]
    [InlineData("pdf", new[] { "report.pdf" })]
    [InlineData("web", new[] { "An article" })]
    [InlineData("CalendarEvent", new[] { "Planning meeting" })]
    [InlineData("EmailMessage", new[] { "Re: Budget" })]
    public async Task GetAllDocumentsAsync_FileTypeFilter_MatchesTheFamilyOfEachKey(
        string filter, string[] expected)
    {
        // The Code and Images keys filtered on FileType "code" and "image", but FileType is
        // the extension without the dot, so both always showed an empty vault. The connectors
        // store their types with capitals, which the lower-case filter never matched.
        var h = NewHarness();
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "Program.cs", fileType: "cs"));
            ctx.Documents.Add(NewDoc(fileName: "script.py", fileType: "py"));
            ctx.Documents.Add(NewDoc(fileName: "page.html", fileType: "html"));
            ctx.Documents.Add(NewDoc(fileName: "photo.jpg", fileType: "jpg"));
            ctx.Documents.Add(NewDoc(fileName: "scan.png", fileType: "png"));
            ctx.Documents.Add(NewDoc(fileName: "report.pdf", fileType: "pdf"));
            ctx.Documents.Add(NewDoc(fileName: "notes.md", fileType: "md"));
            ctx.Documents.Add(NewDoc(fileName: "log.txt", fileType: "txt"));
            ctx.Documents.Add(NewDoc(fileName: "letter.docx", fileType: "docx"));
            ctx.Documents.Add(NewDoc(fileName: "memo.mp3", fileType: "mp3"));
            ctx.Documents.Add(NewDoc(fileName: "An article", fileType: "web"));
            ctx.Documents.Add(NewDoc(fileName: "Planning meeting", fileType: "CalendarEvent"));
            ctx.Documents.Add(NewDoc(fileName: "Re: Budget", fileType: "EmailMessage"));
            ctx.SaveChanges();
        });

        var result = await h.Service.GetAllDocumentsAsync(fileTypeFilter: filter, sortBy: null);

        result.Select(d => d.FileName).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task GetAllDocumentsAsync_NotIndexed_ListsEverythingSearchDoesNotReach()
    {
        var h = NewHarness();
        h.Seed(ctx =>
        {
            foreach (var status in new[] { "pending", "processing", "failed", "completed" })
            {
                ctx.Documents.Add(NewDoc(fileName: status, status: status));
            }

            ctx.SaveChanges();
        });

        var result = await h.Service.GetAllDocumentsAsync(
            statusFilter: DocumentStatusFilter.NotIndexed, sortBy: null);

        result.Select(d => d.FileName).Should().BeEquivalentTo("pending", "processing", "failed");
    }

    [Fact]
    public async Task GetAllDocumentsAsync_StatusFilter_Filters()
    {
        var h = NewHarness();
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "p.txt", status: "pending"));
            ctx.Documents.Add(NewDoc(fileName: "c.txt", status: "completed"));
            ctx.SaveChanges();
        });

        var result = await h.Service.GetAllDocumentsAsync(statusFilter: "pending", sortBy: null);

        result.Should().ContainSingle();
        result[0].FileName.Should().Be("p.txt");
    }

    [Fact]
    public async Task GetAllDocumentsAsync_TagFilter_FiltersByTag()
    {
        var h = NewHarness();
        long taggedId = 0;
        h.Seed(ctx =>
        {
            var tagged = NewDoc(fileName: "tagged.txt");
            var untagged = NewDoc(fileName: "untagged.txt");
            ctx.Documents.AddRange(tagged, untagged);
            var tag = new TagEntity { Name = "Important", CreatedAt = DateTime.UtcNow };
            ctx.Tags.Add(tag);
            ctx.SaveChanges();
            taggedId = tagged.Id;
            ctx.DocumentTags.Add(new DocumentTagEntity { DocumentId = tagged.Id, TagId = tag.Id, AssignedAt = DateTime.UtcNow, Confidence = 1.0 });
            ctx.SaveChanges();
        });

        var result = await h.Service.GetAllDocumentsAsync(tagFilter: "important");

        result.Should().ContainSingle();
        result[0].Id.Should().Be(taggedId);
    }

    [Fact]
    public async Task GetAllDocumentsAsync_CollectionFilter_Filters()
    {
        var h = NewHarness();
        long collId = 0;
        long inCollId = 0;
        h.Seed(ctx =>
        {
            var inColl = NewDoc(fileName: "in.txt");
            var outColl = NewDoc(fileName: "out.txt");
            ctx.Documents.AddRange(inColl, outColl);
            var c = new CollectionEntity { Name = "Set", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Collections.Add(c);
            ctx.SaveChanges();
            collId = c.Id;
            inCollId = inColl.Id;
            ctx.DocumentCollections.Add(new DocumentCollectionEntity { DocumentId = inColl.Id, CollectionId = c.Id, AddedAt = DateTime.UtcNow });
            ctx.SaveChanges();
        });

        var result = await h.Service.GetAllDocumentsAsync(collectionId: collId);

        result.Should().ContainSingle();
        result[0].Id.Should().Be(inCollId);
    }

    [Fact]
    public async Task GetAllDocumentsAsync_DateRange_Filters()
    {
        var h = NewHarness();
        var anchor = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "before.txt", importedAt: anchor.AddDays(-10)));
            ctx.Documents.Add(NewDoc(fileName: "within.txt", importedAt: anchor));
            ctx.Documents.Add(NewDoc(fileName: "after.txt", importedAt: anchor.AddDays(10)));
            ctx.SaveChanges();
        });

        var result = await h.Service.GetAllDocumentsAsync(
            importedAfter: anchor.AddDays(-1), importedBefore: anchor.AddDays(1));

        result.Should().ContainSingle();
        result[0].FileName.Should().Be("within.txt");
    }

    // Fixture (BINARY-collation, all-lowercase names so ASCII order == alphabetical):
    //   alpha.txt  type aaa  size   10  imported t0+1
    //   delta.txt  type aaa  size    5  imported t0+3
    //   mid.txt    type mmm  size   50  imported t0+2
    //   zeta.txt   type zzz  size 9999  imported t0+4 (newest & biggest)
    // name -> alpha (first alphabetically); size -> zeta (largest); type -> delta
    //   (aaa group, then ImportedAt desc -> delta before alpha); date/unknown -> zeta (newest).
    [Theory]
    [InlineData("name", "alpha.txt")]
    [InlineData("size", "zeta.txt")]
    [InlineData("type", "delta.txt")]
    [InlineData("date", "zeta.txt")]
    [InlineData("unrecognized", "zeta.txt")]
    public async Task GetAllDocumentsAsync_Sorting_OrdersByRequestedField(string sortBy, string expectedFirst)
    {
        var h = NewHarness();
        var t0 = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "alpha.txt", fileType: "aaa", size: 10, importedAt: t0.AddDays(1)));
            ctx.Documents.Add(NewDoc(fileName: "delta.txt", fileType: "aaa", size: 5, importedAt: t0.AddDays(3)));
            ctx.Documents.Add(NewDoc(fileName: "mid.txt", fileType: "mmm", size: 50, importedAt: t0.AddDays(2)));
            ctx.Documents.Add(NewDoc(fileName: "zeta.txt", fileType: "zzz", size: 9999, importedAt: t0.AddDays(4)));
            ctx.SaveChanges();
        });

        var result = await h.Service.GetAllDocumentsAsync(sortBy: sortBy);

        result[0].FileName.Should().Be(expectedFirst);
    }

    // -- GetRecentDocumentsAsync --

    [Fact]
    public async Task GetRecentDocumentsAsync_RespectsLimitAndOrder()
    {
        var h = NewHarness();
        var t0 = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        h.Seed(ctx =>
        {
            for (int i = 0; i < 5; i++)
            {
                ctx.Documents.Add(NewDoc(fileName: $"d{i}.txt", importedAt: t0.AddDays(i)));
            }
            ctx.SaveChanges();
        });

        var result = await h.Service.GetRecentDocumentsAsync(limit: 2);

        result.Should().HaveCount(2);
        result[0].FileName.Should().Be("d4.txt");
        result[1].FileName.Should().Be("d3.txt");
    }

    [Fact]
    public async Task GetRecentDocumentsAsync_NonPositiveLimit_NormalizesToOne()
    {
        var h = NewHarness();
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "a.txt"));
            ctx.Documents.Add(NewDoc(fileName: "b.txt"));
            ctx.SaveChanges();
        });

        var result = await h.Service.GetRecentDocumentsAsync(limit: 0);

        result.Should().ContainSingle();
    }

    // -- DeleteDocumentAsync --

    [Fact]
    public async Task DeleteDocumentAsync_Missing_NoThrow()
    {
        var h = NewHarness();
        var act = () => h.Service.DeleteDocumentAsync(404);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task DeleteDocumentAsync_WithEmbeddedChunks_DeletesEmbeddingsAndDocument()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "c0", IsEmbedded = true, VectorRowId = 10 });
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 1, Content = "c1", IsEmbedded = true, VectorRowId = 11 });
            ctx.SaveChanges();
        });

        await h.Service.DeleteDocumentAsync(id);

        h.VectorStore.Verify(
            v => v.DeleteEmbeddingsForDocumentAsync(id, It.Is<IReadOnlyList<long>>(l => l.Count == 2), It.IsAny<CancellationToken>()),
            Times.Once);

        using var fresh = h.Fresh();
        (await fresh.Documents.CountAsync()).Should().Be(0);
        (await fresh.DocumentChunks.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeleteDocumentAsync_VectorStoreThrows_StillDeletes()
    {
        var h = NewHarness();
        h.VectorStore
            .Setup(v => v.DeleteEmbeddingsForDocumentAsync(It.IsAny<long>(), It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("vec down"));
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "c0", IsEmbedded = true, VectorRowId = 1 });
            ctx.SaveChanges();
        });

        await h.Service.DeleteDocumentAsync(id);

        using var fresh = h.Fresh();
        (await fresh.Documents.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeleteDocumentAsync_NoVectorStore_DeletesWithoutVectorCall()
    {
        var h = NewHarness(withVectorStore: false);
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "c0", IsEmbedded = true, VectorRowId = 1 });
            ctx.SaveChanges();
        });

        await h.Service.DeleteDocumentAsync(id);

        using var fresh = h.Fresh();
        (await fresh.Documents.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeleteDocumentAsync_RemovesTheVectorsOfEveryChunk_AlsoOfThoseNotStampedYet()
    {
        // The indexer stores a chunk's vector before it marks the chunk as embedded, so the
        // mark cannot decide which vectors exist.
        var h = NewHarness();
        long id = 0, chunkId = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            var chunk = new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "c0", IsEmbedded = false };
            ctx.DocumentChunks.Add(chunk);
            ctx.SaveChanges();
            chunkId = chunk.Id;
        });

        await h.Service.DeleteDocumentAsync(id);

        h.VectorStore.Verify(
            v => v.DeleteEmbeddingsForDocumentAsync(
                id, It.Is<IReadOnlyList<long>>(ids => ids.SequenceEqual(new[] { chunkId })), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task DeleteDocumentAsync_RemovesKeywordRowsAndInvalidatesCachedResults()
    {
        // Keyword hits carry their indexed text into RAG context, so a delete that leaves
        // FTS rows (or cached result sets) behind keeps serving the deleted text.
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        await h.Service.DeleteDocumentAsync(id);

        h.KeywordSearch.Verify(k => k.RemoveDocumentFromFtsAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        h.SearchCache.Verify(c => c.InvalidateForDocument(id), Times.Once);
    }

    [Fact]
    public async Task DeleteDocumentAsync_DecrementsTheCountOfEveryCollectionItBelongedTo()
    {
        var h = NewHarness();
        long id = 0, first = 0, second = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            var a = new CollectionEntity { Name = "A", DocumentCount = 3, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            var b = new CollectionEntity { Name = "B", DocumentCount = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Documents.Add(d);
            ctx.Collections.AddRange(a, b);
            ctx.SaveChanges();
            id = d.Id;
            first = a.Id;
            second = b.Id;
            ctx.DocumentCollections.Add(new DocumentCollectionEntity { DocumentId = id, CollectionId = first, AddedAt = DateTime.UtcNow });
            ctx.DocumentCollections.Add(new DocumentCollectionEntity { DocumentId = id, CollectionId = second, AddedAt = DateTime.UtcNow });
        });

        await h.Service.DeleteDocumentAsync(id);

        using var fresh = h.Fresh();
        (await fresh.Collections.SingleAsync(c => c.Id == first)).DocumentCount.Should().Be(2);
        (await fresh.Collections.SingleAsync(c => c.Id == second)).DocumentCount.Should().Be(0);
    }

    [Fact]
    public async Task ImportFileAsync_IntoACollection_IncrementsItsDocumentCount()
    {
        var h = NewHarness();
        long collectionId = 0;
        h.Seed(ctx =>
        {
            var c = new CollectionEntity { Name = "Inbox", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Collections.Add(c);
            ctx.SaveChanges();
            collectionId = c.Id;
        });

        await h.Service.ImportFileAsync(h.WriteFile("counted.txt", "one"), collectionId);
        await h.Service.BulkAssignToCollectionAsync(
            new[] { (await h.Service.ImportFileAsync(h.WriteFile("later.txt", "two"))).Id }, collectionId);

        using var fresh = h.Fresh();
        (await fresh.Collections.SingleAsync(c => c.Id == collectionId)).DocumentCount.Should().Be(2);
    }

    [Fact]
    public async Task DeleteDocumentAsync_KeywordIndexThrows_StillDeletes()
    {
        var h = NewHarness();
        h.KeywordSearch
            .Setup(k => k.RemoveDocumentFromFtsAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("fts down"));
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        await h.Service.DeleteDocumentAsync(id);

        using var fresh = h.Fresh();
        (await fresh.Documents.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeleteDocumentAsync_RemovesChunksAndLinksEvenWhenTheDocumentWasLoadedWithoutThem()
    {
        var h = NewHarness();
        long id = 0;
        long collectionId = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            var c = new CollectionEntity { Name = "Research", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Documents.Add(d);
            ctx.Collections.Add(c);
            ctx.SaveChanges();
            id = d.Id;
            collectionId = c.Id;
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "c0" });
            ctx.DocumentCollections.Add(new DocumentCollectionEntity { DocumentId = id, CollectionId = collectionId, AddedAt = DateTime.UtcNow });
            ctx.SaveChanges();
        });

        await h.Service.DeleteDocumentAsync(id);

        using var fresh = h.Fresh();
        (await fresh.DocumentChunks.CountAsync()).Should().Be(0);
        (await fresh.DocumentCollections.CountAsync()).Should().Be(0);
        (await fresh.Collections.CountAsync()).Should().Be(1, "only the document goes, not the collection");
    }

    // -- ReindexDocumentAsync --

    [Fact]
    public async Task ReindexDocumentAsync_Missing_ThrowsInvalidOperation()
    {
        var h = NewHarness();
        var act = () => h.Service.ReindexDocumentAsync(999);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ReindexDocumentAsync_SourceFileGone_MarksFailedAndThrows()
    {
        var h = NewHarness();
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(filePath: Path.Combine(h.TempDir, "vanished.txt"));
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        var act = () => h.Service.ReindexDocumentAsync(id);

        await act.Should().ThrowAsync<FileNotFoundException>();
        using var fresh = h.Fresh();
        var doc = await fresh.Documents.FindAsync(id);
        doc!.IndexingStatus.Should().Be("failed");
        doc.IndexingError.Should().Contain("no longer exists");
    }

    [Fact]
    public async Task ReindexDocumentAsync_NoProcessor_MarksFailedAndThrows()
    {
        var h = NewHarness(new StubProcessor(new[] { ".txt" }));
        var orphan = h.WriteFile("orphan.zzz", "unsupported but present");
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "orphan.zzz", fileType: "zzz", filePath: orphan);
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        var act = () => h.Service.ReindexDocumentAsync(id);

        await act.Should().ThrowAsync<NotSupportedException>();
        using var fresh = h.Fresh();
        (await fresh.Documents.FindAsync(id))!.IndexingStatus.Should().Be("failed");
    }

    [Fact]
    public async Task ReindexDocumentAsync_Valid_ResetsToPendingAndClearsChunks()
    {
        var h = NewHarness();
        var path = h.WriteFile("live.txt", "current content");
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "live.txt", filePath: path, status: "completed");
            d.ChunkCount = 3;
            d.LastIndexedAt = DateTime.UtcNow;
            d.IndexingError = "stale error";
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "old", IsEmbedded = true, VectorRowId = 7 });
            ctx.SaveChanges();
        });

        await h.Service.ReindexDocumentAsync(id);

        h.VectorStore.Verify(
            v => v.DeleteEmbeddingsForDocumentAsync(id, It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()),
            Times.Once);

        using var fresh = h.Fresh();
        var doc = await fresh.Documents.FindAsync(id);
        doc!.IndexingStatus.Should().Be("pending");
        doc.IndexingError.Should().BeNull();
        doc.LastIndexedAt.Should().BeNull();
        doc.ChunkCount.Should().Be(0);
        (await fresh.DocumentChunks.CountAsync()).Should().Be(0);
        h.Processor.ProcessedPaths.Should().Contain(path);
    }

    [Fact]
    public async Task ReindexDocumentAsync_KeepsTheNameAndSourceTheImportRecorded()
    {
        // An email is stored as a text file with a hashed name. Its subject and address exist
        // only on the document, so the file cannot give them back.
        var h = NewHarness();
        var path = h.WriteFile("3f9a.txt", "first version");
        var imported = await h.Service.ImportExternalContentAsync(
            path, "EmailMessage", "Quarterly numbers", sourceUrl: "https://mail.example.com/42");
        var originalHash = imported.ContentHash;
        File.WriteAllText(path, "second version, a little longer");

        await h.Service.ReindexDocumentAsync(imported.Id);

        using var fresh = h.Fresh();
        var doc = await fresh.Documents.SingleAsync();
        doc.ExtractedTitle.Should().Be("Quarterly numbers");
        doc.MetadataJson.Should().Contain("https://mail.example.com/42");
        doc.ContentHash.Should().NotBe(originalHash, "the hash describes the file, which changed");
        doc.FileSizeBytes.Should().Be(new FileInfo(path).Length);
    }

    [Fact]
    public async Task ReindexDocumentAsync_KeepsATitleTheUserSet()
    {
        var h = NewHarness();
        var imported = await h.Service.ImportFileAsync(h.WriteFile("titled.txt"));
        await h.Service.SetExtractedTitleAsync(imported.Id, "The title I chose");

        await h.Service.ReindexDocumentAsync(imported.Id);

        using var fresh = h.Fresh();
        (await fresh.Documents.SingleAsync()).ExtractedTitle.Should().Be("The title I chose");
    }

    [Fact]
    public async Task ReindexDocumentAsync_FillsATitleThatWasMissing()
    {
        var h = NewHarness();
        var path = h.WriteFile("untitled.txt");
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "untitled.txt", filePath: path, status: "failed");
            d.ExtractedTitle = null;
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        await h.Service.ReindexDocumentAsync(id);

        using var fresh = h.Fresh();
        (await fresh.Documents.SingleAsync()).ExtractedTitle.Should().Be("Stub Title");
    }

    [Theory]
    [InlineData("changed text", null)]
    [InlineData("the text", "A summary of the text.")]
    public async Task ReindexDocumentAsync_DropsTheSummaryOfATextThatChanged(string newText, string? expected)
    {
        var h = NewHarness();
        var path = h.WriteFile("summarized.txt", "the text");
        var imported = await h.Service.ImportFileAsync(path);
        imported.Summary = "A summary of the text.";
        await h.Db.SaveChangesAsync();
        File.WriteAllText(path, newText);

        await h.Service.ReindexDocumentAsync(imported.Id);

        using var fresh = h.Fresh();
        (await fresh.Documents.SingleAsync()).Summary.Should().Be(expected);
    }

    [Fact]
    public async Task ImportFileAsync_SameContentImportedWhileItsTextIsRead_IsADuplicate()
    {
        // The folder watcher and the user import at the same time, and reading the text of a
        // large file takes a while.
        DocHarness h = null!;
        var processor = new StubProcessor([".txt"], path =>
        {
            if (Path.GetFileName(path) == "slow.txt")
            {
                h.Service.ImportFileAsync(h.WriteFile("quick.txt")).GetAwaiter().GetResult();
            }

            return new ProcessedDocument { FilePath = path, ExtractedText = "text" };
        });
        h = NewHarness(processor);

        var act = () => h.Service.ImportFileAsync(h.WriteFile("slow.txt"));

        (await act.Should().ThrowAsync<DuplicateDocumentException>()).Which.ExistingFileName.Should().Be("quick.txt");
        using var fresh = h.Fresh();
        (await fresh.Documents.SingleAsync()).FileName.Should().Be("quick.txt");
    }

    [Fact]
    public async Task FileSavedWhileItsTextIsRead_IsRecordedWithTheSizeThatWasRead()
    {
        // With the size of the newer version on the document, the folder watcher would take the
        // file for unchanged and the newer text would never be indexed.
        var growWhileReading = false;
        var processor = new StubProcessor([".txt"], path =>
        {
            if (growWhileReading)
            {
                File.AppendAllText(path, " and more");
            }

            return new ProcessedDocument { FilePath = path, ExtractedText = "text" };
        });
        var h = NewHarness(processor);

        var path = h.WriteFile("growing.txt", "12345");
        growWhileReading = true;
        var imported = await h.Service.ImportFileAsync(path);
        imported.FileSizeBytes.Should().Be(5);

        var sizeBefore = new FileInfo(path).Length;
        await h.Service.ReindexDocumentAsync(imported.Id);

        using var fresh = h.Fresh();
        (await fresh.Documents.SingleAsync()).FileSizeBytes.Should().Be(sizeBefore);
    }

    [Fact]
    public async Task ReindexDocumentAsync_DropsTheTranscriptionErrorOfAnEarlierVersion()
    {
        // Left in place, the error would select the recording again after every model download.
        var h = NewHarness();
        var path = h.WriteFile("talk.txt");
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "talk.txt", filePath: path);
            d.MetadataJson = "{\"custom\":{" + AudioProcessor.LegacyTranscriptionErrorMarker + "\"ModelMissing\"}}";
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });

        await h.Service.ReindexDocumentAsync(id);

        using var fresh = h.Fresh();
        ((await fresh.Documents.SingleAsync()).MetadataJson ?? "").Should().NotContain(AudioProcessor.LegacyTranscriptionErrorMarker);
    }

    [Fact]
    public async Task ReindexDocumentAsync_Valid_QueuesTheDocumentForIndexing()
    {
        // Every caller reports a re-index as "queued"; the document must actually reach the
        // indexing pipeline instead of waiting in "pending" until the next startup.
        var h = NewHarness();
        var path = h.WriteFile("queued.txt", "content");
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "queued.txt", filePath: path);
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
        });
        var raised = new List<DocumentPendingIndexingEventArgs>();
        h.Service.DocumentPendingIndexing += (_, e) => raised.Add(e);

        await h.Service.ReindexDocumentAsync(id);

        raised.Should().ContainSingle();
        raised[0].DocumentId.Should().Be(id);
        raised[0].Extracted.Should().NotBeNull("the indexer reuses the extraction instead of running it again");
        h.KeywordSearch.Verify(k => k.RemoveDocumentFromFtsAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        h.SearchCache.Verify(c => c.InvalidateForDocument(id), Times.Once);
    }

    [Fact]
    public async Task ReindexDocumentAsync_ExtractionFails_KeepsTheExistingChunksAndMarksFailed()
    {
        // Chunks used to be removed before extraction ran, so a failing extraction left the
        // deletes pending in the shared change tracker for the next SaveChanges to flush.
        var h = NewHarness();
        var path = h.WriteFile("broken.txt", "content");
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "broken.txt", filePath: path, status: "completed");
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "kept", IsEmbedded = true, VectorRowId = 3 });
            ctx.SaveChanges();
        });
        h.Processor.ThrowOnProcess = new InvalidDataException("corrupt file");
        var raised = 0;
        h.Service.DocumentPendingIndexing += (_, _) => raised++;

        var act = () => h.Service.ReindexDocumentAsync(id);

        await act.Should().ThrowAsync<InvalidDataException>();

        // Nothing may be left pending in the shared context either.
        await h.Db.SaveChangesAsync();

        using var fresh = h.Fresh();
        var doc = await fresh.Documents.FindAsync(id);
        doc!.IndexingStatus.Should().Be("failed");
        doc.IndexingError.Should().Contain("corrupt file");
        (await fresh.DocumentChunks.CountAsync(c => c.DocumentId == id)).Should().Be(1);
        h.VectorStore.Verify(
            v => v.DeleteEmbeddingsForDocumentAsync(It.IsAny<long>(), It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        raised.Should().Be(0);
    }

    [Fact]
    public async Task ReindexDocumentAsync_VectorStoreThrows_StillReindexes()
    {
        var h = NewHarness();
        h.VectorStore
            .Setup(v => v.DeleteEmbeddingsForDocumentAsync(It.IsAny<long>(), It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("vec down"));
        var path = h.WriteFile("live2.txt", "content");
        long id = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "live2.txt", filePath: path);
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            id = d.Id;
            ctx.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = id, ChunkIndex = 0, Content = "old", IsEmbedded = true, VectorRowId = 9 });
            ctx.SaveChanges();
        });

        await h.Service.ReindexDocumentAsync(id);

        using var fresh = h.Fresh();
        (await fresh.Documents.FindAsync(id))!.IndexingStatus.Should().Be("pending");
    }

    // -- Statistics --

    [Fact]
    public async Task GetTotalDocumentCountAsync_ReturnsCount()
    {
        var h = NewHarness();
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "1.txt"));
            ctx.Documents.Add(NewDoc(fileName: "2.txt"));
            ctx.SaveChanges();
        });

        (await h.Service.GetTotalDocumentCountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task GetTotalStorageBytesAsync_SumsSizes()
    {
        var h = NewHarness();
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "1.txt", size: 100));
            ctx.Documents.Add(NewDoc(fileName: "2.txt", size: 250));
            ctx.SaveChanges();
        });

        (await h.Service.GetTotalStorageBytesAsync()).Should().Be(350);
    }

    [Fact]
    public async Task GetTotalStorageBytesAsync_Empty_ReturnsZero()
    {
        var h = NewHarness();
        (await h.Service.GetTotalStorageBytesAsync()).Should().Be(0);
    }

    [Fact]
    public async Task GetFileTypeDistributionAsync_GroupsByType()
    {
        var h = NewHarness();
        h.Seed(ctx =>
        {
            ctx.Documents.Add(NewDoc(fileName: "a.pdf", fileType: "pdf"));
            ctx.Documents.Add(NewDoc(fileName: "b.pdf", fileType: "pdf"));
            ctx.Documents.Add(NewDoc(fileName: "c.txt", fileType: "txt"));
            ctx.SaveChanges();
        });

        var dist = await h.Service.GetFileTypeDistributionAsync();

        dist["pdf"].Should().Be(2);
        dist["txt"].Should().Be(1);
    }

    // -- CanProcess / GetSupportedExtensions --

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CanProcess_Blank_ReturnsFalse(string? filePath)
    {
        var h = NewHarness();
        h.Service.CanProcess(filePath!).Should().BeFalse();
    }

    [Fact]
    public void CanProcess_Supported_ReturnsTrue()
    {
        var h = NewHarness(new StubProcessor(new[] { ".txt" }));
        h.Service.CanProcess("file.txt").Should().BeTrue();
    }

    [Fact]
    public void CanProcess_Unsupported_ReturnsFalse()
    {
        var h = NewHarness(new StubProcessor(new[] { ".txt" }));
        h.Service.CanProcess("file.zzz").Should().BeFalse();
    }

    [Fact]
    public void GetSupportedExtensions_UnionsAcrossProcessors()
    {
        var p1 = new StubProcessor(new[] { ".txt" });
        var p2 = new StubProcessor(new[] { ".md", ".pdf" });
        var h = NewHarness(processors: new IDocumentProcessor[] { p1, p2 });

        var exts = h.Service.GetSupportedExtensions();

        exts.Should().Contain(new[] { ".txt", ".md", ".pdf" });
        // Lazy union is memoized - second call returns the same instance.
        h.Service.GetSupportedExtensions().Should().BeSameAs(exts);
    }

    // -- CheckForDuplicateAsync --

    [Fact]
    public async Task CheckForDuplicateAsync_FileMissing_NotDuplicate()
    {
        var h = NewHarness();
        var result = await h.Service.CheckForDuplicateAsync(Path.Combine(h.TempDir, "absent.txt"));
        result.IsDuplicate.Should().BeFalse();
    }

    [Fact]
    public async Task CheckForDuplicateAsync_ExactMatch_ReturnsExactResult()
    {
        var h = NewHarness();
        var path = h.WriteFile("candidate.txt", "duplicate me");
        var hash = await HashHelper.ComputeFileHashAsync(path);
        long existingId = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "original.txt", hash: hash);
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            existingId = d.Id;
        });

        var result = await h.Service.CheckForDuplicateAsync(path);

        result.IsDuplicate.Should().BeTrue();
        result.IsExactMatch.Should().BeTrue();
        result.ExistingDocumentId.Should().Be(existingId);
        result.ExistingFileName.Should().Be("original.txt");
        result.MatchScore.Should().Be(1.0f);
    }

    [Fact]
    public async Task CheckForDuplicateAsync_NoMatch_NotDuplicate()
    {
        var h = NewHarness();
        var path = h.WriteFile("unique.txt", "one of a kind");

        var result = await h.Service.CheckForDuplicateAsync(path);

        result.IsDuplicate.Should().BeFalse();
    }

    [Fact]
    public async Task CheckForDuplicateAsync_QueryThrows_SwallowedAsNotDuplicate()
    {
        var h = NewHarness();
        var path = h.WriteFile("candidate.txt", "content");
        // Dispose the service's context so the EF query inside the try/catch throws.
        h.Db.Dispose();

        var result = await h.Service.CheckForDuplicateAsync(path);

        result.IsDuplicate.Should().BeFalse();
    }

    // -- Bulk operations --

    [Fact]
    public async Task BulkDeleteAsync_NullOrEmpty_NoOp()
    {
        var h = NewHarness();
        await h.Service.BulkDeleteAsync(null!);
        await h.Service.BulkDeleteAsync(Array.Empty<long>());
        // No exception == pass.
    }

    [Fact]
    public async Task BulkDeleteAsync_DeletesEach()
    {
        var h = NewHarness();
        var ids = new List<long>();
        h.Seed(ctx =>
        {
            for (int i = 0; i < 3; i++)
            {
                var d = NewDoc(fileName: $"d{i}.txt");
                ctx.Documents.Add(d);
                ctx.SaveChanges();
                ids.Add(d.Id);
            }
        });

        (await h.Service.BulkDeleteAsync(ids)).Should().BeEmpty();

        using var fresh = h.Fresh();
        (await fresh.Documents.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BulkDeleteAsync_CancelledToken_Throws()
    {
        var h = NewHarness();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => h.Service.BulkDeleteAsync(new long[] { 1 }, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task BulkReindexAsync_NullOrEmpty_NoOp()
    {
        var h = NewHarness();
        await h.Service.BulkReindexAsync(null!);
        await h.Service.BulkReindexAsync(Array.Empty<long>());
    }

    [Fact]
    public async Task BulkReindexAsync_FailuresAreIsolated()
    {
        var h = NewHarness();
        var path = h.WriteFile("good.txt", "indexable");
        long goodId = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc(fileName: "good.txt", filePath: path);
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            goodId = d.Id;
        });

        // 999 does not exist -> ReindexDocumentAsync throws, caught by the bulk loop;
        // goodId still gets reset to pending.
        (await h.Service.BulkReindexAsync(new[] { 999L, goodId })).Should().Equal(999L);

        using var fresh = h.Fresh();
        (await fresh.Documents.FindAsync(goodId))!.IndexingStatus.Should().Be("pending");
    }

    [Fact]
    public async Task BulkReindexAsync_CancelledToken_Throws()
    {
        var h = NewHarness();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => h.Service.BulkReindexAsync(new long[] { 1 }, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task BulkAssignToCollectionAsync_NullOrEmpty_NoOp()
    {
        var h = NewHarness();
        await h.Service.BulkAssignToCollectionAsync(null!, 1);
        await h.Service.BulkAssignToCollectionAsync(Array.Empty<long>(), 1);
    }

    [Fact]
    public async Task BulkAssignToCollectionAsync_MissingCollection_Aborts()
    {
        var h = NewHarness();
        long docId = 0;
        h.Seed(ctx =>
        {
            var d = NewDoc();
            ctx.Documents.Add(d);
            ctx.SaveChanges();
            docId = d.Id;
        });

        await h.Service.BulkAssignToCollectionAsync(new[] { docId }, collectionId: 12345);

        using var fresh = h.Fresh();
        (await fresh.DocumentCollections.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BulkAssignToCollectionAsync_AssignsSkippingExistingAndMissing()
    {
        var h = NewHarness();
        long collId = 0;
        long alreadyId = 0;
        long freshId = 0;
        h.Seed(ctx =>
        {
            var c = new CollectionEntity { Name = "Target", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Collections.Add(c);
            var already = NewDoc(fileName: "already.txt");
            var notYet = NewDoc(fileName: "fresh.txt");
            ctx.Documents.AddRange(already, notYet);
            ctx.SaveChanges();
            collId = c.Id;
            alreadyId = already.Id;
            freshId = notYet.Id;
            // Pre-existing association for "already".
            ctx.DocumentCollections.Add(new DocumentCollectionEntity { DocumentId = already.Id, CollectionId = c.Id, AddedAt = DateTime.UtcNow });
            ctx.SaveChanges();
        });

        // Mix: already-assigned (skip), fresh (assign), non-existent doc 88888 (skip).
        await h.Service.BulkAssignToCollectionAsync(new[] { alreadyId, freshId, 88888L }, collId);

        using var fresh = h.Fresh();
        (await fresh.DocumentCollections.CountAsync()).Should().Be(2); // already + fresh, no duplicate
        (await fresh.DocumentCollections.FindAsync(freshId, collId)).Should().NotBeNull();
    }

    [Fact]
    public async Task BulkAssignToCollectionAsync_CancelledToken_Throws()
    {
        var h = NewHarness();
        long collId = 0;
        h.Seed(ctx =>
        {
            var c = new CollectionEntity { Name = "C", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            ctx.Collections.Add(c);
            ctx.SaveChanges();
            collId = c.Id;
        });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => h.Service.BulkAssignToCollectionAsync(new long[] { 1 }, collId, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // Audio waiting for the speech-to-text model

    [Fact]
    public async Task ImportFileAsync_AudioWithoutTheSpeechModel_IsRecordedFailedWithTheInstallReason()
    {
        // The audio processor used to hand back "[Audio transcript unavailable ...]" as the
        // transcript, which was then chunked, embedded and keyword-indexed like real content.
        var transcription = new Mock<AgentX.Core.Services.Audio.ITranscriptionService>();
        transcription
            .Setup(t => t.TranscribeFileAsync(
                It.IsAny<string>(),
                It.IsAny<AgentX.Core.Services.Audio.Models.TranscriptionOptions?>(),
                It.IsAny<IProgress<AgentX.Core.Services.Audio.Models.TranscriptionProgress>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AgentX.Core.Services.Audio.TranscriptionModelMissingException("base", "/models/ggml-base.bin"));
        var h = NewHarness(processors: new IDocumentProcessor[]
        {
            new AgentX.Core.Documents.Processors.AudioProcessor(transcription.Object),
        });
        var raised = 0;
        h.Service.DocumentPendingIndexing += (_, _) => raised++;

        var entity = await h.Service.ImportFileAsync(h.WriteFile("interview.mp3", "not really audio"));

        entity.IndexingStatus.Should().Be("failed");
        entity.IndexingError.Should().Be(AgentX.Core.Documents.Processors.AudioProcessor.SpeechModelMissingError);
        entity.WordCount.Should().Be(0);
        entity.MetadataJson.Should().BeNull();
        raised.Should().Be(0, "nothing is handed to indexing, so no placeholder reaches the index");
    }

    [Fact]
    public async Task RequeueAudioAwaitingSpeechModel_QueuesOnlyAudioThatWaitedForTheModel()
    {
        var h = NewHarness();
        var missing = AgentX.Core.Documents.Processors.AudioProcessor.SpeechModelMissingError;
        const string legacyPlaceholderMetadata =
            "{\"custom\":{\"audioFormat\":\"m4a\",\"error\":\"Whisper model 'base' is not available\",\"errorType\":\"ModelNotDownloaded\"}}";
        const string legacyFaultMetadata =
            "{\"custom\":{\"error\":\"Failed to load Whisper model\",\"errorType\":\"InvalidOperationException\"}}";
        const string transcriptMetadata =
            "{\"custom\":{\"audioFormat\":\"mp3\",\"modelUsed\":\"base\",\"segmentCount\":\"12\"}}";

        var ids = new Dictionary<string, long>();
        h.Seed(ctx =>
        {
            void Add(string name, string type, string status, string? error = null, string? metadata = null)
            {
                var doc = NewDoc(fileName: name, fileType: type, status: status);
                doc.IndexingError = error;
                doc.MetadataJson = metadata;
                ctx.Documents.Add(doc);
                ctx.SaveChanges();
                ids[name] = doc.Id;
            }

            // Queued: failed for want of the model, and placeholders left by earlier versions.
            Add("waiting.mp3", "mp3", "failed", missing);
            Add("legacy-placeholder.m4a", "m4a", "completed", metadata: legacyPlaceholderMetadata);
            Add("legacy-fault.flac", "flac", "completed", metadata: legacyFaultMetadata);

            // Left alone: another reason, another type, a real transcript, already in the pipeline.
            Add("undecodable.wav", "wav", "failed", "The audio in 'undecodable.wav' could not be decoded.");
            Add("report.pdf", "pdf", "failed", missing);
            Add("transcribed.mp3", "mp3", "completed", metadata: transcriptMetadata);
            Add("queued.ogg", "ogg", "pending", metadata: legacyPlaceholderMetadata);
        });
        var raised = new List<DocumentPendingIndexingEventArgs>();
        h.Service.DocumentPendingIndexing += (_, e) => raised.Add(e);

        var queued = await h.Service.RequeueAudioAwaitingSpeechModelAsync();

        queued.Should().Be(3);
        raised.Select(e => e.DocumentId).Should().BeEquivalentTo(
            new[] { ids["waiting.mp3"], ids["legacy-placeholder.m4a"], ids["legacy-fault.flac"] });
        raised.Should().OnlyContain(e => e.Extracted == null, "the pipeline extracts the file itself");

        using var fresh = h.Fresh();
        var docs = await fresh.Documents.AsNoTracking().ToDictionaryAsync(d => d.FileName);
        foreach (var name in new[] { "waiting.mp3", "legacy-placeholder.m4a", "legacy-fault.flac" })
        {
            docs[name].IndexingStatus.Should().Be("pending", name);
            docs[name].IndexingError.Should().BeNull(name);
        }

        docs["legacy-placeholder.m4a"].MetadataJson.Should().BeNull("the placeholder's error record is dropped");
        docs["undecodable.wav"].IndexingStatus.Should().Be("failed");
        docs["report.pdf"].IndexingStatus.Should().Be("failed");
        docs["transcribed.mp3"].IndexingStatus.Should().Be("completed");
        docs["transcribed.mp3"].MetadataJson.Should().Be(transcriptMetadata);
        docs["queued.ogg"].IndexingStatus.Should().Be("pending");
        docs["queued.ogg"].MetadataJson.Should().Be(legacyPlaceholderMetadata);

        (await h.Service.RequeueAudioAwaitingSpeechModelAsync()).Should().Be(0, "nothing is waiting any more");
    }

    [Fact]
    public async Task SetExtractedTitle_StoresTheTrimmedTitleAndReportsAMissingDocument()
    {
        var h = NewHarness();
        h.Seed(ctx => ctx.Documents.Add(NewDoc(fileName: "minutes.md", fileType: "md")));
        await using var read = h.Fresh();
        var id = read.Documents.Single().Id;

        (await h.Service.SetExtractedTitleAsync(id, "  Board Budget Meeting ")).Should().BeTrue();
        (await h.Service.SetExtractedTitleAsync(id + 1, "Nobody")).Should().BeFalse();

        await using var after = h.Fresh();
        var stored = after.Documents.Single();
        stored.ExtractedTitle.Should().Be("Board Budget Meeting");
        stored.FileName.Should().Be("minutes.md");
    }

    [Fact]
    public async Task RequeueAudioAwaitingSpeechModel_WithNothingWaiting_ReturnsZeroAndRaisesNothing()
    {
        var h = NewHarness();
        h.Seed(ctx => ctx.Documents.Add(NewDoc(fileName: "talk.mp3", fileType: "mp3", status: "completed")));
        var raised = 0;
        h.Service.DocumentPendingIndexing += (_, _) => raised++;

        (await h.Service.RequeueAudioAwaitingSpeechModelAsync()).Should().Be(0);

        raised.Should().Be(0);
    }
}

/// <summary>
/// Synchronous <see cref="IProgress{T}"/> that invokes its callback inline on the reporting thread,
/// so assertions on reported values are deterministic (unlike <see cref="System.Progress{T}"/>, which
/// posts callbacks to the captured synchronization context / thread pool).
/// </summary>
internal sealed class SyncProgress<T> : IProgress<T>
{
    private readonly Action<T> _onReport;
    public SyncProgress(Action<T> onReport) => _onReport = onReport;
    public void Report(T value) => _onReport(value);
}
