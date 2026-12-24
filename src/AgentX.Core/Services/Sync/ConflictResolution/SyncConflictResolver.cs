using AgentX.Core.Services.Sync.Models;

namespace AgentX.Core.Services.Sync.ConflictResolution;

/// <summary>
/// Production implementation of <see cref="ISyncConflictResolver"/>.
/// Settles conflicts by last writer wins: the incoming change is applied only when its
/// modification timestamp is newer than the local copy's; on an exact tie the change from the
/// device with the ordinally greater device id wins, so two installations that edited the same
/// entity at the same instant still converge on one version.
/// </summary>
public sealed class SyncConflictResolver : ISyncConflictResolver
{
    /// <inheritdoc />
    public SyncDecision Decide(
        SyncChange remoteChange,
        string remoteDeviceId,
        DateTime? localModifiedAt,
        string localDeviceId)
    {
        ArgumentNullException.ThrowIfNull(remoteChange);

        // Loop-back guard: a change this installation produced is already reflected locally.
        if (string.Equals(remoteDeviceId, localDeviceId, StringComparison.OrdinalIgnoreCase))
            return SyncDecision.AlreadyCurrent;

        if (localModifiedAt is null)
        {
            // Nothing local to compare against: a new entity is inserted, and a deletion of
            // something that is not here has nothing left to do.
            return remoteChange.ChangeType == SyncChangeType.Deleted
                ? SyncDecision.AlreadyCurrent
                : SyncDecision.ApplyRemote;
        }

        var remoteTicks = UtcTicks(remoteChange.Timestamp);
        var localTicks = UtcTicks(localModifiedAt.Value);

        if (remoteTicks > localTicks)
            return SyncDecision.ApplyRemote;

        if (remoteTicks < localTicks)
            return SyncDecision.KeepLocal;

        // Exact tie: usually the same version echoed back. Pick deterministically so that a
        // genuine simultaneous edit still converges: the greater device id wins on both sides.
        return string.CompareOrdinal(remoteDeviceId ?? string.Empty, localDeviceId ?? string.Empty) > 0
            ? SyncDecision.ApplyRemote
            : SyncDecision.AlreadyCurrent;
    }

    /// <summary>
    /// Timestamps are UTC by convention (the database stores them without a kind); a value that
    /// deserialized as local time is converted so both sides compare on the same clock.
    /// </summary>
    private static long UtcTicks(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime().Ticks : value.Ticks;
}
