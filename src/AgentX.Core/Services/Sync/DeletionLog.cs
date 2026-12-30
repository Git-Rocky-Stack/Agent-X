using System.Security.Cryptography;
using System.Text;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace AgentX.Core.Services.Sync;

/// <summary>
/// What a deletion can concern. The value is also the entity type of the change in a sync package.
/// Versions 2.3.0 to 2.5.1 do not know these types and leave such a change alone, which is wanted:
/// they would keep the searchable text of a deleted document, and delete a conversation together
/// with messages that exist nowhere else.
/// </summary>
public static class DeletedKinds
{
    public const string Document = "DeletedDocument";
    public const string Annotation = "DeletedAnnotation";
    public const string Collection = "DeletedCollection";
    public const string Conversation = "DeletedConversation";
}

/// <summary>
/// Records deletions in the table <c>deletions</c>. The Stage methods only add to the context:
/// the caller saves them together with the deletion, so that neither exists without the other.
/// </summary>
internal static class DeletionLog
{
    /// <summary>The form in which the key of a deleted item is stored and sent.</summary>
    public static string DigestOf(string naturalKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(naturalKey)));

    public static Task<DeletionEntity?> FindAsync(
        AgentXDbContext db, string kind, string keyDigest, CancellationToken ct = default) =>
        db.Deletions.AsNoTracking().FirstOrDefaultAsync(d => d.Kind == kind && d.KeyDigest == keyDigest, ct);

    public static async Task StageDocumentAsync(
        AgentXDbContext db, DocumentEntity document, CancellationToken ct = default)
    {
        var key = SyncNaturalKeys.ForDocument(document.ContentHash, document.FilePath, document.FileName);
        var collections = await CollectionsOfAsync(db, [document.Id], ct).ConfigureAwait(false);
        await StageAsync(
            db, DeletedKinds.Document, DigestOf(key), DateTime.UtcNow, isLocal: true, collections[document.Id], ct)
            .ConfigureAwait(false);
    }

    public static async Task StageAnnotationsAsync(
        AgentXDbContext db,
        IReadOnlyCollection<AnnotationEntity> annotations,
        CancellationToken ct = default)
    {
        var documentIds = annotations.Select(a => a.DocumentId).Distinct().ToList();
        var documents = await db.Documents
            .AsNoTracking()
            .Where(d => documentIds.Contains(d.Id))
            .Select(d => new { d.Id, d.ContentHash, d.FilePath, d.FileName })
            .ToDictionaryAsync(d => d.Id, ct)
            .ConfigureAwait(false);
        var collections = await CollectionsOfAsync(db, documentIds, ct).ConfigureAwait(false);

        foreach (var annotation in annotations)
        {
            if (!documents.TryGetValue(annotation.DocumentId, out var document))
            {
                continue;
            }

            var key = SyncNaturalKeys.ForAnnotation(
                SyncNaturalKeys.ForDocument(document.ContentHash, document.FilePath, document.FileName),
                annotation.StartOffset, annotation.EndOffset, annotation.HighlightedText);
            await StageAsync(
                db, DeletedKinds.Annotation, DigestOf(key), DateTime.UtcNow, isLocal: true, collections[document.Id], ct)
                .ConfigureAwait(false);
        }
    }

    public static async Task StageCollectionAsync(
        AgentXDbContext db, CollectionEntity collection, CancellationToken ct = default)
    {
        var rows = await db.Collections
            .AsNoTracking()
            .Select(c => new { c.Id, c.Name, c.ParentCollectionId })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var keys = SyncNaturalKeys.CollectionKeysById(
            rows.Select(c => (c.Id, c.Name, ParentId: c.ParentCollectionId)).ToList());
        if (!keys.TryGetValue(collection.Id, out var key))
        {
            return;
        }

        // Whoever syncs a sub-collection has its parent on the other computers too
        var ids = rows.Where(c => c.ParentCollectionId == collection.Id).Select(c => c.Id).Prepend(collection.Id);
        await StageAsync(db, DeletedKinds.Collection, DigestOf(key), DateTime.UtcNow, isLocal: true, ids, ct)
            .ConfigureAwait(false);
    }

    public static Task StageConversationAsync(
        AgentXDbContext db, ConversationEntity conversation, CancellationToken ct = default) =>
        StageAsync(
            db,
            DeletedKinds.Conversation,
            DigestOf(SyncNaturalKeys.ForDeletedConversation(conversation.CreatedAt)),
            DateTime.UtcNow,
            isLocal: true,
            [],
            ct);

    /// <summary>Adds the record, or renews an older one of the same item.</summary>
    /// <param name="db">The context to stage it in.</param>
    /// <param name="kind">One of <see cref="DeletedKinds"/>.</param>
    /// <param name="keyDigest">The <see cref="DigestOf"/> its key.</param>
    /// <param name="deletedAt">When it was deleted, on the computer where that happened.</param>
    /// <param name="isLocal">Whether that was this computer, which then tells the others.</param>
    /// <param name="collectionIds">The collections it belonged to here.</param>
    /// <param name="ct">Cancellation token.</param>
    public static async Task StageAsync(
        AgentXDbContext db,
        string kind,
        string keyDigest,
        DateTime deletedAt,
        bool isLocal,
        IEnumerable<long> collectionIds,
        CancellationToken ct = default)
    {
        var row = db.Deletions.Local.FirstOrDefault(d => d.Kind == kind && d.KeyDigest == keyDigest)
            ?? await db.Deletions.FirstOrDefaultAsync(d => d.Kind == kind && d.KeyDigest == keyDigest, ct).ConfigureAwait(false);
        if (row is null)
        {
            row = new DeletionEntity { Kind = kind, KeyDigest = keyDigest };
            db.Deletions.Add(row);
        }
        else if (row.DeletedAt >= deletedAt)
        {
            return;
        }

        row.DeletedAt = deletedAt;
        row.IsLocal = isLocal;
        row.CollectionIds = string.Join(',', collectionIds) is { Length: > 0 } ids ? ids : null;
    }

    private static async Task<ILookup<long, long>> CollectionsOfAsync(
        AgentXDbContext db, IReadOnlyCollection<long> documentIds, CancellationToken ct) =>
        (await db.DocumentCollections
            .AsNoTracking()
            .Where(dc => documentIds.Contains(dc.DocumentId))
            .Select(dc => new { dc.DocumentId, dc.CollectionId })
            .ToListAsync(ct)
            .ConfigureAwait(false))
        .ToLookup(dc => dc.DocumentId, dc => dc.CollectionId);
}
