using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using AgentX.Core.Data;
using AgentX.Core.Search;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Security;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AgentX.Tests.Services.Security;

[Collection("SqlCipher")]
public class DatabaseEncryptionMigratorTests
{
    /// <summary>
    /// Creates a temporary directory that is automatically deleted on disposal.
    /// </summary>
    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; }

        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"agentx-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
    [Fact]
    public async Task MigrateToEncryptedAsync_converts_plaintext_db_to_encrypted_preserving_data()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"agentx-mig-{Guid.NewGuid():N}.db");
        try
        {
            // Arrange: create plaintext DB with data
            using (var plain = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                plain.Open();
                using var cmd = plain.CreateCommand();
                cmd.CommandText = "CREATE TABLE docs (id INT, title TEXT); INSERT INTO docs VALUES (1, 'hello'), (2, 'world');";
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();

            var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);
            IDatabaseEncryptionMigrator sut = new DatabaseEncryptionMigrator();

            // Act
            await sut.MigrateToEncryptedAsync(dbPath, key);

            // Assert 1: plaintext open of the converted file throws ErrorCode 26
            SqliteConnection.ClearAllPools();
            using (var plainAfter = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                plainAfter.Open();
                using var cmd = plainAfter.CreateCommand();
                cmd.CommandText = "SELECT title FROM docs WHERE id=1";
                var act = () => cmd.ExecuteScalar();
                act.Should().Throw<SqliteException>()
                   .Where(ex => ex.SqliteErrorCode == 26);
            }
            SqliteConnection.ClearAllPools();

            // Assert 2: opening with PRAGMA key returns the original rows
            using (var encr = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                encr.Open();
                using var keyCmd = encr.CreateCommand();
                keyCmd.CommandText = $@"PRAGMA key = ""x'{key.HexKey}'"";";
                keyCmd.ExecuteNonQuery();

                using var readCmd = encr.CreateCommand();
                readCmd.CommandText = "SELECT COUNT(*) FROM docs";
                var count = Convert.ToInt64(readCmd.ExecuteScalar());
                count.Should().Be(2);

                using var titleCmd = encr.CreateCommand();
                titleCmd.CommandText = "SELECT title FROM docs WHERE id=1";
                var title = (string)titleCmd.ExecuteScalar()!;
                title.Should().Be("hello");
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task MigrateToEncryptedAsync_keeps_the_keyword_index_usable()
    {
        using var folder = new TempDirectory();
        var dbPath = Path.Combine(folder.Path, "vault.db");
        var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);

        using (var plain = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            await UseKeywordIndexAsync(plain, async (service, db) =>
            {
                await db.Database.EnsureCreatedAsync();
                await service.InitializeFtsAsync();
                await Execute(plain,
                    "INSERT INTO fts_chunks (content, document_id, chunk_id, file_name, file_path, file_type, page_number, chunk_index) " +
                    "VALUES ('alpha text', '1', '10', 'a', 'a', 'txt', '', '0'), ('alpha words', '2', '20', 'b', 'b', 'txt', '', '0');");
            });
        }

        await new DatabaseEncryptionMigrator().MigrateToEncryptedAsync(dbPath, key);

        using var encrypted = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        await encrypted.OpenAsync();
        await Execute(encrypted, $@"PRAGMA key = ""x'{key.HexKey}'"";");
        await UseKeywordIndexAsync(encrypted, async (service, db) =>
        {
            await db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM fts_chunks_content INDEXED BY idx_fts_chunks_document WHERE c1 = '1'");

            await service.RemoveDocumentFromFtsAsync(1);

            var left = await service.SearchAsync(new SearchQuery { QueryText = "alpha", MinScore = 0 });
            left.Should().ContainSingle().Which.DocumentId.Should().Be(2);
        });

        static async Task UseKeywordIndexAsync(
            SqliteConnection connection, Func<KeywordSearchService, AgentXDbContext, Task> use)
        {
            using var db = new AgentXDbContext(
                new DbContextOptionsBuilder<AgentXDbContext>().UseSqlite(connection).Options);
            await use(new KeywordSearchService(db, Serilog.Core.Logger.None), db);
        }

        static async Task Execute(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task MigrateToEncryptedAsync_preserves_original_file_on_failure()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"agentx-mig-{Guid.NewGuid():N}.db");
        try
        {
            using (var plain = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                plain.Open();
                using var cmd = plain.CreateCommand();
                cmd.CommandText = "CREATE TABLE docs (id INT); INSERT INTO docs VALUES (1);";
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();

            var originalSize = new FileInfo(dbPath).Length;

            // Empty key triggers a failure during validation or ATTACH KEY
            var badKey = new DatabaseKeyMaterial("", KeyStorageMode.DpapiWrapped);
            IDatabaseEncryptionMigrator sut = new DatabaseEncryptionMigrator();

            var act = async () => await sut.MigrateToEncryptedAsync(dbPath, badKey);
            await act.Should().ThrowAsync<Exception>();

            // Original file still intact, same size, still plaintext readable
            File.Exists(dbPath).Should().BeTrue();
            new FileInfo(dbPath).Length.Should().Be(originalSize);

            SqliteConnection.ClearAllPools();
            using var plainAfter = new SqliteConnection($"Data Source={dbPath};Pooling=False");
            plainAfter.Open();
            using var readCmd = plainAfter.CreateCommand();
            readCmd.CommandText = "SELECT id FROM docs";
            var id = Convert.ToInt64(readCmd.ExecuteScalar());
            id.Should().Be(1);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task MigrateToEncryptedAsync_throws_FileNotFound_when_source_missing()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"agentx-mig-missing-{Guid.NewGuid():N}.db");
        // Do NOT create the file.

        var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);
        IDatabaseEncryptionMigrator sut = new DatabaseEncryptionMigrator();

        var act = async () => await sut.MigrateToEncryptedAsync(dbPath, key);
        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    [Fact]
    public async Task MigrateToEncryptedAsync_checkpoints_wal_before_export()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"agentx-mig-wal-{Guid.NewGuid():N}.db");
        var hexKey = new string('A', 64);

        try
        {
            // Create DB in WAL mode, insert a row, deliberately skip checkpoint.
            using (var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                await conn.OpenAsync();
                using var walCmd = conn.CreateCommand();
                walCmd.CommandText = "PRAGMA journal_mode=WAL";
                await walCmd.ExecuteScalarAsync();

                using var tableCmd = conn.CreateCommand();
                tableCmd.CommandText = "CREATE TABLE t(id INTEGER PRIMARY KEY, v TEXT); INSERT INTO t VALUES(1,'wal-data')";
                await tableCmd.ExecuteNonQueryAsync();

                // Do NOT checkpoint - data sits in WAL.
            }

            SqliteConnection.ClearAllPools();

            var key = new DatabaseKeyMaterial(hexKey, KeyStorageMode.DpapiWrapped);
            var migrator = new DatabaseEncryptionMigrator();
            await migrator.MigrateToEncryptedAsync(dbPath, key);

            // Verify encrypted DB has the WAL-originated row.
            SqliteConnection.ClearAllPools();
            using (var verify = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                await verify.OpenAsync();
                using var k = verify.CreateCommand();
                k.CommandText = $@"PRAGMA key = ""x'{hexKey}'"";";
                await k.ExecuteNonQueryAsync();

                using var probe = verify.CreateCommand();
                probe.CommandText = "SELECT v FROM t WHERE id=1";
                var result = await probe.ExecuteScalarAsync();
                Assert.Equal("wal-data", result);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task MigrateToEncryptedAsync_throws_ArgumentException_when_key_empty()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"agentx-mig-{Guid.NewGuid():N}.db");
        try
        {
            File.WriteAllBytes(dbPath, new byte[] { 0 }); // any file; error should fire before we try to read
            var emptyKey = new DatabaseKeyMaterial("", KeyStorageMode.DpapiWrapped);
            IDatabaseEncryptionMigrator sut = new DatabaseEncryptionMigrator();

            var act = async () => await sut.MigrateToEncryptedAsync(dbPath, emptyKey);
            await act.Should().ThrowAsync<ArgumentException>();
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public void RecoverIfNeeded_restores_plaintext_backup_when_no_main_db()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "test.db");
        var backupPath = dbPath + ".plain.bak";

        // Simulate kill-window: only the backup exists, main db is missing.
        File.WriteAllText(dbPath, "fake-sqlite-content");
        File.Move(dbPath, backupPath);

        var migrator = new DatabaseEncryptionMigrator();
        migrator.RecoverIfNeeded(dbPath);

        Assert.True(File.Exists(dbPath));
        Assert.False(File.Exists(backupPath));
        Assert.Equal("fake-sqlite-content", File.ReadAllText(dbPath));
    }

    [Fact]
    public void RecoverIfNeeded_removes_orphaned_temp_when_main_db_intact()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "test.db");
        var tempPath = dbPath + ".enc.tmp";

        // Main DB intact, orphaned temp from a prior failed attempt.
        File.WriteAllText(dbPath, "real-content");
        File.WriteAllText(tempPath, "stale-temp");

        var migrator = new DatabaseEncryptionMigrator();
        migrator.RecoverIfNeeded(dbPath);

        Assert.True(File.Exists(dbPath));
        Assert.Equal("real-content", File.ReadAllText(dbPath));
        Assert.False(File.Exists(tempPath));
    }

    [Fact]
    public void RecoverIfNeeded_is_noop_when_no_artifacts()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "test.db");
        File.WriteAllText(dbPath, "normal-content");

        var migrator = new DatabaseEncryptionMigrator();
        migrator.RecoverIfNeeded(dbPath);

        Assert.Equal("normal-content", File.ReadAllText(dbPath));
    }

    // SE3: the marker is the commit record of a migration, and startup reconciles it with the file.

    [Fact]
    public async Task MigrateToEncryptedAsync_failed_commit_restores_the_plaintext_database()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "agentx.db");
        CreatePlaintextDatabase(dbPath, rows: 3);
        var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);
        var sut = new DatabaseEncryptionMigrator();

        var act = () => sut.MigrateToEncryptedAsync(dbPath, key, () => throw new IOException("marker write failed"));

        await act.Should().ThrowAsync<IOException>().WithMessage("marker write failed");
        SqliteFileInspectorProbe.HasPlaintextHeader(dbPath).Should().BeTrue();
        CountRows(dbPath, hexKey: null).Should().Be(3);
        File.Exists(dbPath + ".plain.bak").Should().BeFalse();
        File.Exists(dbPath + ".enc.tmp").Should().BeFalse();
    }

    [Fact]
    public async Task MigrateToEncryptedAsync_runs_the_commit_after_the_encrypted_file_is_verified()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "agentx.db");
        CreatePlaintextDatabase(dbPath, rows: 2);
        var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);
        bool? encryptedAtCommit = null;
        bool? plaintextBackupAtCommit = null;

        await new DatabaseEncryptionMigrator().MigrateToEncryptedAsync(dbPath, key, () =>
        {
            encryptedAtCommit = CountRows(dbPath, key.HexKey) == 2;
            plaintextBackupAtCommit = File.Exists(dbPath + ".plain.bak");
            return Task.CompletedTask;
        });

        encryptedAtCommit.Should().BeTrue("the commit must only run once the encrypted file opens with the key");
        plaintextBackupAtCommit.Should().BeTrue("the rollback copy must still exist while the commit runs");
        File.Exists(dbPath + ".plain.bak").Should().BeFalse("a committed migration removes its plaintext copy");
    }

    [Fact]
    public async Task MigrateToEncryptedAsync_refuses_an_already_encrypted_database()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "agentx.db");
        CreatePlaintextDatabase(dbPath, rows: 1);
        var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);
        var sut = new DatabaseEncryptionMigrator();
        await sut.MigrateToEncryptedAsync(dbPath, key);
        var encryptedBytes = File.ReadAllBytes(dbPath);

        var act = () => sut.MigrateToEncryptedAsync(dbPath, key);

        await act.Should().ThrowAsync<InvalidOperationException>();
        File.ReadAllBytes(dbPath).Should().Equal(encryptedBytes);
    }

    [Fact]
    public async Task RecoverIfNeeded_retires_a_marker_whose_database_is_plaintext()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "agentx.db");
        CreatePlaintextDatabase(dbPath, rows: 1);
        var stateFile = new EncryptionStateFile(Path.Combine(dir.Path, "encryption.info.json"));
        await stateFile.WriteAsync(NewMarker());

        new DatabaseEncryptionMigrator(stateFile).RecoverIfNeeded(dbPath);

        // A marker over a plaintext file made every start apply a key and fail with SQLite
        // error 26; the stale marker is moved aside and the plaintext database opens again.
        stateFile.Exists().Should().BeFalse();
        Directory.GetFiles(dir.Path, "encryption.info.json.stale-*").Should().ContainSingle();
        CountRows(dbPath, hexKey: null).Should().Be(1);
    }

    [Fact]
    public async Task RecoverIfNeeded_keeps_the_marker_of_an_encrypted_database()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "agentx.db");
        CreatePlaintextDatabase(dbPath, rows: 1);
        var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);
        await new DatabaseEncryptionMigrator().MigrateToEncryptedAsync(dbPath, key);
        var stateFile = new EncryptionStateFile(Path.Combine(dir.Path, "encryption.info.json"));
        await stateFile.WriteAsync(NewMarker());

        new DatabaseEncryptionMigrator(stateFile).RecoverIfNeeded(dbPath);

        stateFile.Exists().Should().BeTrue();
        CountRows(dbPath, key.HexKey).Should().Be(1);
    }

    [Fact]
    public async Task RecoverIfNeeded_rolls_back_a_swap_that_was_never_committed()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "agentx.db");
        var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);
        // Crash window: the encrypted file is installed and the plaintext copy still exists, but
        // the marker was never written.
        CreatePlaintextDatabase(dbPath, rows: 4);
        await new DatabaseEncryptionMigrator().MigrateToEncryptedAsync(dbPath, key);
        CreatePlaintextDatabase(dbPath + ".plain.bak", rows: 4);
        var stateFile = new EncryptionStateFile(Path.Combine(dir.Path, "encryption.info.json"));

        new DatabaseEncryptionMigrator(stateFile).RecoverIfNeeded(dbPath);

        SqliteFileInspectorProbe.HasPlaintextHeader(dbPath).Should().BeTrue();
        CountRows(dbPath, hexKey: null).Should().Be(4);
        File.Exists(dbPath + ".plain.bak").Should().BeFalse();
    }

    [Fact]
    public async Task RecoverIfNeeded_removes_the_plaintext_copy_of_a_committed_swap()
    {
        using var dir = new TempDirectory();
        var dbPath = Path.Combine(dir.Path, "agentx.db");
        var key = DatabaseKeyMaterial.FromBytes(RandomNumberGenerator.GetBytes(32), KeyStorageMode.DpapiWrapped);
        CreatePlaintextDatabase(dbPath, rows: 2);
        await new DatabaseEncryptionMigrator().MigrateToEncryptedAsync(dbPath, key);
        // Crash window after the commit: the marker exists and the plaintext copy was not yet removed.
        CreatePlaintextDatabase(dbPath + ".plain.bak", rows: 2);
        var stateFile = new EncryptionStateFile(Path.Combine(dir.Path, "encryption.info.json"));
        await stateFile.WriteAsync(NewMarker());

        new DatabaseEncryptionMigrator(stateFile).RecoverIfNeeded(dbPath);

        File.Exists(dbPath + ".plain.bak").Should().BeFalse("a plaintext copy of an encrypted vault must not linger");
        stateFile.Exists().Should().BeTrue();
        CountRows(dbPath, key.HexKey).Should().Be(2);
    }

    private static EncryptionStateInfo NewMarker() =>
        new(EncryptionStateFile.CurrentVersion, KeyStorageMode.DpapiWrapped, DateTimeOffset.UtcNow, "DPAPI:AAAA", null);

    private static void CreatePlaintextDatabase(string path, int rows)
    {
        using (var conn = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE docs (id INTEGER PRIMARY KEY, title TEXT);";
            cmd.ExecuteNonQuery();
            for (var i = 0; i < rows; i++)
            {
                cmd.CommandText = $"INSERT INTO docs (title) VALUES ('row {i}');";
                cmd.ExecuteNonQuery();
            }
        }
        SqliteConnection.ClearAllPools();
    }

    private static long CountRows(string path, string? hexKey)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        if (hexKey is not null)
        {
            using var keyCmd = conn.CreateCommand();
            keyCmd.CommandText = $@"PRAGMA key = ""x'{hexKey}'"";";
            keyCmd.ExecuteNonQuery();
        }

        using var count = conn.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM docs";
        return Convert.ToInt64(count.ExecuteScalar());
    }

    /// <summary>Reads the 16-byte plaintext SQLite magic directly from the file.</summary>
    private static class SqliteFileInspectorProbe
    {
        public static bool HasPlaintextHeader(string path)
        {
            var header = new byte[16];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return stream.Read(header, 0, 16) == 16
                && System.Text.Encoding.ASCII.GetString(header) == "SQLite format 3\0";
        }
    }
}
