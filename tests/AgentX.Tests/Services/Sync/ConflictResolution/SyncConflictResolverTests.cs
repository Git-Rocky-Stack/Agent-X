using AgentX.Core.Services.Sync.ConflictResolution;
using AgentX.Core.Services.Sync.Models;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services.Sync.ConflictResolution;

/// <summary>
/// Unit tests for <see cref="SyncConflictResolver"/>.
/// Verifies the last-writer-wins decision.
/// </summary>
public sealed class SyncConflictResolverTests
{
    private readonly SyncConflictResolver _sut;

    public SyncConflictResolverTests()
    {
        _sut = new SyncConflictResolver();
    }

    [Fact]
    public void Decide_NoLocalCopy_AppliesAnUpsert()
    {
        var change = Change(SyncChangeType.Created, DateTime.UtcNow);

        _sut.Decide(change, "remote-dev", localModifiedAt: null, "local-dev")
            .Should().Be(SyncDecision.ApplyRemote);
    }

    [Fact]
    public void Decide_NoLocalCopy_DeletionHasNothingToDo()
    {
        var change = Change(SyncChangeType.Deleted, DateTime.UtcNow);

        _sut.Decide(change, "remote-dev", localModifiedAt: null, "local-dev")
            .Should().Be(SyncDecision.AlreadyCurrent);
    }

    [Fact]
    public void Decide_RemoteNewerThanLocal_AppliesRemote()
    {
        var local = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var change = Change(SyncChangeType.Updated, local.AddMinutes(5));

        _sut.Decide(change, "remote-dev", local, "local-dev")
            .Should().Be(SyncDecision.ApplyRemote);
    }

    [Fact]
    public void Decide_LocalNewerThanRemote_KeepsLocal()
    {
        // The case that used to swap edits: the local copy was changed after the remote one,
        // so the older remote edit must not overwrite it, whatever the last-sync clock says.
        var local = new DateTime(2026, 3, 1, 10, 5, 0, DateTimeKind.Utc);
        var change = Change(SyncChangeType.Updated, local.AddMinutes(-5));

        _sut.Decide(change, "remote-dev", local, "local-dev")
            .Should().Be(SyncDecision.KeepLocal);
    }

    [Fact]
    public void Decide_EqualTimestamps_TieBreakIsDeterministicAndConverges()
    {
        var at = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var change = Change(SyncChangeType.Updated, at);

        // Device "b" beats device "a" on both sides, so both installations end with b's version.
        _sut.Decide(change, remoteDeviceId: "b", at, localDeviceId: "a").Should().Be(SyncDecision.ApplyRemote);
        _sut.Decide(change, remoteDeviceId: "a", at, localDeviceId: "b").Should().Be(SyncDecision.AlreadyCurrent);
    }

    [Fact]
    public void Decide_UnspecifiedAndUtcKinds_CompareOnTheSameClock()
    {
        // Database values come back without a kind; JSON values may carry Utc. Same instant.
        var utc = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var unspecified = DateTime.SpecifyKind(utc, DateTimeKind.Unspecified);
        var change = Change(SyncChangeType.Updated, utc);

        _sut.Decide(change, "a", unspecified, "b").Should().Be(SyncDecision.AlreadyCurrent);
    }

    [Fact]
    public void Decide_OwnDevice_IsAlreadyCurrent()
    {
        var change = Change(SyncChangeType.Updated, DateTime.UtcNow);

        _sut.Decide(change, "local-dev", DateTime.UtcNow.AddDays(-1), "LOCAL-DEV")
            .Should().Be(SyncDecision.AlreadyCurrent);
    }

    [Fact]
    public void Decide_NullChange_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => _sut.Decide(null!, "a", null, "b"));
    }

    private static SyncChange Change(SyncChangeType type, DateTime timestamp) => new()
    {
        EntityType = "CollectionEntity",
        EntityId = 3,
        ChangeType = type,
        Timestamp = timestamp,
        NaturalKey = "Shared",
    };
}
