using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Processors;
using AgentX.Core.Services.Annotations;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Settings;
using AgentX.Core.Services.Sync;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services.Sync;

/// <summary>
/// Whatever a person deletes and sync carries leaves a record, so that the other computers can be
/// told and nothing brings it back. The record names nothing: only a digest of the item's key.
/// </summary>
public sealed class DeletionLogTests : IDisposable
{
    private static readonly DateTime Created = new(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc);

    private readonly TestDbContextFactory _store = new();
    private readonly AgentXDbContext _db;
    private readonly ILogger _log = new LoggerConfiguration().CreateLogger();

    public DeletionLogTests() => _db = _store.CreateContext();

    public void Dispose()
    {
        _db.Dispose();
        _store.Dispose();
    }

    private DocumentService Documents() =>
        new(_db, Array.Empty<IDocumentProcessor>(), Mock.Of<ISettingsService>(), _log);

    private async Task<DocumentEntity> AddDocumentAsync(string hash = "HASH-1", string name = "salary.txt")
    {
        var document = new DocumentEntity
        {
            FileName = name,
            FilePath = @"C:\private\" + name,
            FileType = "txt",
            ContentHash = hash,
            ImportedAt = Created,
            IndexingStatus = "indexed",
        };
        _db.Documents.Add(document);
        await _db.SaveChangesAsync();
        return document;
    }

    private async Task<AnnotationEntity> AddAnnotationAsync(long documentId, string text = "secret words", int start = 0)
    {
        var annotation = new AnnotationEntity
        {
            DocumentId = documentId,
            HighlightedText = text,
            StartOffset = start,
            EndOffset = start + text.Length,
            Color = "yellow",
            NoteText = "a private note",
            CreatedAt = Created,
            UpdatedAt = Created,
        };
        _db.Annotations.Add(annotation);
        await _db.SaveChangesAsync();
        return annotation;
    }

    private async Task<CollectionEntity> AddCollectionAsync(string name, long? parentId = null)
    {
        var collection = new CollectionEntity
        {
            Name = name,
            ParentCollectionId = parentId,
            CreatedAt = Created,
            UpdatedAt = Created,
        };
        _db.Collections.Add(collection);
        await _db.SaveChangesAsync();
        return collection;
    }

    private async Task<ConversationEntity> AddConversationAsync(string title, DateTime createdAt, long? parentId = null)
    {
        var conversation = new ConversationEntity
        {
            Title = title,
            ModelId = "m",
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
            ParentConversationId = parentId,
        };
        _db.Conversations.Add(conversation);
        await _db.SaveChangesAsync();
        return conversation;
    }

    private async Task<List<DeletionEntity>> RecordsAsync()
    {
        await using var fresh = _store.CreateContext();
        return await fresh.Deletions.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task DeletingADocument_LeavesOneRecordOfTheDocument_AndNoneOfItsNotes()
    {
        var document = await AddDocumentAsync();
        await AddAnnotationAsync(document.Id);
        var before = DateTime.UtcNow;

        await Documents().DeleteDocumentAsync(document.Id);

        var record = (await RecordsAsync()).Should().ContainSingle().Subject;
        record.Kind.Should().Be(DeletedKinds.Document);
        record.KeyDigest.Should().Be(DeletionLog.DigestOf("sha:HASH-1"));
        record.IsLocal.Should().BeTrue();
        record.DeletedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.UtcNow);
        record.CollectionIds.Should().BeNull();
    }

    [Fact]
    public async Task DeletingADocument_RemembersWhichCollectionsItWasIn()
    {
        var document = await AddDocumentAsync();
        var first = await AddCollectionAsync("first");
        var second = await AddCollectionAsync("second");
        await AddCollectionAsync("other");
        foreach (var collection in new[] { first, second })
        {
            _db.DocumentCollections.Add(new DocumentCollectionEntity
            {
                DocumentId = document.Id,
                CollectionId = collection.Id,
                AddedAt = Created,
            });
        }

        await _db.SaveChangesAsync();

        await Documents().DeleteDocumentAsync(document.Id);

        (await RecordsAsync()).Single().CollectionIds!.Split(',').Select(long.Parse)
            .Should().BeEquivalentTo([first.Id, second.Id]);
    }

    [Fact]
    public async Task DeletingAnAnnotation_LeavesARecordWithoutItsText()
    {
        var document = await AddDocumentAsync();
        var annotation = await AddAnnotationAsync(document.Id, "secret words", 7);

        await new AnnotationService(_db, _log).DeleteAnnotationAsync(annotation.Id);

        var record = (await RecordsAsync()).Should().ContainSingle().Subject;
        record.Kind.Should().Be(DeletedKinds.Annotation);
        record.KeyDigest.Should().Be(DeletionLog.DigestOf(
            SyncNaturalKeys.ForAnnotation("sha:HASH-1", 7, 7 + "secret words".Length, "secret words")));
        record.KeyDigest.Should().MatchRegex("^[0-9A-F]{64}$");
    }

