using System.Globalization;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Sync.Models;
using Microsoft.EntityFrameworkCore;

namespace AgentX.Core.Services.Sync;

/// <summary>
/// Deletions in Collaborative Sync. A package names a deleted item only by the digest of its key
/// (see <see cref="DeletionLog"/>), so the receiving side compares digests of what it has.
/// <para>
/// The later action wins: a deletion takes effect unless the item was imported, changed or given a
/// note after it, and an item that arrives is ignored when it is not newer than its deletion. Each
/// deletion is weighed once per computer and then remembered, whatever came of it. Conversations
/// differ, because their messages are not synced: elsewhere only copies without messages are
/// deleted, and a deleted conversation never returns.
/// </para>
/// </summary>
public sealed partial class SyncService
{
    /// <summary>
    /// On a document that was deleted and is here again: when it was deleted. Whoever reads this
    /// before the deletion itself then knows that the deletion is settled.
    /// </summary>
    private const string EarlierDeletionReference = "DeletedAt";

    private readonly record struct DeletionKey(string Kind, string Digest);

    // ---- Joining ----

    /// <summary>
    /// A computer joins when its folder or its key is set or changed. It keeps what it has: what
    /// others deleted before is not deleted here, and what was deleted here before is not sent.
    /// The highest ids tell its own items from those it receives afterwards.
    /// </summary>
    private async Task RecordJoiningAsync(SyncConfiguration? before, SyncConfiguration after)
    {
        if (before is not null
            && before.EncryptionKey == after.EncryptionKey
            && string.Equals(FolderOf(before), FolderOf(after), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var state = await LoadSyncStateAsync().ConfigureAwait(false);
        state.JoinedAtUtc = DateTime.UtcNow;
        state.OwnIds = new Dictionary<string, long>
        {
            [DeletedKinds.Document] = await _db.Documents.MaxAsync(d => (long?)d.Id).ConfigureAwait(false) ?? 0,
            [DeletedKinds.Annotation] = await _db.Annotations.MaxAsync(a => (long?)a.Id).ConfigureAwait(false) ?? 0,
            [DeletedKinds.Collection] = await _db.Collections.MaxAsync(c => (long?)c.Id).ConfigureAwait(false) ?? 0,
            [DeletedKinds.Conversation] = await _db.Conversations.MaxAsync(c => (long?)c.Id).ConfigureAwait(false) ?? 0,
        };
        await SaveSyncStateAsync(state).ConfigureAwait(false);

        static string FolderOf(SyncConfiguration config) =>
            (config.SyncFolderPath ?? string.Empty).Trim().TrimEnd('\\', '/');
    }

    // ---- Sending ----

    /// <inheritdoc />
    public async Task<bool> DeletionReachesOthersAsync(string kind, IReadOnlyCollection<long> ids)
    {
        if (await GetConfigurationAsync().ConfigureAwait(false) is not { } config)
        {
            return false;
        }

        if (SelectedCollectionsOf(config) is not { } selected)
        {
            return true;
        }

        switch (kind)
        {
            case DeletedKinds.Document:
                return await _db.DocumentCollections
                    .AnyAsync(dc => ids.Contains(dc.DocumentId) && selected.Contains(dc.CollectionId))
                    .ConfigureAwait(false);
            case DeletedKinds.Annotation:
                return await _db.Annotations
                    .AnyAsync(a => ids.Contains(a.Id) && _db.DocumentCollections.Any(dc =>
                        dc.DocumentId == a.DocumentId && selected.Contains(dc.CollectionId)))
                    .ConfigureAwait(false);
            case DeletedKinds.Collection:
                var parents = await _db.Collections
                    .AsNoTracking()
                    .ToDictionaryAsync(c => c.Id, c => c.ParentCollectionId)
                    .ConfigureAwait(false);
                return WithParents(selected, parents).Overlaps(ids);
            default:
                return false;
        }
    }

    /// <summary>The collections chosen for sync, or null when everything is synced.</summary>
    private static HashSet<long>? SelectedCollectionsOf(SyncConfiguration config) =>
        config.SyncScope != SyncScope.SelectedCollections || string.IsNullOrWhiteSpace(config.SelectedCollectionIds)
            ? null
            : config.SelectedCollectionIds
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => long.TryParse(s, out var id) ? id : -1L)
                .Where(id => id > 0)
                .ToHashSet();

    /// <summary>Those of the collections that exist, and every collection above them.</summary>
    private static HashSet<long> WithParents(IEnumerable<long> ids, Dictionary<long, long?> parents)
    {
        var all = new HashSet<long>();
        foreach (var id in ids)
        {
            var current = (long?)id;
            while (current is { } node && parents.ContainsKey(node) && all.Add(node))
                current = parents[node];
        }

        return all;
    }

    /// <summary>
    /// The deletions made on this computer since <paramref name="cutoff"/>. An item that is here
    /// again, or of which another copy is here, is not deleted.
    /// </summary>
    /// <param name="cutoff">The time of the last export.</param>
    /// <param name="selected">The collections chosen for sync, or null when everything is synced.</param>
    /// <param name="exported">Those and the ones above them, which are sent without what is filed in them.</param>
    /// <param name="ct">Cancellation token.</param>
    private async Task<List<SyncChange>> CollectDeletionsAsync(
        DateTime cutoff, HashSet<long>? selected, HashSet<long>? exported, CancellationToken ct)
    {
        var joinedAt = (await LoadSyncStateAsync().ConfigureAwait(false)).JoinedAtUtc;
        var from = joinedAt > cutoff ? joinedAt.Value : cutoff;
        var deletions = await _db.Deletions
            .AsNoTracking()
            .Where(d => d.IsLocal && d.DeletedAt >= from)
            .OrderBy(d => d.DeletedAt)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var here = new LocalItems(_db);
        var changes = new List<SyncChange>();
        foreach (var deletion in deletions)
        {
            if (selected is not null && !IsInScope(deletion))
            {
                continue;
            }

            if ((await here.FindAsync(new DeletionKey(deletion.Kind, deletion.KeyDigest), ct).ConfigureAwait(false)).Count > 0)
            {
                continue;
            }

            changes.Add(new SyncChange
            {
                EntityType = deletion.Kind,
                EntityId = deletion.Id,
                ChangeType = SyncChangeType.Deleted,
                Timestamp = deletion.DeletedAt,
                NaturalKey = deletion.KeyDigest,
            });
        }

        return changes;

        // A deleted collection is no longer above the chosen ones, but it named those directly below it
        bool IsInScope(DeletionEntity deletion)
        {
            var ids = (deletion.CollectionIds ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(id => long.Parse(id, CultureInfo.InvariantCulture))
                .ToList();
            return selected.Overlaps(ids) || (deletion.Kind == DeletedKinds.Collection && exported!.Overlaps(ids));
        }
    }

    /// <summary>When the documents that were ever deleted were deleted, by the digest of their key.</summary>
    private Task<Dictionary<string, DateTime>> DocumentDeletionTimesAsync(CancellationToken ct) =>
        _db.Deletions
            .AsNoTracking()
            .Where(d => d.Kind == DeletedKinds.Document)
            .ToDictionaryAsync(d => d.KeyDigest, d => d.DeletedAt, ct);

    // ---- Receiving ----

    /// <summary>What one import knows before it applies the first change.</summary>
    private sealed class ImportPass
    {
        public required LocalItems Here { get; init; }

        public required DateTime? JoinedAt { get; init; }

        public required IReadOnlyDictionary<string, long> OwnIds { get; init; }

        /// <summary>The latest deletion of each item in the packages that are being read.</summary>
        public Dictionary<DeletionKey, DateTime> DeletedAt { get; } = [];

        /// <summary>The latest import or change of each item in the packages that are being read.</summary>
        public Dictionary<DeletionKey, DateTime> ChangedAt { get; } = [];
    }

    /// <summary>
    /// Looks through all packages of a pass first. An item that one of them brings and a later one
    /// deletes never appears here, and one that was deleted and imported again is left alone.
    /// </summary>
    private async Task<ImportPass> PrepareImportAsync(IEnumerable<SyncChangeSet> changeSets)
    {
        var state = await LoadSyncStateAsync().ConfigureAwait(false);
        var pass = new ImportPass
        {
            Here = new LocalItems(_db),
            JoinedAt = state.JoinedAtUtc,
            OwnIds = state.OwnIds ?? [],
        };

        foreach (var change in changeSets.SelectMany(set => set.Changes))
        {
            if (DeletionKeyOf(change) is { } key)
            {
                var times = change.ChangeType == SyncChangeType.Deleted ? pass.DeletedAt : pass.ChangedAt;
                if (!times.TryGetValue(key, out var known) || known < change.Timestamp)
                {
                    times[key] = change.Timestamp;
                }
            }
        }

        return pass;
    }

    /// <summary>The key under which the deletion of a changed item is known; null for what has none.</summary>
    private static DeletionKey? DeletionKeyOf(SyncChange change)
    {
        if (change.ChangeType == SyncChangeType.Deleted)
        {
            return string.IsNullOrWhiteSpace(change.NaturalKey)
                ? null
                : new DeletionKey(change.EntityType, change.NaturalKey);
        }

        try
        {
            switch (change.EntityType)
            {
                case nameof(DocumentEntity):
                    return KeyFor(DeletedKinds.Document, change.NaturalKey ?? KeyFromPayload<DocumentEntity>(
                        change, d => SyncNaturalKeys.ForDocument(d.ContentHash, d.FilePath, d.FileName)));
                case nameof(CollectionEntity):
                    return KeyFor(DeletedKinds.Collection, change.NaturalKey ?? KeyFromPayload<CollectionEntity>(
                        change, c => SyncNaturalKeys.ForCollectionPath([c.Name])));
                case nameof(AnnotationEntity):
                    return KeyFor(DeletedKinds.Annotation, change.NaturalKey);
                case nameof(ConversationEntity):
                    var key = change.NaturalKey ?? KeyFromPayload<ConversationEntity>(
                        change, c => SyncNaturalKeys.ForConversation(c.CreatedAt, c.Title));
                    return SyncNaturalKeys.TryParseConversation(key, out var createdAt, out _)
                        ? KeyFor(DeletedKinds.Conversation, SyncNaturalKeys.ForDeletedConversation(createdAt))
                        : null;
                default:
                    return null;
            }
        }
        catch (RejectedChangeException)
        {
            return null; // unreadable data; applying the change reports it
        }

        static DeletionKey? KeyFor(string kind, string? naturalKey) =>
            string.IsNullOrEmpty(naturalKey) ? null : new DeletionKey(kind, DeletionLog.DigestOf(naturalKey));
    }

    /// <summary>When the item was last deleted, as far as this computer or the packages being read know.</summary>
    private async Task<DateTime?> DeletionTimeOfAsync(DeletionKey key, ImportPass pass, CancellationToken ct)
    {
        var remembered = (await DeletionLog.FindAsync(_db, key.Kind, key.Digest, ct).ConfigureAwait(false))?.DeletedAt;
        return pass.DeletedAt.TryGetValue(key, out var incoming) && !(remembered >= incoming) ? incoming : remembered;
    }

    /// <summary>Whether an item that arrives was deleted since, and must not come back.</summary>
    private async Task<bool> WasDeletedAsync(SyncChange change, ImportContext context, CancellationToken ct)
    {
        if (DeletionKeyOf(change) is not { } key)
        {
            return false;
        }

        if (await DeletionTimeOfAsync(key, context.Pass, ct).ConfigureAwait(false) is { } deletedAt
            && (key.Kind == DeletedKinds.Conversation || deletedAt >= change.Timestamp))
        {
            return true;
        }

        return key.Kind == DeletedKinds.Collection
            && await WasParentDeletedAsync(change, context, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The sub-collections of a deleted collection moved up. Who has not heard of it still sends
    /// them under their old path, which would bring the deleted collection back above them.
    /// </summary>
    private async Task<bool> WasParentDeletedAsync(SyncChange change, ImportContext context, CancellationToken ct)
    {
        var here = await GetCollectionIndexAsync(context, ct).ConfigureAwait(false);
        for (var path = change.NaturalKey is null ? null : SyncNaturalKeys.ParentCollectionKey(change.NaturalKey);
             path is not null && !here.ContainsKey(path);
             path = SyncNaturalKeys.ParentCollectionKey(path))
        {
            var key = new DeletionKey(DeletedKinds.Collection, DeletionLog.DigestOf(path));
            if (await DeletionTimeOfAsync(key, context.Pass, ct).ConfigureAwait(false) >= change.Timestamp)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the document of an annotation is missing because it was deleted.</summary>
    private async Task<bool> WasDocumentDeletedAsync(string documentKey, ImportContext context, CancellationToken ct) =>
        await DeletionTimeOfAsync(
            new DeletionKey(DeletedKinds.Document, DeletionLog.DigestOf(documentKey)), context.Pass, ct)
            .ConfigureAwait(false) is not null;

    /// <summary>Takes note of a deletion that the sender of a document knows to be settled.</summary>
    private async Task RememberEarlierDeletionAsync(SyncChange change, CancellationToken ct)
    {
        if (change.EntityType == nameof(DocumentEntity)
            && change.References is { } references
            && references.TryGetValue(EarlierDeletionReference, out var text)
            && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var deletedAt)
            && DeletionKeyOf(change) is { } key)
        {
            await RememberAsync(key, deletedAt, ct).ConfigureAwait(false);
        }
    }

    private async Task RememberAsync(DeletionKey key, DateTime deletedAt, CancellationToken ct)
    {
        using var gate = _db.EnterDatabaseGate();
        await DeletionLog.StageAsync(_db, key.Kind, key.Digest, deletedAt, isLocal: false, [], ct).ConfigureAwait(false);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes what another computer deleted. The deletion is remembered last: if one item cannot
    /// be removed, the package is read again and the deletion weighed anew.
    /// </summary>
    private async Task<ChangeOutcome> ApplyDeletionAsync(SyncChange change, ImportContext context, CancellationToken ct)
    {
        if (DeletionKeyOf(change) is not { } key)
            throw new RejectedChangeException("the deletion does not identify the entity by natural key");

        if (!LocalItems.Knows(key.Kind))
            return ChangeOutcome.Unchanged;

        var remembered = await DeletionLog.FindAsync(_db, key.Kind, key.Digest, ct).ConfigureAwait(false);
        if (remembered?.DeletedAt >= change.Timestamp)
            return ChangeOutcome.Unchanged;

        var pass = context.Pass;
        var returnedSince = key.Kind != DeletedKinds.Conversation
            && pass.ChangedAt.TryGetValue(key, out var changedAt)
            && changedAt > change.Timestamp;
        var outcome = ChangeOutcome.Unchanged;
        if (!returnedSince)
        {
            foreach (var id in await pass.Here.FindAsync(key, ct).ConfigureAwait(false))
            {
                if (change.Timestamp < pass.JoinedAt && id <= pass.OwnIds.GetValueOrDefault(key.Kind))
                    continue;

                if (await WasUsedAfterAsync(key.Kind, id, change.Timestamp, ct).ConfigureAwait(false))
                {
                    if (outcome == ChangeOutcome.Unchanged)
                        outcome = ChangeOutcome.KeptLocal;
                    continue;
                }

                await RemoveAsync(key.Kind, id, ct).ConfigureAwait(false);
                outcome = ChangeOutcome.Applied;
            }

            if (key.Kind == DeletedKinds.Collection)
                context.CollectionIdsByKey = null; // the paths below it changed
        }

        await RememberAsync(key, change.Timestamp, ct).ConfigureAwait(false);
        return outcome;
    }

    /// <summary>
    /// Whether the item was imported, changed or given a note after <paramref name="deletedAt"/>.
    /// A conversation counts as used as soon as it holds a message.
    /// </summary>
    private async Task<bool> WasUsedAfterAsync(string kind, long id, DateTime deletedAt, CancellationToken ct) => kind switch
    {
        DeletedKinds.Document =>
            await _db.Documents.AnyAsync(d => d.Id == id && d.ImportedAt > deletedAt, ct).ConfigureAwait(false)
            || await _db.Annotations.AnyAsync(a => a.DocumentId == id && a.UpdatedAt > deletedAt, ct).ConfigureAwait(false),
        DeletedKinds.Annotation =>
            await _db.Annotations.AnyAsync(a => a.Id == id && a.UpdatedAt > deletedAt, ct).ConfigureAwait(false),
        DeletedKinds.Collection =>
            await _db.Collections.AnyAsync(c => c.Id == id && c.UpdatedAt > deletedAt, ct).ConfigureAwait(false),
        _ => await _db.Messages.AnyAsync(m => m.ConversationId == id, ct).ConfigureAwait(false),
    };

    /// <summary>
    /// Removes one item. Nothing it touches counts as changed here: a collection that lost a
    /// document or moved up must not win against its own deletion that follows.
    /// </summary>
    private async Task RemoveAsync(string kind, long id, CancellationToken ct)
    {
        if (kind == DeletedKinds.Document)
        {
            await _documents.DeleteDocumentForSyncAsync(id).ConfigureAwait(false);
            return;
        }

        using var gate = _db.EnterDatabaseGate();
        switch (kind)
        {
            case DeletedKinds.Annotation:
                {
                    if (await _db.Annotations.FirstOrDefaultAsync(a => a.Id == id, ct).ConfigureAwait(false) is { } annotation)
                        _db.Remove(annotation);
                    break;
                }
            case DeletedKinds.Collection:
                {
                    var collection = await _db.Collections
                        .Include(c => c.ChildCollections)
                        .Include(c => c.DocumentCollections)
                        .FirstOrDefaultAsync(c => c.Id == id, ct)
                        .ConfigureAwait(false);
                    if (collection is null)
                        return;

                    foreach (var child in collection.ChildCollections)
                        child.ParentCollectionId = collection.ParentCollectionId;
                    _db.Remove(collection);
                    break;
                }
            case DeletedKinds.Conversation:
                {
                    var conversation = await _db.Conversations.FirstOrDefaultAsync(c => c.Id == id, ct).ConfigureAwait(false);
                    if (conversation is null)
                        return;

                    // Without messages it has no branch point, so its branches only move up
                    foreach (var branch in await _db.Conversations
                                 .Where(c => c.ParentConversationId == id).ToListAsync(ct).ConfigureAwait(false))
                    {
                        branch.ParentConversationId = conversation.ParentConversationId;
                    }

                    _db.Remove(conversation);
                    break;
                }
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds what is here by the digest of its key. The digests of a kind are computed on first
    /// use and kept for the pass, except those of collections, whose paths change with a deletion.
    /// </summary>
    private sealed class LocalItems(AgentXDbContext db)
    {
        private readonly Dictionary<string, ILookup<string, long>> _loaded = [];
        private readonly List<(DeletionKey Key, long Id)> _added = [];

        public static bool Knows(string kind) =>
            kind is DeletedKinds.Document or DeletedKinds.Annotation or DeletedKinds.Collection or DeletedKinds.Conversation;

        /// <summary>Reports an item that the pass itself inserted.</summary>
        public void Add(string kind, string naturalKey, long id) =>
            _added.Add((new DeletionKey(kind, DeletionLog.DigestOf(naturalKey)), id));

        public async Task<IReadOnlyList<long>> FindAsync(DeletionKey key, CancellationToken ct)
        {
            if (key.Kind == DeletedKinds.Collection || !_loaded.TryGetValue(key.Kind, out var ids))
            {
                ids = (await LoadAsync(key.Kind, ct).ConfigureAwait(false))
                    .ToLookup(item => DeletionLog.DigestOf(item.NaturalKey), item => item.Id);
                _loaded[key.Kind] = ids;
                _added.RemoveAll(item => item.Key.Kind == key.Kind); // read with the others
            }

            return [.. ids[key.Digest], .. _added.Where(item => item.Key == key).Select(item => item.Id)];
        }

        private async Task<IReadOnlyList<(string NaturalKey, long Id)>> LoadAsync(string kind, CancellationToken ct)
        {
            switch (kind)
            {
                case DeletedKinds.Document:
                    return (await db.Documents
                            .AsNoTracking()
                            .Select(d => new { d.Id, d.ContentHash, d.FilePath, d.FileName })
                            .ToListAsync(ct).ConfigureAwait(false))
                        .ConvertAll(d => (SyncNaturalKeys.ForDocument(d.ContentHash, d.FilePath, d.FileName), d.Id));
                case DeletedKinds.Annotation:
                    return (await (
                                from a in db.Annotations.AsNoTracking()
                                join d in db.Documents.AsNoTracking() on a.DocumentId equals d.Id
                                select new { a.Id, a.StartOffset, a.EndOffset, a.HighlightedText, d.ContentHash, d.FilePath, d.FileName })
                            .ToListAsync(ct).ConfigureAwait(false))
                        .ConvertAll(a => (
                            SyncNaturalKeys.ForAnnotation(
                                SyncNaturalKeys.ForDocument(a.ContentHash, a.FilePath, a.FileName),
                                a.StartOffset, a.EndOffset, a.HighlightedText),
                            a.Id));
                case DeletedKinds.Collection:
                    var collections = await db.Collections
                        .AsNoTracking()
                        .Select(c => new { c.Id, c.Name, c.ParentCollectionId })
                        .ToListAsync(ct).ConfigureAwait(false);
                    return [.. SyncNaturalKeys
                        .CollectionKeysById(collections.ConvertAll(c => (c.Id, c.Name, ParentId: c.ParentCollectionId)))
                        .Select(pair => (pair.Value, pair.Key))];
                case DeletedKinds.Conversation:
                    return (await db.Conversations
                            .AsNoTracking()
                            .Select(c => new { c.Id, c.CreatedAt })
                            .ToListAsync(ct).ConfigureAwait(false))
                        .ConvertAll(c => (SyncNaturalKeys.ForDeletedConversation(c.CreatedAt), c.Id));
                default:
                    return [];
            }
        }
    }
}
