using AgentX.Core.Services.Sync.Transport;
using FluentAssertions;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services.Sync.Transport;

/// <summary>
/// Unit tests for <see cref="SyncTransport"/>.
/// Verifies file-system transport operations including file naming,
/// peer file scanning, and lifecycle management.
/// </summary>
public sealed class SyncTransportTests : IDisposable
{
    private readonly SyncTransport _sut;
    private readonly string _tempFolder;

    public SyncTransportTests()
    {
        _sut = new SyncTransport(Log.Logger);

        _tempFolder = Path.Combine(Path.GetTempPath(), $"sync-transport-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempFolder);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempFolder, true); } catch { }
    }

    // -- Constructor --

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new SyncTransport(null!));
    }

    // -- EnsureFolderExists ------------------------------------------------

    [Fact]
    public void EnsureFolderExists_EmptyPath_Throws()
    {
        var ex = Assert.ThrowsAny<Exception>(() => _sut.EnsureFolderExists(""));
        // May throw InvalidOperationException or ArgumentException depending on OS
        Assert.True(ex is InvalidOperationException or ArgumentException);
    }

    // -- WriteSyncFileAsync --

    [Fact]
    public async Task WriteSyncFileAsync_WritesFileToDisk()
    {
        var deviceId = "abc123";
        var exportedAt = DateTime.UtcNow;
        var data = new byte[] { 1, 2, 3, 4, 5 };

        var result = await _sut.WriteSyncFileAsync(_tempFolder, deviceId, exportedAt, data, CancellationToken.None);

        File.Exists(result).Should().BeTrue();
        (await File.ReadAllBytesAsync(result)).Should().Equal(data);
    }

    [Fact]
    public async Task WriteSyncFileAsync_CreatesFolderIfMissing()
    {
        var subfolder = Path.Combine(_tempFolder, "new-sub-dir");
        var data = new byte[] { 42 };

        var result = await _sut.WriteSyncFileAsync(subfolder, "dev1", DateTime.UtcNow, data, CancellationToken.None);

        Directory.Exists(subfolder).Should().BeTrue();
        File.Exists(result).Should().BeTrue();
    }

    // -- BuildSyncFileName --

    [Fact]
    public void BuildSyncFileName_ProducesCanonicalFormat()
    {
        var deviceId = "abc123";
        var ts = new DateTime(2026, 4, 19, 14, 30, 15, 123, DateTimeKind.Utc);

        var name = SyncTransport.BuildSyncFileName(deviceId, ts);

        name.Should().StartWith("agentx-sync-abc123-");
        name.Should().EndWith(".axs");
        name.Should().Contain("20260419");
    }

    [Fact]
    public async Task WriteSyncFileAsync_ThatDoesNotFinish_LeavesNothingBehind()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => _sut.WriteSyncFileAsync(_tempFolder, "dev1", DateTime.UtcNow, [1, 2, 3], cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        Directory.EnumerateFileSystemEntries(_tempFolder).Should().BeEmpty();
    }

    // -- ListPeerFiles, ReadSyncFileAsync --

    [Fact]
    public async Task ListPeerFiles_NamesThePackagesOfTheOthers_OldestFirst()
    {
        foreach (var name in new[]
                 {
                     "agentx-sync-local-202604191400.axs",
                     "agentx-sync-remoteA-202604191500.axs",
                     "agentx-sync-remoteB-202604191400.axs",
                     "agentx-sync-remoteB-202604191600.axs.tmp",
                     "agentx-sync-remoteB-202604191300.axs.imported",
                     "notes.txt"
                 })
        {
            await File.WriteAllBytesAsync(Path.Combine(_tempFolder, name), [1]);
        }

        _sut.ListPeerFiles(_tempFolder, "local").Should().Equal(
            "agentx-sync-remoteB-202604191400.axs", "agentx-sync-remoteA-202604191500.axs");
    }

    [Fact]
    public void ListPeerFiles_WithoutTheFolder_IsEmpty()
    {
        _sut.ListPeerFiles(Path.Combine(_tempFolder, "nonexistent"), "dev1").Should().BeEmpty();
    }

    [Fact]
    public async Task ReadSyncFileAsync_ReturnsWhatWasWritten()
    {
        var path = await _sut.WriteSyncFileAsync(_tempFolder, "remote", DateTime.UtcNow, [2, 3], CancellationToken.None);

        var data = await _sut.ReadSyncFileAsync(_tempFolder, Path.GetFileName(path), CancellationToken.None);

        data.Should().Equal(2, 3);
        File.Exists(path).Should().BeTrue("the other computers have to read it too");
    }

    // -- EnsureFolderExists --

    [Fact]
    public void EnsureFolderExists_CreatesDirectory()
    {
        var path = Path.Combine(_tempFolder, "deep", "nested", "dir");

        _sut.EnsureFolderExists(path);

        Directory.Exists(path).Should().BeTrue();
    }
}