    [Fact]
    public async Task DeletingAllAnnotationsOfADocument_RecordsEach()
    {
        var document = await AddDocumentAsync();
        await AddAnnotationAsync(document.Id, "one", 0);
        await AddAnnotationAsync(document.Id, "two", 10);

        await new AnnotationService(_db, _log).DeleteAnnotationsForDocumentAsync(document.Id);

        (await RecordsAsync()).Should().HaveCount(2).And.OnlyContain(r => r.Kind == DeletedKinds.Annotation);
    }

    [Fact]
    public async Task DeletingACollection_RecordsItsPath_AndTheSubCollectionsThatMovedUp()
    {
        var parent = await AddCollectionAsync("Work");
        var middle = await AddCollectionAsync("2026", parent.Id);
        var child = await AddCollectionAsync("Taxes", middle.Id);

        await new CollectionService(_db, _log).DeleteCollectionAsync(middle.Id);

        var record = (await RecordsAsync()).Should().ContainSingle().Subject;
        record.Kind.Should().Be(DeletedKinds.Collection);
        record.KeyDigest.Should().Be(DeletionLog.DigestOf(SyncNaturalKeys.ForCollectionPath(["Work", "2026"])));
        record.CollectionIds!.Split(',').Select(long.Parse).Should().BeEquivalentTo([middle.Id, child.Id]);
    }

    [Fact]
    public async Task DeletingAConversation_RecordsItsCreationTime_NotItsTitle()
    {
        var conversation = await AddConversationAsync("about my illness", Created);

        await new ConversationService(_db, _log).DeleteConversationAsync(conversation.Id);

        var record = (await RecordsAsync()).Should().ContainSingle().Subject;
        record.Kind.Should().Be(DeletedKinds.Conversation);
        record.KeyDigest.Should().Be(DeletionLog.DigestOf(SyncNaturalKeys.ForDeletedConversation(Created)));
    }

    [Fact]
    public async Task DeletingABranchWithItsBranches_RecordsEach()
    {
        var root = await AddConversationAsync("root", Created);
        var branch = await AddConversationAsync("branch", Created.AddHours(1), root.Id);
        await AddConversationAsync("twig", Created.AddHours(2), branch.Id);

        await new ConversationBranchService(_db, Mock.Of<IConversationService>(), _log).DeleteBranchAsync(branch.Id);

        (await RecordsAsync()).Select(r => r.KeyDigest).Should().BeEquivalentTo(
            new[] { Created.AddHours(1), Created.AddHours(2) }
                .Select(at => DeletionLog.DigestOf(SyncNaturalKeys.ForDeletedConversation(at))));
    }

    [Fact]
    public async Task ADeletionTheDatabaseRefuses_LeavesNoRecord()
    {
        var root = await AddConversationAsync("root", Created);
        var branch = await AddConversationAsync("branch", Created.AddHours(1), root.Id);
        await AddConversationAsync("twig", Created.AddHours(2), branch.Id);

        // Its own branch still refers to it
        var act = () => new ConversationBranchService(_store.CreateContext(), Mock.Of<IConversationService>(), _log)
            .DeleteBranchAsync(branch.Id, recursive: false);

        await act.Should().ThrowAsync<DbUpdateException>();
        (await RecordsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DeletingTheSameDocumentAgain_RenewsTheRecord()
    {
        await Documents().DeleteDocumentAsync((await AddDocumentAsync()).Id);
        var first = (await RecordsAsync()).Single();
        await Task.Delay(20);

        await Documents().DeleteDocumentAsync((await AddDocumentAsync()).Id);

        var second = (await RecordsAsync()).Should().ContainSingle().Subject;
        second.DeletedAt.Should().BeAfter(first.DeletedAt);
    }

    [Fact]
    public async Task ARecord_HoldsNoNameAndNoTextOfWhatWasDeleted()
    {
        var document = await AddDocumentAsync();
        var annotation = await AddAnnotationAsync(document.Id);
        var collection = await AddCollectionAsync("Divorce");
        var conversation = await AddConversationAsync("about my illness", Created);

        await new AnnotationService(_db, _log).DeleteAnnotationAsync(annotation.Id);
        await Documents().DeleteDocumentAsync(document.Id);
        await new CollectionService(_db, _log).DeleteCollectionAsync(collection.Id);
        await new ConversationService(_db, _log).DeleteConversationAsync(conversation.Id);

        var records = await RecordsAsync();
        records.Should().HaveCount(4);
        var stored = System.Text.Json.JsonSerializer.Serialize(records);
        foreach (var text in new[] { "salary", "private", "secret", "Divorce", "illness", "HASH-1" })
        {
            stored.Should().NotContain(text);
        }
    }
}
