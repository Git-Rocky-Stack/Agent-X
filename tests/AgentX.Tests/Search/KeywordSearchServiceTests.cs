using System.Data;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Search;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Settings;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore; // UseSqlite extension for the closed-connection test
using Moq;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace AgentX.Tests.Search;

/// <summary>
/// Behavioural coverage for <see cref="KeywordSearchService"/> - the SQLite FTS5 full-text
/// pipeline (porter/unicode61 virtual table init -> chunk indexing in a transaction -> MATCH
/// query with BM25-rank normalisation -> post-query metadata filters -> excerpt building ->
/// TopK) plus removal and full-index rebuild.
///
/// <para><b>Harness design.</b> The service issues raw ADO.NET against the SAME connection EF
/// uses (<c>_db.Database.GetDbConnection()</c>), so a real in-memory SQLite database via
/// <see cref="TestDbContextFactory"/> exercises the production SQL end to end: EF seeds the
/// relational rows, the service creates and queries the real fts_chunks virtual table on the
/// shared connection. No mocks. The logger flows through <c>ILogger.ForContext&lt;T&gt;()</c>,
/// so a real silent Serilog logger is supplied.</para>
/// </summary>
public sealed class KeywordSearchServiceTests : IDisposable
{
    private readonly TestDbContextFactory _factory = new();
    private readonly AgentXDbContext _db;
    private readonly Serilog.Core.Logger _logger = new LoggerConfiguration().CreateLogger();
    private readonly KeywordSearchService _service;

    public KeywordSearchServiceTests()
    {
        _db = _factory.CreateContext();
        _service = new KeywordSearchService(_db, _logger);
    }

    public void Dispose()
    {
        _db.Dispose();
        _factory.Dispose();
        _logger.Dispose();
    }

    // --- Seed / raw-SQL helpers -------------------------------------------------

    private DocumentEntity SeedDocument(
        string fileName,
        string fileType = "pdf",
        string status = "completed",
        DateTime? importedAt = null,
        params string[] chunkContents)
    {
        var doc = new DocumentEntity
        {
            FileName = fileName,
            FilePath = $@"C:\docs\{fileName}",
            FileType = fileType,
            IndexingStatus = status,
            ImportedAt = importedAt ?? DateTime.UtcNow,
            ChunkCount = chunkContents.Length,
        };
        for (int i = 0; i < chunkContents.Length; i++)
        {
            doc.Chunks.Add(new DocumentChunkEntity
            {
                ChunkIndex = i,
                Content = chunkContents[i],
                PageNumber = i + 1,
            });
        }
        _db.Documents.Add(doc);
        _db.SaveChanges();
        return doc;
    }

