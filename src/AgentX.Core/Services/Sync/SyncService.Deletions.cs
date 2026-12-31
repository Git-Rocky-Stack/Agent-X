using System.Globalization;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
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

    // ---- Joining and the scope ----

    /// <summary>
    /// A computer joins when its folder or its key is set or changed. It keeps what it has: what
    /// others deleted before is not deleted here, and what was deleted here before is not sent.
    /// The highest ids tell its own items from those it receives afterwards.
    /// <para>
    /// A new scope works the same way for what it did not cover before: who deleted something there
    /// was told that only this computer is affected, and older deletions do not reach what is there.
    /// </para>
    /// </summary>
    private async Task RecordNewConfigurationAsync(SyncConfiguration? before, SyncConfiguration after)
    {
        var state = await LoadSyncStateAsync().ConfigureAwait(false);
        if (before is null
            || before.EncryptionKey != after.EncryptionKey
            || !string.Equals(FolderOf(before), FolderOf(after), StringComparison.OrdinalIgnoreCase))
        {
            await _db.Deletions
                .Where(d => d.IsLocal)
                .ExecuteUpdateAsync(row => row.SetProperty(d => d.IsLocal, false))
                .ConfigureAwait(false);
            state.JoinedAtUtc = DateTime.UtcNow;
            state.OwnIds = new Dictionary<string, long>
            {
                [DeletedKinds.Document] = await _db.Documents.MaxAsync(d => (long?)d.Id).ConfigureAwait(false) ?? 0,
                [DeletedKinds.Annotation] = await _db.Annotations.MaxAsync(a => (long?)a.Id).ConfigureAwait(false) ?? 0,
                [DeletedKinds.Collection] = await _db.Collections.MaxAsync(c => (long?)c.Id).ConfigureAwait(false) ?? 0,
                [DeletedKinds.Conversation] = await _db.Conversations.MaxAsync(c => (long?)c.Id).ConfigureAwait(false) ?? 0,
            };
            state.ScopeChangedAtUtc = null;
            state.EarlierSelection = null;
            state.KnowsDeletions = true;
        }
        else if (SelectedCollectionsOf(before) is { } selected
                 && !(SelectedCollectionsOf(after)?.IsSubsetOf(selected) ?? false))
        {
            var exported = WithParents(selected, await CollectionParentsAsync().ConfigureAwait(false));
            var untold = (await _db.Deletions.AsNoTracking().Where(d => d.IsLocal).ToListAsync().ConfigureAwait(false))
                .Where(d => !WasInScope(d, selected, exported))
                .Select(d => d.Id)
                .ToList();
            await _db.Deletions
                .Where(d => untold.Contains(d.Id))
                .ExecuteUpdateAsync(row => row.SetProperty(d => d.IsLocal, false))
                .ConfigureAwait(false);
            state.ScopeChangedAtUtc = DateTime.UtcNow;
            state.EarlierSelection = before.SelectedCollectionIds;
        }
        else
        {
            return;
        }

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

        return SelectedCollectionsOf(config) is not { } selected
            || await IsAnyInScopeAsync(selected, kind, ids, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Whether sync sends one of the items when only <paramref name="selected"/> is synced.</summary>
    private async Task<bool> IsAnyInScopeAsync(
        HashSet<long> selected, string kind, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        switch (kind)
        {
            case DeletedKinds.Document:
                return await _db.DocumentCollections
                    .AnyAsync(dc => ids.Contains(dc.DocumentId) && selected.Contains(dc.CollectionId), ct)
                    .ConfigureAwait(false);
            case DeletedKinds.Annotation:
                return await _db.Annotations
                    .AnyAsync(a => ids.Contains(a.Id) && _db.DocumentCollections.Any(dc =>
                        dc.DocumentId == a.DocumentId && selected.Contains(dc.CollectionId)), ct)
                    .ConfigureAwait(false);
            case DeletedKinds.Collection:
                return WithParents(selected, await CollectionParentsAsync(ct).ConfigureAwait(false)).Overlaps(ids);
            default:
                return false;
        }
    }

    private Task<Dictionary<long, long?>> CollectionParentsAsync(CancellationToken ct = default) =>
        _db.Collections.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.ParentCollectionId, ct);

    /// <summary>The collections chosen for sync, or null when everything is synced.</summary>
    private static HashSet<long>? SelectedCollectionsOf(SyncConfiguration config) =>
        config.SyncScope != SyncScope.SelectedCollections ? null : ParseSelection(config.SelectedCollectionIds);

    private static HashSet<long>? ParseSelection(string? collectionIds) =>
        string.IsNullOrWhiteSpace(collectionIds)
            ? null
            : collectionIds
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
        var deletions = await _db.Deletions
            .AsNoTracking()
            .Where(d => d.IsLocal && d.DeletedAt >= cutoff)
            .OrderBy(d => d.DeletedAt)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var here = new LocalItems(_db);
        var changes = new List<SyncChange>();
        foreach (var deletion in deletions)
        {
            if (selected is not null && !WasInScope(deletion, selected, exported!))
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
    }

    /// <summary>
    /// Whether a deleted item was synced with only <paramref name="selected"/> chosen. A deleted
    /// collection is no longer above the chosen ones, but it named those directly below it.
    /// </summary>
    private static bool WasInScope(DeletionEntity deletion, HashSet<long> selected, HashSet<long> exported)
    {
        var ids = (deletion.CollectionIds ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => long.Parse(id, CultureInfo.InvariantCulture))
            .ToList();
        return selected.Overlaps(ids) || (deletion.Kind == DeletedKinds.Collection && exported.Overlaps(ids));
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

        /// <summary>The collections chosen for sync here, or null when everything is synced.</summary>
        public required HashSet<long>? Selected { get; init; }

        /// <summary>Those chosen before <see cref="ScopeChangedAt"/>, or null.</summary>
        public required HashSet<long>? SelectedEarlier { get; init; }

        public required DateTime? ScopeChangedAt { get; init; }

        /// <summary>Whether the file of any document here was changed since it was imported.</summary>
        public required bool HasEarlierVersions { get; init; }

        /// <summary>The latest deletion of each item in the packages that are being read.</summary>
        public Dictionary<DeletionKey, DateTime> DeletedAt { get; } = [];

        /// <summary>The latest import or change of each item in the packages that are being read.</summary>
        public Dictionary<DeletionKey, DateTime> ChangedAt { get; } = [];

        /// <summary>The latest import of each document in the packages that are being read.</summary>
        public Dictionary<DeletionKey, DateTime> ImportedAt { get; } = [];
    }

    /// <summary>
    /// Looks through all packages of a pass first. An item that one of them brings and a later one
    /// deletes never appears here, and one that was deleted and imported again is left alone.
    /// </summary>
    private async Task<ImportPass> PrepareImportAsync(IEnumerable<SyncChangeSet> changeSets)
    {
        var state = await LoadSyncStateAsync().ConfigureAwait(false);
        var config = await GetConfigurationAsync().ConfigureAwait(false);
        var pass = new ImportPass
        {
            Here = new LocalItems(_db),
            JoinedAt = state.JoinedAtUtc,
            OwnIds = state.OwnIds ?? [],
            Selected = config is null ? null : SelectedCollectionsOf(config),
            SelectedEarlier = ParseSelection(state.EarlierSelection),
            ScopeChangedAt = state.ScopeChangedAtUtc,
            HasEarlierVersions = await _db.Documents.AnyAsync(d => d.EarlierHashes != null).ConfigureAwait(false),
        };

        foreach (var change in changeSets.SelectMany(set => set.Changes))
        {
            if (change.ChangeType != SyncChangeType.Deleted && change.EntityType == nameof(DocumentEntity))
            {
                var (keys, importedAt) = DocumentKeysOf(change);
                foreach (var key in keys)
                {
                    KeepLatest(pass.ChangedAt, key, change.Timestamp);
                    KeepLatest(pass.ImportedAt, key, importedAt);
                }
            }
            else if (DeletionKeyOf(change) is { } key)
            {
                KeepLatest(change.ChangeType == SyncChangeType.Deleted ? pass.DeletedAt : pass.ChangedAt, key, change.Timestamp);
            }
        }

        return pass;

        static void KeepLatest(Dictionary<DeletionKey, DateTime> times, DeletionKey key, DateTime time)
        {
            if (!times.TryGetValue(key, out var known) || known < time)
                times[key] = time;
        }
    }

    /// <summary>
    /// The keys under which the deletion of an arriving document is known, as this content and as
    /// the earlier version of another, and when it was imported.
    /// </summary>
    private static (IReadOnlyList<DeletionKey> Keys, DateTime ImportedAt) DocumentKeysOf(SyncChange change)
    {
        if (DeletionKeyOf(change) is not { } key || string.IsNullOrWhiteSpace(change.SerializedData))
            return ([], default);

        try
        {
            var document = Deserialize<DocumentEntity>(change);
            return string.IsNullOrWhiteSpace(document.ContentHash)
                ? ([key], document.ImportedAt)
                : ([key, new DeletionKey(DeletedKinds.Document, DeletionLog.DigestOf(
                    SyncNaturalKeys.ForEarlierVersion(document.ContentHash, document.FileName)))], document.ImportedAt);
        }
        catch (RejectedChangeException)
        {
            return ([], default); // unreadable data; applying the change reports it
        }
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
        if (change.EntityType == nameof(DocumentEntity))
        {
            foreach (var documentKey in DocumentKeysOf(change).Keys)
            {
                if (await DeletionTimeOfAsync(documentKey, context.Pass, ct).ConfigureAwait(false) >= change.Timestamp)
                    return true;
            }

            return false;
        }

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
        context.IgnoredDocuments.Contains(documentKey)
        || await DeletionTimeOfAsync(
            new DeletionKey(DeletedKinds.Document, DeletionLog.DigestOf(documentKey)), context.Pass, ct)
            .ConfigureAwait(false) is not null;

    /// <summary>
    /// Whether an annotation was deleted together with its document, which was imported again since.
    /// The import brings the document back, not the notes from before.
    /// </summary>
    private async Task<bool> WentWithItsDocumentAsync(
        SyncChange change, string documentKey, long documentId, ImportContext context, CancellationToken ct)
    {
        var key = new DeletionKey(DeletedKinds.Document, DeletionLog.DigestOf(documentKey));
        return await DeletionTimeOfAsync(key, context.Pass, ct).ConfigureAwait(false) is { } deletedAt
            && deletedAt >= change.Timestamp
            && await _db.Documents.AnyAsync(d => d.Id == documentId && d.ImportedAt > deletedAt, ct).ConfigureAwait(false);
    }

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
        var deletedAt = change.Timestamp;
        var outcome = ChangeOutcome.Unchanged;
        foreach (var id in await pass.Here.FindAsync(key, ct).ConfigureAwait(false))
        {
            if (!await IsSharedAsync(key.Kind, id, deletedAt, pass, ct).ConfigureAwait(false))
                continue;

            var isRemoved = false;
            if (key.Kind == DeletedKinds.Document
                && (pass.ImportedAt.GetValueOrDefault(key) > deletedAt
                    || await _db.Documents.AnyAsync(d => d.Id == id && d.ImportedAt > deletedAt, ct).ConfigureAwait(false)))
            {
                isRemoved = await RemoveNotesAsync(id, deletedAt, ct).ConfigureAwait(false);
            }
            else if (key.Kind == DeletedKinds.Conversation || !(pass.ChangedAt.GetValueOrDefault(key) > deletedAt))
            {
                isRemoved = await RemoveAsync(key.Kind, id, deletedAt, ct).ConfigureAwait(false);
            }

            if (isRemoved)
                outcome = ChangeOutcome.Applied;
            else if (outcome == ChangeOutcome.Unchanged)
                outcome = ChangeOutcome.KeptLocal;
        }

        if (key.Kind == DeletedKinds.Collection)
            context.CollectionIdsByKey = null; // the paths below it changed

        await RememberAsync(key, deletedAt, ct).ConfigureAwait(false);
        return outcome;
    }

    /// <summary>
    /// Whether a deletion made elsewhere may reach an item here. It may not reach what this computer
    /// had when it joined, nor what it does not share: with only some collections in the scope, that
    /// is everything else, except what sync itself brought. A conversation has no scope, but only
    /// copies without messages are ever deleted.
    /// </summary>
    private async Task<bool> IsSharedAsync(string kind, long id, DateTime deletedAt, ImportPass pass, CancellationToken ct)
    {
        if (deletedAt < pass.JoinedAt && id <= pass.OwnIds.GetValueOrDefault(kind))
            return false;

        var isOlderThanTheScope = deletedAt < pass.ScopeChangedAt;
        if (kind == DeletedKinds.Conversation
            || (pass.Selected is null && !(isOlderThanTheScope && pass.SelectedEarlier is not null)))
        {
            return true;
        }

        var isFromSync = kind switch
        {
            DeletedKinds.Document => _db.Documents.AnyAsync(d => d.Id == id && d.IsFromSync, ct),
            DeletedKinds.Annotation => _db.Annotations.AnyAsync(a => a.Id == id && a.IsFromSync, ct),
            _ => _db.Collections.AnyAsync(c => c.Id == id && c.IsFromSync, ct),
        };
        if (await isFromSync.ConfigureAwait(false))
            return true;

        return (pass.Selected is null || await IsAnyInScopeAsync(pass.Selected, kind, [id], ct).ConfigureAwait(false))
            && (!isOlderThanTheScope
                || pass.SelectedEarlier is null
                || await IsAnyInScopeAsync(pass.SelectedEarlier, kind, [id], ct).ConfigureAwait(false));
    }

    /// <summary>
    /// Removes the notes that a document had when it was deleted. It was imported again since, and
    /// stays with the notes made later.
    /// </summary>
    private async Task<bool> RemoveNotesAsync(long documentId, DateTime deletedAt, CancellationToken ct)
    {
        using var gate = _db.EnterDatabaseGate();
        var notes = await _db.Annotations
            .Where(a => a.DocumentId == documentId && a.UpdatedAt <= deletedAt)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        _db.RemoveRange(notes);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return notes.Count > 0;
    }

    /// <summary>
    /// Removes one item, unless it was changed or given a note after <paramref name="deletedAt"/>. A
    /// conversation stays as soon as it holds a message. Nothing it touches counts as changed here:
    /// a collection that lost a document or moved up must not win against its own deletion that follows.
    /// </summary>
    /// <returns>False when the item stays.</returns>
    private async Task<bool> RemoveAsync(string kind, long id, DateTime deletedAt, CancellationToken ct)
    {
        if (kind == DeletedKinds.Document)
            return await _documents.DeleteDocumentForSyncAsync(id, deletedAt).ConfigureAwait(false);

        // One gate from the question to the deletion: the person may be using the item right now
        using var gate = _db.EnterDatabaseGate();
        switch (kind)
        {
            case DeletedKinds.Annotation:
                {
                    if (await _db.Annotations.FirstOrDefaultAsync(a => a.Id == id, ct).ConfigureAwait(false) is not { } annotation)
                        return true;
                    if (annotation.UpdatedAt > deletedAt)
                        return false;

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
                        return true;
                    if (collection.UpdatedAt > deletedAt)
                        return false;

                    foreach (var child in collection.ChildCollections)
                        child.ParentCollectionId = collection.ParentCollectionId;
                    _db.Remove(collection);
                    break;
                }
            case DeletedKinds.Conversation:
                {
                    var conversation = await _db.Conversations.FirstOrDefaultAsync(c => c.Id == id, ct).ConfigureAwait(false);
                    if (conversation is null)
                        return true;
                    if (await _db.Messages.AnyAsync(m => m.ConversationId == id, ct).ConfigureAwait(false))
                        return false;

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
        return true;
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
                    // Under its content, and as what may be the earlier version of a document elsewhere
                    return [.. (await db.Documents
                            .AsNoTracking()
                            .Select(d => new { d.Id, d.ContentHash, d.FilePath, d.FileName })
                            .ToListAsync(ct).ConfigureAwait(false))
                        .SelectMany(d => new[]
                        {
                            (SyncNaturalKeys.ForDocument(d.ContentHash, d.FilePath, d.FileName), d.Id),
                            (SyncNaturalKeys.ForEarlierVersion(d.ContentHash, d.FileName), d.Id),
                        })];
                case DeletedKinds.Annotation:
                    return [.. (await (
                                from a in db.Annotations.AsNoTracking()
                                join d in db.Documents.AsNoTracking() on a.DocumentId equals d.Id
                                select new { a.Id, a.StartOffset, a.EndOffset, a.HighlightedText, d.ContentHash, d.EarlierHashes, d.FilePath, d.FileName })
                            .ToListAsync(ct).ConfigureAwait(false))
                        .SelectMany(a => DocumentVersions.EarlierHashesOf(a.EarlierHashes).Append(a.ContentHash).Select(hash => (
                            SyncNaturalKeys.ForAnnotation(
                                SyncNaturalKeys.ForDocument(hash, a.FilePath, a.FileName),
                                a.StartOffset, a.EndOffset, a.HighlightedText),
                            a.Id)))];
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
