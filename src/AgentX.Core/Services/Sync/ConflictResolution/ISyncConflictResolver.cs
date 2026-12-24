using AgentX.Core.Services.Sync.Models;

namespace AgentX.Core.Services.Sync.ConflictResolution;

/// <summary>
/// Decides which side of a sync conflict stands. Conflicts are settled by last writer wins: an incoming change is applied only when it is
/// newer than the local copy of the same entity, compared by modification timestamp, with a
/// deterministic device-id tie-break so both installations converge on the same version.
/// No wall-clock "last sync" baseline is involved, so the decision survives restarts and is
/// independent of when each side happened to export or import.
/// </summary>
public interface ISyncConflictResolver
{
    /// <summary>
    /// Decides what to do with one incoming change given the local copy's modification
    /// timestamp.
    /// </summary>
    /// <param name="remoteChange">The incoming change (its <see cref="SyncChange.Timestamp"/> is the remote modification time).</param>
    /// <param name="remoteDeviceId">Device that produced the change.</param>
    /// <param name="localModifiedAt">
    /// Modification timestamp of the matching local entity, or <see langword="null"/> when the
    /// entity does not exist locally.
    /// </param>
    /// <param name="localDeviceId">This installation's device id.</param>
    /// <returns>The last-writer-wins decision.</returns>
    SyncDecision Decide(
        SyncChange remoteChange,
        string remoteDeviceId,
        DateTime? localModifiedAt,
        string localDeviceId);
}
