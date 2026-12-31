namespace AgentX.Core.Data.Entities;

/// <summary>
/// Remembers that an item was deleted, so that Collaborative Sync can tell the other computers and
/// nothing brings the item back. It holds no name and no text of the item: whoever deletes a note
/// must not find it again in the record of its deletion.
/// </summary>
public class DeletionEntity
{
    /// <summary>Primary key.</summary>
    public long Id { get; set; }

    /// <summary>What was deleted; one of the values of <c>DeletedKinds</c>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>SHA-256 of the key by which sync recognizes the item on every computer.</summary>
    public string KeyDigest { get; set; } = string.Empty;

    /// <summary>UTC time of the deletion, on the computer where it was made.</summary>
    public DateTime DeletedAt { get; set; }

    /// <summary>
    /// Whether this computer tells the others: the item was deleted here, not by a sync package, and
    /// was in the scope of sync.
    /// </summary>
    public bool IsLocal { get; set; }

    /// <summary>
    /// The local ids of the collections it belonged to, separated by commas: with only some
    /// collections in the scope of sync, only their deletions are sent.
    /// </summary>
    public string? CollectionIds { get; set; }
}