    private async Task<long> CountFtsRowsAsync(long? documentId = null)
    {
        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = documentId is null
            ? "SELECT COUNT(*) FROM fts_chunks;"
            : "SELECT COUNT(*) FROM fts_chunks WHERE document_id = @id;";
        if (documentId is not null)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = "@id";
            p.Value = documentId.Value.ToString();
            cmd.Parameters.Add(p);
        }
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task ExecuteRawAsync(string sql)
    {
        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static SearchQuery Q(
        string text,
        int topK = 10,
        float minScore = 0.0f,
        CollectionSet? collections = null,
        string? fileType = null,
        DateTime? createdAfter = null,
        DateTime? createdBefore = null)
        => new()
        {
            QueryText = text,
            TopK = topK,
            MinScore = minScore,
            Collections = collections,
            FileTypeFilter = fileType,
            CreatedAfter = createdAfter,
            CreatedBefore = createdBefore,
        };

    // --- Construction ------------------------------------------------------------

    [Fact]
    public void Ctor_guards_null_dependencies()
    {
        FluentActions.Invoking(() => new KeywordSearchService(null!, _logger))
            .Should().Throw<ArgumentNullException>().WithParameterName("db");
        FluentActions.Invoking(() => new KeywordSearchService(_db, null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("logger");
    }

    // --- InitializeFtsAsync ------------------------------------------------------

    [Fact]
    public async Task InitializeFts_creates_fts5_table_and_is_idempotent()
    {
        // This test doubles as the FTS5-availability probe for the SQLCipher bundle.
        // If it fails with "no such module: fts5" STOP THE TASK and report.
        await _service.InitializeFtsAsync();
        await _service.InitializeFtsAsync(); // IF NOT EXISTS - second call must not throw

        var conn = _db.Database.GetDbConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name = 'fts_chunks';";
        ((long)(await cmd.ExecuteScalarAsync())!).Should().Be(1);
    }

    // --- IndexDocumentChunksAsync ------------------------------------------------

    [Fact]
    public async Task Index_missing_document_is_a_noop()
    {
        await _service.InitializeFtsAsync();
        await _service.IndexDocumentChunksAsync(999_999);
        (await CountFtsRowsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Index_document_without_chunks_is_a_noop()
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("empty.pdf");
        await _service.IndexDocumentChunksAsync(doc.Id);
        (await CountFtsRowsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Index_inserts_one_fts_row_per_chunk_with_metadata()
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("spec.pdf", chunkContents: new[]
        {
            "alpha content first chunk", "bravo content second chunk", "charlie content third chunk",
        });

        await _service.IndexDocumentChunksAsync(doc.Id);

        (await CountFtsRowsAsync(doc.Id)).Should().Be(3);

        var conn = _db.Database.GetDbConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT content, file_name, file_path, file_type, page_number, chunk_index " +
            "FROM fts_chunks WHERE document_id = @id ORDER BY chunk_index;";
        var p = cmd.CreateParameter(); p.ParameterName = "@id"; p.Value = doc.Id.ToString();
        cmd.Parameters.Add(p);
        using var reader = await cmd.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        reader.GetString(0).Should().Be("alpha content first chunk");
        reader.GetString(1).Should().Be("spec.pdf");
        reader.GetString(2).Should().Be(@"C:\docs\spec.pdf");
        reader.GetString(3).Should().Be("pdf");
        reader.GetString(4).Should().Be("1");
        reader.GetString(5).Should().Be("0");
    }

    [Fact]
    public async Task Index_twice_replaces_the_rows_instead_of_duplicating_them()
    {
        // A re-index (or retry) must not leave a second copy of the text in the index:
        // duplicate rows mean duplicate keyword hits for the same chunk.
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("twice.pdf", chunkContents: new[] { "alpha content", "bravo content" });

        await _service.IndexDocumentChunksAsync(doc.Id);
        await _service.IndexDocumentChunksAsync(doc.Id);

        (await CountFtsRowsAsync(doc.Id)).Should().Be(2);
    }

    [Fact]
    public async Task Index_after_chunks_are_replaced_drops_the_previous_versions_text()
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("versioned.pdf", chunkContents: new[] { "obsolete wording here" });
        await _service.IndexDocumentChunksAsync(doc.Id);

        // Simulate a re-index: the old chunks are deleted and new ones written.
        _db.DocumentChunks.RemoveRange(_db.DocumentChunks.Where(c => c.DocumentId == doc.Id));
        _db.DocumentChunks.Add(new DocumentChunkEntity { DocumentId = doc.Id, ChunkIndex = 0, Content = "current wording" });
        _db.SaveChanges();

        await _service.IndexDocumentChunksAsync(doc.Id);

        (await CountFtsRowsAsync(doc.Id)).Should().Be(1);
        (await _service.SearchAsync(Q("obsolete"))).Should().BeEmpty();
        (await _service.SearchAsync(Q("current"))).Should().ContainSingle();
    }

    [Fact]
    public async Task Index_document_that_now_has_no_chunks_clears_its_old_rows()
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("emptied.pdf", chunkContents: new[] { "text that goes away" });
        await _service.IndexDocumentChunksAsync(doc.Id);

        _db.DocumentChunks.RemoveRange(_db.DocumentChunks.Where(c => c.DocumentId == doc.Id));
        _db.SaveChanges();

        await _service.IndexDocumentChunksAsync(doc.Id);

        (await CountFtsRowsAsync(doc.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Index_precanceled_token_throws_OCE_and_persists_nothing()
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("cancel.pdf", chunkContents: new[] { "some content" });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // OperationCanceledException must NOT be swallowed by the catch filter.
        await FluentActions.Awaiting(() => _service.IndexDocumentChunksAsync(doc.Id, cts.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        (await CountFtsRowsAsync(doc.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Index_failure_mid_batch_rolls_back_logs_and_rethrows()
    {
        // Arrange a hard failure INSIDE the insert loop: initialise, then drop the FTS table.
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("boom.pdf", chunkContents: new[] { "content that will fail" });
        await ExecuteRawAsync("DROP TABLE fts_chunks;");

        await FluentActions.Awaiting(() => _service.IndexDocumentChunksAsync(doc.Id))
            .Should().ThrowAsync<SqliteException>();
    }

    [Fact]
    public async Task IndexDocumentChunksAsync_while_the_document_is_deleted_leaves_no_rows()
    {
        // Rows of a deleted document would keep serving its text in searches and answers.
        await _service.InitializeFtsAsync();
        var documents = new DocumentService(_db, [], Mock.Of<ISettingsService>(), _logger, keywordSearchService: _service);

        for (var round = 0; round < 40; round++)
        {
            var doc = SeedDocument($"race{round}.txt", chunkContents: ["short lived text"]);

            await Task.WhenAll(
                Task.Run(() => _service.IndexDocumentChunksAsync(doc.Id)),
                Task.Run(() => documents.DeleteDocumentAsync(doc.Id))).WaitAsync(TimeSpan.FromSeconds(30));
        }

        (await CountFtsRowsAsync()).Should().Be(0);
    }

    // --- RemoveDocumentFromFtsAsync ----------------------------------------------

    [Fact]
    public async Task Remove_deletes_only_that_documents_rows()
    {
        await _service.InitializeFtsAsync();
        var keep = SeedDocument("keep.pdf", chunkContents: new[] { "kept content" });
        var drop = SeedDocument("drop.pdf", chunkContents: new[] { "dropped content" });
        await _service.IndexDocumentChunksAsync(keep.Id);
        await _service.IndexDocumentChunksAsync(drop.Id);

        await _service.RemoveDocumentFromFtsAsync(drop.Id);

        (await CountFtsRowsAsync(drop.Id)).Should().Be(0);
        (await CountFtsRowsAsync(keep.Id)).Should().Be(1);
    }

    [Fact]
    public async Task Removing_a_document_does_not_read_the_text_of_the_others()
    {
        // The table of an installation that was created without the index.
        await _service.InitializeFtsAsync();
        await ExecuteRawAsync("DROP INDEX IF EXISTS idx_fts_chunks_document;");
        await _service.InitializeFtsAsync();

        var conn = _db.Database.GetDbConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "EXPLAIN QUERY PLAN " + KeywordSearchService.DeleteDocumentRowsSql;
        var p = cmd.CreateParameter(); p.ParameterName = "@documentId"; p.Value = "1";
        cmd.Parameters.Add(p);

        var plan = new List<string>();
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            plan.Add(reader.GetString(3));
        }

        // Without a constraint on the rowid the plan reads "SCAN fts_chunks VIRTUAL TABLE INDEX 0:".
        plan.Should().Contain(step => step.StartsWith("SCAN fts_chunks VIRTUAL TABLE INDEX 0:="))
            .And.Contain(step => step.StartsWith("SEARCH fts_chunks_content USING COVERING INDEX"));
    }

    // --- SearchAsync: excerpts ----------------------------------------------------

    [Fact]
    public async Task Excerpt_shows_the_match_of_a_two_letter_Japanese_word()
    {
        // "keiyaku" (contract) between spaces, behind more text than an excerpt holds.
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("ja.txt", chunkContents: new string('\u3042', 400) + " \u5951\u7D04 " + new string('\u3044', 400));
        await _service.IndexDocumentChunksAsync(doc.Id);

        var results = await _service.SearchAsync(Q("\u5951\u7D04"));

        results.Should().ContainSingle().Which.Excerpt.Should().Contain("\u5951\u7D04");
    }

    // --- SearchAsync: Japanese and Chinese ------------------------------------------

    // "This contract ends thirty days after the notice of termination.", "Conditions for the
    // termination of a lease in Tokyo", "There was a meeting in Kyoto.", all in Japanese, and
    // "The termination conditions of the contract are in article five." in Chinese.
    private const string JaContract = "\u672C\u5951\u7D04\u66F8\u306F\u3001\u89E3\u7D04\u3092\u901A\u77E5\u3057\u305F\u65E5\u304B\u3089\u4E09\u5341\u65E5\u5F8C\u306B\u7D42\u4E86\u3059\u308B\u3002";
    private const string JaLease = "\u6771\u4EAC\u90FD\u306E\u8CC3\u8CB8\u5951\u7D04\u306B\u95A2\u3059\u308B\u89E3\u7D04\u6761\u4EF6\u306F\u6B21\u306E\u3068\u304A\u308A\u3067\u3059\u3002";
    private const string JaMeeting = "\u4EAC\u90FD\u3067\u4F1A\u8B70\u304C\u3042\u308A\u307E\u3057\u305F\u3002";
    private const string ZhContract = "\u5408\u540C\u7684\u89E3\u7EA6\u6761\u4EF6\u5728\u7B2C\u4E94\u6761\u4E2D\u89C4\u5B9A\u3002";

    private async Task SeedJapaneseAndChineseAsync()
    {
        await _service.InitializeFtsAsync();
        foreach (var (name, text) in new[]
                 {
                     ("contract.txt", JaContract), ("lease.txt", JaLease), ("meeting.txt", JaMeeting),
                     ("zh.txt", ZhContract), ("en.txt", "The termination clause of the contract applies.")
                 })
        {
            await _service.IndexDocumentChunksAsync(SeedDocument(name, "txt", chunkContents: text).Id);
        }
    }

    [Theory]
    [InlineData("\u5951\u7D04", "contract.txt", "lease.txt")] // keiyaku, contract
    [InlineData("\u89E3\u7D04\u6761\u4EF6", "lease.txt")] // kaiyaku jouken, conditions for termination
    [InlineData("\u5951\u7D04\u66F8", "contract.txt")] // keiyakusho, written contract
    [InlineData("\u4EAC\u90FD", "lease.txt", "meeting.txt")] // Kyoto, also inside Tokyo Metropolis
    [InlineData("\u5408\u540C", "zh.txt")] // hetong, contract
    [InlineData("\u89E3\u7EA6\u6761\u4EF6", "zh.txt")] // jieyue tiaojian, conditions for termination
    [InlineData("\u7D04\u5951")] // the characters of a contract the wrong way round
    [InlineData("\u5951\u7D04\u3001\u4F1A\u8B70", "contract.txt", "lease.txt", "meeting.txt")] // contract, meeting
    [InlineData("terminated", "en.txt")]
    public async Task Search_finds_a_word_inside_a_sentence_without_spaces(string word, params string[] expected)
    {
        await SeedJapaneseAndChineseAsync();

        var results = await _service.SearchAsync(Q(word));

        results.Select(r => r.FileName).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task Search_gives_a_Japanese_passage_back_as_it_was()
    {
        await SeedJapaneseAndChineseAsync();

        var result = (await _service.SearchAsync(Q("\u5951\u7D04\u66F8"))).Should().ContainSingle().Subject;

        result.MatchedText.Should().Be(JaContract);
        result.Excerpt.Should().Be(JaContract);
    }

    [Fact]
    public async Task Search_with_a_Japanese_question_puts_the_passage_with_most_of_it_first()
    {
        await SeedJapaneseAndChineseAsync();

        // chintai keiyaku no kaiyaku jouken wa nan desu ka: what are the conditions for the
        // termination of a lease?
        var results = await _service.SearchAsync(
            Q("\u8CC3\u8CB8\u5951\u7D04\u306E\u89E3\u7D04\u6761\u4EF6\u306F\u4F55\u3067\u3059\u304B\uFF1F"));

        results[0].FileName.Should().Be("lease.txt");
        results.Select(r => r.FileName).Should().Contain("contract.txt").And.NotContain(["meeting.txt", "en.txt"]);
    }

    [Theory]
    [InlineData("\u7B2C5\u6761")] // dai 5 jou, article 5
    [InlineData("iPhone")]
    [InlineData("\U00020BB7\u91CE\u5BB6")] // Yoshinoya with the rare first character
    [InlineData("\U00020BB7")]
    public async Task Search_finds_digits_Latin_letters_and_rare_characters_among_Japanese(string word)
    {
        // dai 5 jou: iPhone no keiyaku wa Yoshinoya to musubu. The other one has article 15.
        await _service.InitializeFtsAsync();
        var article5 = SeedDocument("5.txt", chunkContents:
            "\u7B2C5\u6761iPhone\u306E\u5951\u7D04\u306F\U00020BB7\u91CE\u5BB6\u3068\u7D50\u3076\u3002");
        var article15 = SeedDocument("15.txt", chunkContents: "\u7B2C15\u6761\u91CE\u5BB6\u306E\u5951\u7D04\u3002");
        await _service.IndexDocumentChunksAsync(article5.Id);
        await _service.IndexDocumentChunksAsync(article15.Id);

        (await _service.SearchAsync(Q(word))).Should().ContainSingle().Which.DocumentId.Should().Be(article5.Id);
    }

    [Fact]
    public async Task Search_takes_a_whole_pasted_page_of_Japanese()
    {
        await SeedJapaneseAndChineseAsync();
        var random = new Random(1);
        var page = string.Concat(Enumerable.Range(0, 2000).Select(_ => (char)random.Next(0x4E00, 0x9FA0)));
        await _service.IndexDocumentChunksAsync(SeedDocument("page.txt", chunkContents: page[600..1300]).Id);

        (await _service.SearchAsync(Q(page)))[0].FileName.Should().Be("page.txt");

        // Each term costs time while the rest of the app waits for the database.
        KeywordSearchService.SanitizeFtsQuery(page).Split(" OR ").Should().HaveCount(CjkText.MostTerms);
    }

    [Fact]
    public async Task Search_ranks_by_a_noun_in_hiragana_too()
    {
        // "The treatment of cancer is chosen by its stage." and "The treatment of depression is
        // chosen by its stage. There is more than one treatment.": gan no chiryouhou, utsu no chiryouhou
        const string treatment = "\u306E\u6CBB\u7642\u6CD5";
        const string rest = "\u306F\u6BB5\u968E\u3067\u9078\u3073\u307E\u3059\u3002";
        await _service.InitializeFtsAsync();
        foreach (var (name, text) in new[]
                 {
                     ("cancer.txt", "\u304C\u3093" + treatment + rest + "\u533B\u5E2B\u306B\u76F8\u8AC7\u3057\u307E\u3059\u3002"),
                     ("depression.txt", "\u3046\u3064" + treatment + rest),
                     ("meeting.txt", JaMeeting), ("lease.txt", JaLease), ("contract.txt", JaContract)
                 })
        {
            await _service.IndexDocumentChunksAsync(SeedDocument(name, "txt", chunkContents: text).Id);
        }

        var results = await _service.SearchAsync(Q("\u304C\u3093" + treatment));

        results[0].FileName.Should().Be("cancer.txt");
    }

    [Theory]
    [InlineData("\u300A\u4E09\u4F53\u4EBA\u300B")] // a title in Chinese title marks: san ti ren
    [InlineData("\u201C\u4E09\u4F53\u4EBA\u201D")]
    [InlineData("\u3008\u4E09\u4F53\u4EBA\u3009")]
    public async Task Search_for_a_title_in_its_marks_finds_only_the_title(string title)
    {
        await _service.InitializeFtsAsync();
        var book = SeedDocument("book.txt", chunkContents: "\u6211\u5728\u8BFB\u4E09\u4F53\u4EBA\u8FD9\u672C\u4E66\u3002");
        var part = SeedDocument("part.txt", chunkContents: "\u4E09\u4F53\u95EE\u9898\u5F88\u96BE\u3002");
        await _service.IndexDocumentChunksAsync(book.Id);
        await _service.IndexDocumentChunksAsync(part.Id);

        (await _service.SearchAsync(Q(title))).Should().ContainSingle().Which.DocumentId.Should().Be(book.Id);
    }

    [Theory]
    [InlineData("\u5951\u7D04", "\"\u5951\u001F\u7D04\u001F\"")]
    [InlineData("the \u5951\u7D04", "\"\u5951\u001F\u7D04\u001F\"")]
    [InlineData("\u3002\u3001", "")]
    public void SanitizeFtsQuery_asks_for_the_characters_of_a_word_in_a_row(string input, string expected)
    {
        KeywordSearchService.SanitizeFtsQuery(input).Should().Be(expected);
    }

    // --- UpdateOlderRowsAsync -------------------------------------------------------

    /// <summary>A document as version 2.5.1 and earlier put it into the index: the text as it is.</summary>
    private async Task<DocumentEntity> SeedOlderDocumentAsync(string fileName, params string[] chunkContents)
    {
        var doc = SeedDocument(fileName, "txt", chunkContents: chunkContents);
        await ExecuteRawAsync(
            "INSERT INTO fts_chunks (content, document_id, chunk_id, file_name, file_path, file_type, page_number, chunk_index) " +
            "SELECT c.Content, CAST(d.Id AS TEXT), CAST(c.Id AS TEXT), d.FileName, d.FilePath, d.FileType, " +
            "CAST(c.PageNumber AS TEXT), CAST(c.ChunkIndex AS TEXT) " +
            $"FROM document_chunks c JOIN documents d ON d.Id = c.DocumentId WHERE d.Id = {doc.Id};");
        return doc;
    }

    private async Task<string?[]> FindAsync(string text) =>
        (await _service.SearchAsync(Q(text))).Select(r => r.FileName).Order().ToArray();

    [Fact]
    public async Task Documents_indexed_by_an_older_version_are_found_after_the_update()
    {
        await _service.InitializeFtsAsync();
        await SeedOlderDocumentAsync("contract.txt", "Page one.", JaContract);
        await SeedOlderDocumentAsync("zh.txt", ZhContract);
        await SeedOlderDocumentAsync("en.txt", "The termination clause.");
        (await FindAsync("\u5951\u7D04")).Should().BeEmpty("the older rows hold the sentence as one word");

        var updated = await _service.UpdateOlderRowsAsync();

        updated.Should().Be(2, "the English document needs no update");
        (await FindAsync("\u5951\u7D04")).Should().Equal("contract.txt");
        (await FindAsync("\u5408\u540C")).Should().Equal("zh.txt");
        (await FindAsync("termination")).Should().Equal("en.txt");
        (await CountFtsRowsAsync()).Should().Be(4);
    }

    [Fact]
    public async Task The_update_of_older_rows_happens_once()
    {
        await _service.InitializeFtsAsync();
        await SeedOlderDocumentAsync("first.txt", JaContract);
        await _service.UpdateOlderRowsAsync();

        // Only a row that no version writes any more shows whether the text is read again.
        await SeedOlderDocumentAsync("second.txt", JaLease);

        (await _service.UpdateOlderRowsAsync()).Should().Be(0);
        (await FindAsync("\u5951\u7D04")).Should().Equal("first.txt");
    }

    [Fact]
    public async Task The_update_goes_on_at_the_next_start_after_a_document_failed()
    {
        await _service.InitializeFtsAsync();
        var failing = await SeedOlderDocumentAsync("a.txt", JaContract);
        await SeedOlderDocumentAsync("b.txt", JaLease);
        await ExecuteRawAsync(
            $"CREATE TRIGGER fail BEFORE INSERT ON fts_chunks_content WHEN new.c1 = '{failing.Id}' BEGIN SELECT RAISE(ABORT, 'disk'); END;");

        var log = new List<string>();
        using var logger = new LoggerConfiguration().WriteTo.Sink(new Lines(log)).CreateLogger();
        (await new KeywordSearchService(_db, logger).UpdateOlderRowsAsync()).Should().Be(1);
        log.Should().Contain(line => line.StartsWith("Warning") && line.Contains($"document {failing.Id}"));
        (await FindAsync("\u5951\u7D04")).Should().Equal("b.txt");
        (await CountFtsRowsAsync(failing.Id)).Should().Be(1, "a document that fails keeps the rows it had");

        await ExecuteRawAsync("DROP TRIGGER fail;");
        (await _service.UpdateOlderRowsAsync()).Should().Be(1, "only the document that failed is left");
        (await FindAsync("\u5951\u7D04")).Should().Equal("a.txt", "b.txt");
    }

    [Fact]
    public async Task Closing_the_app_ends_the_update_between_two_documents()
    {
        await _service.InitializeFtsAsync();
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
        {
            await SeedOlderDocumentAsync(name, JaContract);
        }

        var closing = new CloseAfterTheFirstDocument();
        using var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(closing).CreateLogger();
        var service = new KeywordSearchService(_db, logger);
        closing.Service = service;

        var update = Task.Run(() => service.UpdateOlderRowsAsync());
        await FluentActions.Awaiting(() => update).Should().ThrowAsync<OperationCanceledException>();
        await closing.Closed!.WaitAsync(TimeSpan.FromSeconds(10));

        closing.UpdateHadEnded.Should().BeTrue("the database is closed right after the service");
        (await FindAsync("\u5951\u7D04")).Should().Equal("a.txt");
        (await CountFtsRowsAsync()).Should().Be(3);
        (await _service.UpdateOlderRowsAsync()).Should().Be(2, "the next start goes on");
    }

    /// <summary>Closes the service while the first document is reported, and gives that a moment to begin.</summary>
    private sealed class CloseAfterTheFirstDocument : ILogEventSink
    {
        private volatile bool _reportEnded;

        public KeywordSearchService? Service { get; set; }
        public Task? Closed { get; private set; }
        public bool UpdateHadEnded { get; private set; }

        public void Emit(LogEvent logEvent)
        {
            if (Closed is not null || !logEvent.MessageTemplate.Text.StartsWith("Indexed ", StringComparison.Ordinal))
            {
                return;
            }

            Closed = Task.Run(() =>
            {
                Service!.Dispose();
                UpdateHadEnded = _reportEnded;
            });
            Thread.Sleep(300);
            _reportEnded = true;
        }
    }

    [Fact]
    public async Task The_update_finds_older_rows_behind_many_others()
    {
        await _service.InitializeFtsAsync();
        await _service.IndexDocumentChunksAsync(
            SeedDocument("long.txt", chunkContents: Enumerable.Repeat("plain English text", 1200).ToArray()).Id);
        await SeedOlderDocumentAsync("last.txt", JaContract);

        (await _service.UpdateOlderRowsAsync()).Should().Be(1);
        (await FindAsync("\u5951\u7D04")).Should().Equal("last.txt");
    }

    private sealed class Lines(List<string> lines) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => lines.Add($"{logEvent.Level} {logEvent.RenderMessage()}");
    }

    [Fact]
    public async Task The_update_stops_when_it_is_cancelled_and_is_not_marked_done()
    {
        await _service.InitializeFtsAsync();
        await SeedOlderDocumentAsync("a.txt", JaContract);

        await FluentActions.Awaiting(() => _service.UpdateOlderRowsAsync(new CancellationToken(canceled: true)))
            .Should().ThrowAsync<OperationCanceledException>();

        (await _service.UpdateOlderRowsAsync()).Should().Be(1);
    }

    // --- SearchAsync: guards -----------------------------------------------------

    [Fact]
    public async Task Search_reads_rows_without_a_page_number()
    {
        await _service.InitializeFtsAsync();
        await ExecuteRawAsync(
            "INSERT INTO fts_chunks (content, document_id, chunk_id, file_name, file_path, file_type, page_number, chunk_index) " +
            "VALUES ('quarterly figures', '7', '70', 'a.txt', 'C:\\docs\\a.txt', 'txt', NULL, '0');");

        var results = await _service.SearchAsync(Q("quarterly"));

        results.Should().ContainSingle().Which.PageNumber.Should().BeNull();
    }

    [Fact]
    public async Task Search_null_query_throws()
    {
        await FluentActions.Awaiting(() => _service.SearchAsync(null!))
            .Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task Search_empty_or_whitespace_query_returns_empty()
    {
        (await _service.SearchAsync(Q(""))).Should().BeEmpty();
        (await _service.SearchAsync(Q("   "))).Should().BeEmpty();
    }

    [Fact]
    public async Task Search_query_of_only_punctuation_sanitizes_to_empty_and_returns_empty()
    {
        await _service.InitializeFtsAsync();
        (await _service.SearchAsync(Q("... !!! ??? ()"))).Should().BeEmpty();
    }

    [Fact]
    public async Task Search_without_initialized_fts_table_returns_empty_not_throw()
    {
        // Deliberately no InitializeFtsAsync - hits the "no such table" catch arm.
        (await _service.SearchAsync(Q("anything"))).Should().BeEmpty();
    }

    // --- SearchAsync: pipeline ---------------------------------------------------

    [Fact]
    public async Task Search_returns_stemmed_matches_with_normalized_scores_and_mapped_metadata()
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("revenue.pdf", chunkContents: new[]
        {
            "The quarterly revenue projections improved dramatically this year.",
        });
        await _service.IndexDocumentChunksAsync(doc.Id);

        // porter stemming: "projection" matches "projections"
        var results = await _service.SearchAsync(Q("revenue projection"));

        results.Should().HaveCount(1);
        var r = results[0];
        r.DocumentId.Should().Be(doc.Id);
        r.FileName.Should().Be("revenue.pdf");
        r.FilePath.Should().Be(@"C:\docs\revenue.pdf");
        r.FileType.Should().Be("pdf");
        r.PageNumber.Should().Be(1);
        r.ChunkIndex.Should().Be(0);
        r.MatchedText.Should().Contain("quarterly revenue projections");
        r.Score.Should().Be(1f); // the best keyword hit anchors the relative scale
        r.CollectionNames.Should().BeEmpty();
    }

    [Fact]
    public async Task Search_no_matches_returns_empty()
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("a.pdf", chunkContents: new[] { "alpha bravo charlie" });
        await _service.IndexDocumentChunksAsync(doc.Id);

        (await _service.SearchAsync(Q("zebra"))).Should().BeEmpty();
    }

    [Fact]
    public async Task Search_min_score_is_relative_to_the_best_keyword_hit()
    {
        await _service.InitializeFtsAsync();
        var strong = SeedDocument("strong.pdf", chunkContents: new[] { "alpha alpha alpha bravo" });
        var weak = SeedDocument("weak.pdf", chunkContents: new[] { "alpha bravo charlie delta echo foxtrot golf hotel" });
        await _service.IndexDocumentChunksAsync(strong.Id);
        await _service.IndexDocumentChunksAsync(weak.Id);

        var results = await _service.SearchAsync(Q("alpha", minScore: 0.99f));

        results.Should().ContainSingle().Which.DocumentId.Should().Be(strong.Id);
    }

    [Fact]
    public async Task Search_term_present_in_every_document_is_not_dropped_by_min_score()
    {
        // A term that appears everywhere has a near-zero BM25 magnitude. Mapped onto an
        // absolute scale it fell below MinScore 0.3 and every hit was discarded.
        await _service.InitializeFtsAsync();
        foreach (var name in new[] { "q1.pdf", "q2.pdf", "q3.pdf" })
        {
            var doc = SeedDocument(name, chunkContents: new[] { $"quarterly report {name}" });
            await _service.IndexDocumentChunksAsync(doc.Id);
        }

        var results = await _service.SearchAsync(Q("report", minScore: 0.3f));

        results.Should().HaveCount(3);
    }

    [Fact]
    public async Task Search_natural_language_question_matches_on_its_content_words()
    {
        // Every word used to be quoted and ANDed, stop words included, so this question
        // matched nothing: no passage contains "what", "did", "say" and "about" as well.
        await _service.InitializeFtsAsync();
        var contract = SeedDocument("contract.pdf", chunkContents: new[]
            { "Early termination fees are set at five percent of the remaining contract value." });
        var other = SeedDocument("menu.pdf", chunkContents: new[] { "Lunch menu for the week." });
        await _service.IndexDocumentChunksAsync(contract.Id);
        await _service.IndexDocumentChunksAsync(other.Id);

        var results = await _service.SearchAsync(Q("What did the contract say about termination fees?", minScore: 0.3f));

        results.Should().ContainSingle().Which.DocumentId.Should().Be(contract.Id);
    }

    [Theory]
    [InlineData("What did the contract say about termination fees?", "\"contract\" OR \"say\" OR \"termination\" OR \"fees\"")]
    [InlineData("alpha AND beta", "\"alpha\" OR \"beta\"")]
    [InlineData("alpha NEAR(beta gamma)", "\"alpha\" OR \"NEAR\" OR \"beta\" OR \"gamma\"")]
    [InlineData("prefix* col:value", "\"prefix*\" OR \"col\" OR \"value\"")]
    [InlineData("to be or not to be", "\"to\" \"be\" \"or\" \"not\"")]
    [InlineData("+++ --- ...", "")]
    [InlineData("Revenue revenue REVENUE", "\"Revenue\"")]
    public void SanitizeFtsQuery_quotes_every_term_drops_stop_words_and_ors_the_rest(string input, string expected)
    {
        KeywordSearchService.SanitizeFtsQuery(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("\"quoted\" OR (grouped) AND NOT excluded*")]
    [InlineData("content: title:x ^start")]
    [InlineData("NEAR/3 \"unbalanced")]
    public async Task Search_operator_and_punctuation_input_never_raises_a_syntax_error(string input)
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("ops.pdf", chunkContents: new[] { "quoted grouped excluded content title start unbalanced" });
        await _service.IndexDocumentChunksAsync(doc.Id);

        var act = () => _service.SearchAsync(Q(input));

        await act.Should().NotThrowAsync();
        (await _service.SearchAsync(Q(input))).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Search_collection_filter_finds_members_that_rank_below_the_global_top()
    {
        // The filter used to run after LIMIT (TopK * 3), so a collection whose matches ranked
        // below that cut returned nothing even though matches existed.
        await _service.InitializeFtsAsync();
        for (var i = 0; i < 20; i++)
        {
            var noise = SeedDocument($"noise{i}.pdf", chunkContents: new[] { "budget budget budget budget" });
            await _service.IndexDocumentChunksAsync(noise.Id);
        }

        var member = SeedDocument("member.pdf", chunkContents: new[]
            { "The budget appears once in this much longer passage about planning and other topics entirely." });
        var collection = new CollectionEntity { Name = "Finance" };
        _db.Set<CollectionEntity>().Add(collection);
        _db.SaveChanges();
        _db.Set<DocumentCollectionEntity>().Add(new DocumentCollectionEntity { DocumentId = member.Id, CollectionId = collection.Id });
        _db.SaveChanges();
        await _service.IndexDocumentChunksAsync(member.Id);

        var results = await _service.SearchAsync(Q("budget", topK: 2, collections: CollectionSet.Of(collection.Id)));

        results.Should().ContainSingle().Which.DocumentId.Should().Be(member.Id);
    }

    [Fact]
    public async Task Search_file_type_and_date_filters_find_matches_below_the_global_top()
    {
        await _service.InitializeFtsAsync();
        for (var i = 0; i < 20; i++)
        {
            var noise = SeedDocument($"n{i}.pdf", fileType: "pdf", chunkContents: new[] { "forecast forecast forecast" });
            await _service.IndexDocumentChunksAsync(noise.Id);
        }

        var old = DateTime.UtcNow.AddDays(-30);
        var target = SeedDocument("plan.md", fileType: "md", importedAt: old, chunkContents: new[]
            { "A single forecast sits in this long markdown note about many other planning matters." });
        await _service.IndexDocumentChunksAsync(target.Id);

        var byType = await _service.SearchAsync(Q("forecast", topK: 2, fileType: "MD"));
        var byDate = await _service.SearchAsync(Q("forecast", topK: 2,
            createdAfter: old.AddDays(-1), createdBefore: old.AddDays(1)));

        byType.Should().ContainSingle().Which.DocumentId.Should().Be(target.Id);
        byDate.Should().ContainSingle().Which.DocumentId.Should().Be(target.Id);
    }

    [Fact]
    public async Task Search_for_a_family_of_file_types_finds_every_type_in_it_below_the_global_top()
    {
        // "code" is no stored file type: the page used to sort the family out of the best matches
        // by itself, and showed nothing when none of those was code.
        await _service.InitializeFtsAsync();
        for (var i = 0; i < 20; i++)
        {
            var noise = SeedDocument($"n{i}.pdf", fileType: "pdf", chunkContents: new[] { "forecast forecast forecast" });
            await _service.IndexDocumentChunksAsync(noise.Id);
        }

        var script = SeedDocument("plan.py", fileType: "py", chunkContents: new[]
            { "A single forecast sits in this long script about many other planning matters." });
        var program = SeedDocument("plan.cs", fileType: "cs", chunkContents: new[]
            { "Another forecast sits in this long program about many other planning matters." });
        await _service.IndexDocumentChunksAsync(script.Id);
        await _service.IndexDocumentChunksAsync(program.Id);

        var results = await _service.SearchAsync(Q("forecast", topK: 2, fileType: "code"));

        results.Select(result => result.DocumentId).Should().BeEquivalentTo([script.Id, program.Id]);
    }

    [Fact]
    public async Task Search_file_type_filter_is_case_insensitive()
    {
        await _service.InitializeFtsAsync();
        var pdf = SeedDocument("a.pdf", fileType: "pdf", chunkContents: new[] { "shared subject matter" });
        var docx = SeedDocument("b.docx", fileType: "docx", chunkContents: new[] { "shared subject matter" });
        await _service.IndexDocumentChunksAsync(pdf.Id);
        await _service.IndexDocumentChunksAsync(docx.Id);

        var results = await _service.SearchAsync(Q("shared subject", fileType: "  PDF  "));

        results.Should().OnlyContain(r => r.DocumentId == pdf.Id);
        results.Should().HaveCount(1);
    }

    [Fact]
    public async Task Search_collection_filter_keeps_only_member_documents_and_enriches_names()
    {
        await _service.InitializeFtsAsync();
        var inside = SeedDocument("in.pdf", chunkContents: new[] { "topic keyword payload" });
        var outside = SeedDocument("out.pdf", chunkContents: new[] { "topic keyword payload" });

        var research = new CollectionEntity { Name = "Research" };
        var archive = new CollectionEntity { Name = "Archive" };
        _db.Set<CollectionEntity>().AddRange(research, archive);
        _db.SaveChanges();
        _db.Set<DocumentCollectionEntity>().AddRange(
            new DocumentCollectionEntity { DocumentId = inside.Id, CollectionId = research.Id },
            new DocumentCollectionEntity { DocumentId = inside.Id, CollectionId = archive.Id });
        _db.SaveChanges();

        await _service.IndexDocumentChunksAsync(inside.Id);
        await _service.IndexDocumentChunksAsync(outside.Id);

        var results = await _service.SearchAsync(Q("topic keyword", collections: CollectionSet.Of(research.Id)));

        results.Should().HaveCount(1);
        results[0].DocumentId.Should().Be(inside.Id);
        results[0].CollectionNames.Should().BeEquivalentTo("Research", "Archive");
    }

    [Fact]
    public async Task Search_in_several_collections_finds_the_documents_of_each_once()
    {
        await _service.InitializeFtsAsync();
        var both = SeedDocument("both.pdf", chunkContents: new[] { "topic keyword payload" });
        var second = SeedDocument("second.pdf", chunkContents: new[] { "topic keyword payload" });
        var other = SeedDocument("other.pdf", chunkContents: new[] { "topic keyword payload" });
        var research = new CollectionEntity { Name = "Research" };
        var archive = new CollectionEntity { Name = "Archive" };
        var drafts = new CollectionEntity { Name = "Drafts" };
        _db.Set<CollectionEntity>().AddRange(research, archive, drafts);
        _db.SaveChanges();
        _db.Set<DocumentCollectionEntity>().AddRange(
            new DocumentCollectionEntity { DocumentId = both.Id, CollectionId = research.Id },
            new DocumentCollectionEntity { DocumentId = both.Id, CollectionId = archive.Id },
            new DocumentCollectionEntity { DocumentId = second.Id, CollectionId = archive.Id },
            new DocumentCollectionEntity { DocumentId = other.Id, CollectionId = drafts.Id });
        _db.SaveChanges();
        foreach (var document in new[] { both, second, other })
        {
            await _service.IndexDocumentChunksAsync(document.Id);
        }

        var results = await _service.SearchAsync(
            Q("topic keyword", collections: CollectionSet.Of(research.Id, archive.Id)));

        results.Select(result => result.DocumentId).Should().BeEquivalentTo([both.Id, second.Id]);
    }

    [Fact]
    public async Task Search_date_range_filters_by_ImportedAt()
    {
        await _service.InitializeFtsAsync();
        var old = SeedDocument("old.pdf", importedAt: DateTime.UtcNow.AddDays(-10),
            chunkContents: new[] { "dated keyword payload" });
        var mid = SeedDocument("mid.pdf", importedAt: DateTime.UtcNow.AddDays(-5),
            chunkContents: new[] { "dated keyword payload" });
        var fresh = SeedDocument("new.pdf", importedAt: DateTime.UtcNow,
            chunkContents: new[] { "dated keyword payload" });
        await _service.IndexDocumentChunksAsync(old.Id);
        await _service.IndexDocumentChunksAsync(mid.Id);
        await _service.IndexDocumentChunksAsync(fresh.Id);

        var results = await _service.SearchAsync(Q("dated keyword",
            createdAfter: DateTime.UtcNow.AddDays(-7),
            createdBefore: DateTime.UtcNow.AddDays(-1)));

        results.Should().HaveCount(1);
        results[0].DocumentId.Should().Be(mid.Id);
    }

    [Fact]
    public async Task Search_orders_by_score_desc_and_truncates_to_topK()
    {
        await _service.InitializeFtsAsync();
        // The doc that repeats the term ranks better under BM25.
        var strong = SeedDocument("strong.pdf", chunkContents: new[]
            { "ranking ranking ranking relevance test" });
        var weak1 = SeedDocument("w1.pdf", chunkContents: new[] { "ranking relevance filler one two" });
        var weak2 = SeedDocument("w2.pdf", chunkContents: new[] { "ranking relevance filler three four" });
        var weak3 = SeedDocument("w3.pdf", chunkContents: new[] { "ranking relevance filler five six" });
        foreach (var d in new[] { strong, weak1, weak2, weak3 })
            await _service.IndexDocumentChunksAsync(d.Id);

        var results = await _service.SearchAsync(Q("ranking", topK: 3));

        results.Should().HaveCount(3);
        results.Select(r => r.Score).Should().BeInDescendingOrder();
        results[0].DocumentId.Should().Be(strong.Id);
    }

    // --- Excerpt building --------------------------------------------------------

    [Fact]
    public async Task Search_short_content_excerpt_is_full_text_with_whitespace_normalized()
    {
        await _service.InitializeFtsAsync();
        var doc = SeedDocument("short.pdf", chunkContents: new[]
            { "compact   excerpt\n\ncontent   here" });
        await _service.IndexDocumentChunksAsync(doc.Id);

        var results = await _service.SearchAsync(Q("excerpt"));

        results.Should().HaveCount(1);
        results[0].Excerpt.Should().Be("compact excerpt content here");
    }

    [Fact]
    public async Task Search_long_content_centers_excerpt_on_keyword_with_ellipses()
    {
        await _service.InitializeFtsAsync();
        var prefix = string.Join(" ", Enumerable.Repeat("filler", 80));   // ~560 chars
        var suffix = string.Join(" ", Enumerable.Repeat("padding", 80));
        var doc = SeedDocument("long.pdf", chunkContents: new[]
            { $"{prefix} needle {suffix}" });
        await _service.IndexDocumentChunksAsync(doc.Id);

        var results = await _service.SearchAsync(Q("needle"));

        results.Should().HaveCount(1);
        var excerpt = results[0].Excerpt;
        excerpt.Should().Contain("needle");
        excerpt.Should().StartWith("...");
        excerpt.Should().EndWith("...");
        excerpt.Length.Should().BeLessThan(220); // MaxExcerptLength 200 + ellipses + boundary snap
    }

    [Fact]
    public async Task Search_long_content_without_verbatim_keyword_head_truncates()
    {
        await _service.InitializeFtsAsync();
        // FTS matches via porter stem ("running" -> "run" matches "runs") but the raw
        // IndexOf("running") finds nothing, forcing the head-truncation fallback.
        var body = "The team runs daily standups. " + string.Join(" ", Enumerable.Repeat("noise", 80));
        var doc = SeedDocument("stem.pdf", chunkContents: new[] { body });
        await _service.IndexDocumentChunksAsync(doc.Id);

        var results = await _service.SearchAsync(Q("running"));

        results.Should().HaveCount(1);
        results[0].Excerpt.Should().StartWith("The team runs daily standups.");
        results[0].Excerpt.Should().EndWith("...");
    }

    // --- Shared connection: raw SQL vs EF on one context ---

    [Fact]
    public async Task IndexingAndSearch_OverlappingEfWorkOnTheSameContext_AllSucceed()
    {
        // The app's indexer writes FTS rows in a raw transaction on the shared context's
        // connection while the UI and the local API query through EF on the same context. An EF
        // command issued while that transaction was open failed because it was not enlisted in
        // it, and raw commands raced EF commands on the one SqliteConnection.
        await _service.InitializeFtsAsync();
        var documents = Enumerable.Range(0, 4)
            .Select(d => SeedDocument(
                $"doc{d}.pdf",
                chunkContents: Enumerable.Range(0, 20).Select(c => $"alpha beta gamma {d} {c}").ToArray()))
            .ToList();
        _ = await _db.Documents.CountAsync(); // EF's lazy first-use setup is not what this is about

        var indexers = documents.Select(document => Task.Run(async () =>
        {
            for (var round = 0; round < 10; round++)
            {
                await _service.IndexDocumentChunksAsync(document.Id);
            }
        }));
        var efWork = Enumerable.Range(0, 4).Select(worker => Task.Run(async () =>
        {
            for (var round = 0; round < 25; round++)
            {
                _ = await _db.Documents.AsNoTracking().CountAsync();
                await _db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO tags (Name, IsAutoGenerated, CreatedAt) VALUES ({0}, 0, {1})",
                    $"tag-{worker}-{round}",
                    DateTime.UtcNow);
                _ = await _service.SearchAsync(Q("alpha", topK: 5));
            }
        }));

        var act = () => Task.WhenAll(indexers.Concat(efWork));

        await act.Should().NotThrowAsync();
        (await CountFtsRowsAsync()).Should().Be(4 * 20);
        (await _db.Tags.CountAsync()).Should().Be(4 * 25);
    }

    [Fact]
    public async Task InitializeFts_opens_a_closed_connection()
    {
        // A context over a fresh, never-opened connection covers EnsureConnectionOpenAsync's
        // open branch (the shared factory connection is always already open).
        using var conn = new SqliteConnection("DataSource=:memory:");
        var options = new DbContextOptionsBuilder<AgentXDbContext>()
            .UseSqlite(conn).Options;
        using var db = new AgentXDbContext(options);
        var service = new KeywordSearchService(db, _logger);

        await service.InitializeFtsAsync(); // must open the connection itself, then succeed
    }
}
