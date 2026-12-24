using AgentX.Core.Data;
using AgentX.Core.Data.VectorDb;
using AgentX.Core.Services.Security;
using AgentX.Core.Services.Settings;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Data;

/// <summary>
/// The vector stores keep their own long-lived connection to the database file, so on Windows a
/// restore or the encryption migration refused the swap with "database in use", and on any
/// platform the store kept reading the replaced file. Suspending closes that connection once the
/// running operations finish, makes new operations wait, and resuming reopens it on the file that
/// is live then (reloading what the store derived from the previous file when asked).
/// </summary>
public sealed class VectorStoreSuspensionTests : IDisposable
{
    private static readonly float[] VectorA = { 1.0f, 0.0f, 0.0f };
    private static readonly float[] VectorB = { 0.0f, 1.0f, 0.0f };

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"agentx-vsuspend-{Guid.NewGuid():N}");

    public VectorStoreSuspensionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    // --- The gate itself ---

    [Fact]
    public async Task Operations_run_one_at_a_time()
    {
        // Every operation of a store uses the same connection, which only one thread may use.
        var suspension = new VectorStoreSuspension();
        var first = await suspension.EnterAsync(CancellationToken.None);

        var second = suspension.EnterAsync(CancellationToken.None).AsTask();
        await Task.Delay(100);
        second.IsCompleted.Should().BeFalse();

        first.Dispose();
        (await second.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    [Fact]
    public async Task Suspend_waits_for_the_running_operation_and_then_closes()
    {
        var suspension = new VectorStoreSuspension();
        var running = await suspension.EnterAsync(CancellationToken.None);
        var closed = false;

        var suspend = suspension.SuspendAsync(() => closed = true, CancellationToken.None);
        await Task.Delay(100);
        suspend.IsCompleted.Should().BeFalse("the connection must not close under a running operation");
        closed.Should().BeFalse();

        running.Dispose();
        await suspend.WaitAsync(TimeSpan.FromSeconds(5));

        closed.Should().BeTrue();
        suspension.IsSuspended.Should().BeTrue();
    }

    [Fact]
    public async Task Operations_wait_until_the_last_nested_suspension_ends()
    {
        var suspension = new VectorStoreSuspension();
        await suspension.SuspendAsync(() => { }, CancellationToken.None);
        await suspension.SuspendAsync(() => { }, CancellationToken.None);
        var reloads = new List<bool>();

        var waiting = suspension.EnterAsync(CancellationToken.None).AsTask();
        await suspension.ResumeAsync(reloadFromDatabase: true, reload => { reloads.Add(reload); return Task.CompletedTask; });
        await Task.Delay(100);
        waiting.IsCompleted.Should().BeFalse("an overlapping file operation is still in progress");
        reloads.Should().BeEmpty();

        await suspension.ResumeAsync(reloadFromDatabase: false, reload => { reloads.Add(reload); return Task.CompletedTask; });
        (await waiting.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();

        reloads.Should().Equal(new[] { true }, "a reload asked for by any suspension is honored once, by the last resume");
        suspension.IsSuspended.Should().BeFalse();
    }

    [Fact]
    public async Task A_cancelled_suspension_leaves_the_store_in_service()
    {
        var suspension = new VectorStoreSuspension();
        var running = await suspension.EnterAsync(CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var act = () => suspension.SuspendAsync(() => throw new InvalidOperationException("must not close"), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        suspension.IsSuspended.Should().BeFalse();
        running.Dispose();
        (await suspension.EnterAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    [Fact]
    public async Task A_failed_reopen_still_releases_the_waiting_operations()
    {
        var suspension = new VectorStoreSuspension();
        await suspension.SuspendAsync(() => { }, CancellationToken.None);
        var waiting = suspension.EnterAsync(CancellationToken.None).AsTask();

        var act = () => suspension.ResumeAsync(false, _ => throw new IOException("cannot open"));

        await act.Should().ThrowAsync<IOException>();
        (await waiting.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    // --- Both stores ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Overlapping_operations_all_succeed_and_leave_the_store_consistent(bool hnsw)
    {
        // The indexer inserts and deletes while the user searches.
        var live = NewStorage("live");
        await using var store = NewStore(live, hnsw);
        await store.InitializeAsync();

        const int workers = 8;
        const int rounds = 30;
        await Task.WhenAll(Enumerable.Range(0, workers).Select(worker => Task.Run(async () =>
        {
            for (var round = 0; round < rounds; round++)
            {
                var id = worker * 1_000 + round + 1;
                await store.InsertEmbeddingAsync(id, VectorA);
                (await store.SearchAsync(VectorA, topK: 3, minSimilarity: 0.5)).Should().NotBeEmpty();
                await store.GetEmbeddingCountAsync();
                if (round % 2 == 0)
                {
                    await store.DeleteEmbeddingAsync(id);
                }
                else if (round % 3 == 0)
                {
                    await store.DeleteEmbeddingsForDocumentAsync(worker, [id]);
                }
            }
        }))).WaitAsync(TimeSpan.FromSeconds(60));

        var kept = (
            from worker in Enumerable.Range(0, workers)
            from round in Enumerable.Range(0, rounds)
            where round % 2 != 0 && round % 3 != 0
            select worker * 1_000L + round + 1).ToList();
        (await store.GetEmbeddingCountAsync()).Should().Be(kept.Count);

        // The HNSW index is approximate, so it may miss some of these equal vectors, but it must
        // not return one that was deleted.
        var found = (await store.SearchAsync(VectorA, topK: 1_000, minSimilarity: 0.5)).Select(r => r.ChunkId).ToList();
        found.Should().NotBeEmpty().And.BeSubsetOf(kept);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disposal_waits_for_the_running_operation(bool hnsw)
    {
        // Closing the app during a search must not pull the connection away from under it.
        var live = NewStorage("live");
        await SeedAsync(NewStore(live, hnsw), chunkId: 1, VectorA);

        for (var round = 0; round < 20; round++)
        {
            var store = NewStore(live, hnsw);
            await store.InitializeAsync();
            var operations = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                try
                {
                    await store.SearchAsync(VectorA, topK: 1, minSimilarity: 0.5);
                }
                catch (ObjectDisposedException)
                {
                    // Arrived after the disposal: the one failure an operation may report here.
                }
            })).ToArray();

            await Task.Yield();
            await store.DisposeAsync();

            await Task.WhenAll(operations).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deleting_the_vectors_of_a_huge_document_is_not_limited_by_the_number_of_chunks(bool hnsw)
    {
        // SQLite takes at most 32766 parameters in one statement.
        var live = NewStorage("live");
        await using var store = NewStore(live, hnsw);
        await store.InitializeAsync();
        await store.InsertEmbeddingAsync(1, VectorA);
        await store.InsertEmbeddingAsync(40_000, VectorB);
        await store.InsertEmbeddingAsync(50_000, VectorB);

        await store.DeleteEmbeddingsForDocumentAsync(5, Enumerable.Range(1, 40_000).Select(i => (long)i).ToList());

        (await store.SearchAsync(VectorB, topK: 5, minSimilarity: 0.5)).Select(r => r.ChunkId).Should().Equal(50_000L);
        (await store.GetEmbeddingCountAsync()).Should().Be(1);
    }

    // --- SqliteVecStore ---

    [Fact]
    public async Task SqliteVecStore_removes_the_index_files_of_the_HNSW_store()
    {
        // This store changes the vectors without the index, so an index kept for the day HNSW is
        // switched on again would describe vectors that are no longer there.
        var live = NewStorage("live");
        await SeedAsync(Hnsw(live), chunkId: 1, VectorA);
        File.Exists(Path.Combine(live, "hnsw-index.json")).Should().BeTrue();

        await SeedAsync(new SqliteVecStore(Settings(live), PlainFactory()), chunkId: 1, VectorB);

        Directory.GetFiles(live, "hnsw-*").Should().BeEmpty();
        await using var store = Hnsw(live);
        await store.InitializeAsync();
        (await store.SearchAsync(VectorB, topK: 5, minSimilarity: 0.5)).Select(r => r.ChunkId).Should().Equal(1L);
    }

    [Fact]
    public async Task SqliteVecStore_suspend_releases_the_file_and_resume_reads_the_replacement()
    {
        var live = NewStorage("live");
        var replacement = NewStorage("replacement");
        await SeedAsync(new SqliteVecStore(Settings(replacement), PlainFactory()), chunkId: 7, VectorB);

        var store = new SqliteVecStore(Settings(live), PlainFactory());
        await using (store)
        {
            await store.InitializeAsync();
            await store.InsertEmbeddingAsync(1, VectorA);

            await store.SuspendAsync();
            FileHandleProbe.IsOpenByThisProcess(Database(live)).Should().BeFalse(
                "an open handle makes File.Replace fail on Windows");
            ReplaceDatabase(Database(replacement), Database(live));
            await store.ResumeAsync(reloadFromDatabase: true);

            var results = await store.SearchAsync(VectorB, topK: 5, minSimilarity: 0.5);
            results.Select(r => r.ChunkId).Should().Equal(new long[] { 7 }, "the store must read the file that is live now");
            (await store.GetEmbeddingCountAsync()).Should().Be(1);
        }
    }

    [Fact]
    public async Task SqliteVecStore_operations_called_while_suspended_wait_for_resume()
    {
        var live = NewStorage("live");
        var store = new SqliteVecStore(Settings(live), PlainFactory());
        await using (store)
        {
            await store.InitializeAsync();
            await store.InsertEmbeddingAsync(1, VectorA);
            await store.SuspendAsync();

            var count = store.GetEmbeddingCountAsync();
            await Task.Delay(150);
            count.IsCompleted.Should().BeFalse("the connection is closed; the call waits instead of failing");

            await store.ResumeAsync(reloadFromDatabase: false);
            (await count.WaitAsync(TimeSpan.FromSeconds(5))).Should().Be(1);
        }
    }

    [Fact]
    public async Task SqliteVecStore_that_was_never_initialized_stays_uninitialized_after_resume()
    {
        var live = NewStorage("live");
        var store = new SqliteVecStore(Settings(live), PlainFactory());
        await using (store)
        {
            await store.SuspendAsync();
            await store.ResumeAsync(reloadFromDatabase: true);

            File.Exists(Database(live)).Should().BeFalse("resume opens only what was open before");
            var act = () => store.GetEmbeddingCountAsync();
            await act.Should().ThrowAsync<InvalidOperationException>();
        }
    }

    // --- HnswVectorStore ---

    [Fact]
    public async Task HnswVectorStore_reload_rebuilds_the_index_from_the_replacement_and_drops_old_index_files()
    {
        var live = NewStorage("live");
        var replacement = NewStorage("replacement");
        await SeedAsync(Hnsw(replacement), chunkId: 7, VectorB);
        await SeedAsync(Hnsw(live), chunkId: 1, VectorA);
        File.Exists(Path.Combine(live, "hnsw-index.json")).Should().BeTrue();

        var store = Hnsw(live);
        await using (store)
        {
            await store.InitializeAsync(); // loads the index files, which describe chunk 1

            await store.SuspendAsync();
            FileHandleProbe.IsOpenByThisProcess(Database(live)).Should().BeFalse();
            ReplaceDatabase(Database(replacement), Database(live));
            await store.ResumeAsync(reloadFromDatabase: true);

            // The index files matched the replacement's count (one vector), so loading them would
            // have served the replaced database's vectors.
            File.Exists(Path.Combine(live, "hnsw-index.json")).Should().BeFalse();
            (await store.SearchAsync(VectorB, topK: 5, minSimilarity: 0.5)).Select(r => r.ChunkId)
                .Should().Equal(new long[] { 7 });
            (await store.SearchAsync(VectorA, topK: 5, minSimilarity: 0.5)).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task HnswVectorStore_reload_drops_old_index_files_also_when_the_store_was_never_initialized()
    {
        var live = NewStorage("live");
        await SeedAsync(Hnsw(live), chunkId: 1, VectorA);

        await using var store = Hnsw(live);
        await store.SuspendAsync();
        await store.ResumeAsync(reloadFromDatabase: true);

        Directory.GetFiles(live, "hnsw-*").Should().BeEmpty("they describe the database that was replaced");
    }

    [Fact]
    public async Task HnswVectorStore_resume_without_reload_keeps_serving_the_same_vectors()
    {
        var live = NewStorage("live");
        var store = Hnsw(live);
        await using (store)
        {
            await store.InitializeAsync();
            await store.InsertEmbeddingAsync(1, VectorA);

            await store.SuspendAsync();
            FileHandleProbe.IsOpenByThisProcess(Database(live)).Should().BeFalse();
            await store.ResumeAsync(reloadFromDatabase: false);

            (await store.SearchAsync(VectorA, topK: 5, minSimilarity: 0.5)).Select(r => r.ChunkId)
                .Should().Equal(new long[] { 1 });
            await store.InsertEmbeddingAsync(2, VectorB);
            (await store.GetEmbeddingCountAsync()).Should().Be(2);
        }
    }

    // --- Helpers ---

    private string NewStorage(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string Database(string storage) => Path.Combine(storage, "agentx.db");

    private static ISettingsService Settings(string storage)
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(() => new AppSettings { StoragePath = storage });
        return settings.Object;
    }

    private static IEncryptedConnectionFactory PlainFactory() => new EncryptedConnectionFactory(new DatabaseKeyProvider());

    private static IVectorStore NewStore(string storage, bool hnsw) =>
        hnsw ? Hnsw(storage) : new SqliteVecStore(Settings(storage), PlainFactory());

    private static HnswVectorStore Hnsw(string storage) => new(
        Settings(storage),
        Log.Logger,
        m: 4,
        efConstruction: 20,
        dimensions: 3,
        fallbackThreshold: 0, // forces the HNSW path even for one vector
        connectionFactory: PlainFactory());

    private static async Task SeedAsync(IVectorStore store, long chunkId, float[] embedding)
    {
        await using (store)
        {
            await store.InitializeAsync();
            await store.InsertEmbeddingAsync(chunkId, embedding);
        }

        SqliteConnection.ClearAllPools();
    }

    /// <summary>
    /// Stands in for the restore's swap: another database is renamed over the live file, so a
    /// connection that stayed open would keep reading the replaced file.
    /// </summary>
    private static void ReplaceDatabase(string source, string live)
    {
        foreach (var sidecar in new[] { "-wal", "-shm" })
        {
            if (File.Exists(live + sidecar))
                File.Delete(live + sidecar);
        }

        var incoming = live + ".incoming";
        File.Copy(source, incoming, overwrite: true);
        File.Move(incoming, live, overwrite: true);
    }
}
