using System.Text;
using System.Text.Json.Nodes;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Data.VectorDb;
using AgentX.Core.Documents;
using AgentX.Core.Documents.Models;
using AgentX.Core.Search;
using AgentX.Core.Services.Annotations;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Settings;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Sync.Codec;
using AgentX.Core.Services.Sync.ConflictResolution;
using AgentX.Core.Services.Sync.Models;
using AgentX.Core.Services.Sync.Transport;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services.Sync;

/// <summary>
/// What is deleted on one computer is deleted on the others at their next sync. Every test runs
/// two or three installations, each with its own database and the services the pages use, that
/// share one folder.
/// </summary>
public sealed class SyncDeletionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"agentx-sync-deletions-{Guid.NewGuid():N}");
    private readonly List<Computer> _computers = [];

    public void Dispose()
    {
        _computers.ForEach(computer => computer.Dispose());
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // ---- What a person deletes goes everywhere ----

    [Fact]
    public async Task ADeletedDocument_IsDeletedOnEveryComputer_WithItsTextVectorsAndNotes()
    {
        var a = await ComputerAsync("a");
        var b = await ComputerAsync("b");
        var c = await ComputerAsync("c");
        var id = await a.ImportAsync("salary.txt", "the salary of everyone");
        await a.AddNoteAsync(id, "salary");
        await SyncAllAsync(a, b, c);
        var onB = await b.DocumentAsync("salary.txt");
        await b.IndexAsync(onB!.Id, "the salary of everyone");
        (await b.SearchAsync("salary")).Should().Be(1, "the test needs searchable text to begin with");

        await a.Documents.DeleteDocumentAsync(id);
        await SyncAllAsync(a, b, c);

        foreach (var computer in new[] { a, b, c })
        {
            (await computer.DocumentAsync("salary.txt")).Should().BeNull();
            (await computer.Db.Annotations.AsNoTracking().CountAsync()).Should().Be(0);
        }

        (await b.SearchAsync("salary")).Should().Be(0);
        b.Vectors.Verify(v => v.DeleteEmbeddingsForDocumentAsync(
            onB.Id, It.Is<IReadOnlyList<long>>(ids => ids.Count == 1), It.IsAny<CancellationToken>()), Times.Once);
        File.Exists(Path.Combine(a.Files, "salary.txt")).Should().BeTrue("files on disk are never touched");
    }

    [Fact]
    public async Task ADeletedNote_IsDeletedElsewhere_AndTheDocumentStays()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await a.ImportAsync("notes.txt", "some words to mark");
        var kept = await a.AddNoteAsync(id, "some");
        var doomed = await a.AddNoteAsync(id, "words");
        await SyncAllAsync(a, b);

        await a.Annotations.DeleteAnnotationAsync(doomed);
        await SyncAllAsync(a, b);

        (await b.NotesAsync()).Should().Equal("some");
        (await a.NotesAsync()).Should().Equal("some");
        kept.Should().BePositive();
    }

    [Fact]
    public async Task ADeletedCollection_KeepsItsDocuments_AndItsSubCollectionsMoveUp()
    {
        var (a, b) = await TwoComputersAsync();
        await a.AddCollectionAsync("Work/2026/Taxes");
        await SyncAllAsync(a, b);
        var filed = await b.ImportAsync("filed.txt", "filed only here");
        await b.FileAsync(filed, "Work/2026", at: DateTime.UtcNow.AddDays(-1));

        await a.DeleteCollectionAsync("Work/2026");
        await SyncAllAsync(a, b);

        (await a.CollectionsAsync()).Should().BeEquivalentTo("Work", "Work/Taxes");
        (await b.CollectionsAsync()).Should().BeEquivalentTo("Work", "Work/Taxes");
        (await b.DocumentAsync("filed.txt")).Should().NotBeNull();
    }

    [Fact]
    public async Task CollectionsDeletedFromTheTopDown_AreAllDeletedElsewhere()
    {
        var (a, b) = await TwoComputersAsync();
        await a.AddCollectionAsync("Work/2026/Taxes");
        await SyncAllAsync(a, b);

        await a.DeleteCollectionAsync("Work");
        await a.DeleteCollectionAsync("2026");
        await a.DeleteCollectionAsync("Taxes");
        await SyncAllAsync(a, b);

        (await b.CollectionsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task CollectionsDeletedFromTheBottomUp_InSeparateSyncs_AreAllDeletedElsewhere()
    {
        var (a, b) = await TwoComputersAsync();
        await a.AddCollectionAsync("Work/2026/Taxes");
        await SyncAllAsync(a, b);

        await a.DeleteCollectionAsync("Work/2026/Taxes");
        await a.Sync.SyncNowAsync();
        await a.DeleteCollectionAsync("Work/2026");
        await a.Sync.SyncNowAsync();
        await a.DeleteCollectionAsync("Work");
        await SyncAllAsync(a, b);

        (await b.CollectionsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DocumentsAndThenTheirCollection_DeletedInOneGo_AreDeletedElsewhere()
    {
        // Deleting a document changes the collection it was in. On the other computer that must
        // not look like a later change, or the deletion of the collection would lose against it.
        var (a, b) = await TwoComputersAsync();
        await a.AddCollectionAsync("Old project");
        var id = await a.ImportAsync("plan.txt", "a plan");
        await a.FileAsync(id, "Old project");
        await SyncAllAsync(a, b);
        await b.FileAsync((await b.DocumentAsync("plan.txt"))!.Id, "Old project", at: DateTime.UtcNow.AddDays(-1));

        await a.Documents.DeleteDocumentAsync(id);
        await a.Sync.SyncNowAsync();
        await a.DeleteCollectionAsync("Old project");
        await SyncAllAsync(a, b);

        (await b.DocumentAsync("plan.txt")).Should().BeNull();
        (await b.CollectionsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task BothCopiesOfADocument_AreDeletedElsewhere_ButOnlyOnceTheLastOneIsGoneHere()
    {
        var (a, b) = await TwoComputersAsync();
        var first = await a.ImportAsync("one.txt", "the same words");
        var second = await a.ImportAsync("two.txt", "the same words", again: true);
        await SyncAllAsync(a, b);

        await a.Documents.DeleteDocumentAsync(first);
        await SyncAllAsync(a, b);
        (await b.Db.Documents.AsNoTracking().CountAsync()).Should().Be(1, "the other copy is still here");

        await a.Documents.DeleteDocumentAsync(second);
        await SyncAllAsync(a, b);
        (await b.Db.Documents.AsNoTracking().CountAsync()).Should().Be(0);
    }

    // ---- Conversations ----

    [Fact]
    public async Task ADeletedConversation_IsRemovedElsewhereOnlyAsAnEmptyCopy()
    {
        var a = await ComputerAsync("a");
        var b = await ComputerAsync("b");
        var c = await ComputerAsync("c");
        var id = await a.AddConversationAsync("holiday", withMessage: true);
        await SyncAllAsync(a, b, c);
        (await b.ConversationsAsync()).Should().Equal("holiday");

        await b.DeleteConversationAsync("holiday");
        await SyncAllAsync(a, b, c);

        (await a.ConversationsAsync()).Should().Equal(["holiday"], "its messages are nowhere else");
        (await a.Db.Messages.AsNoTracking().CountAsync(m => m.ConversationId == id)).Should().Be(1);
        (await b.ConversationsAsync()).Should().BeEmpty();
        (await c.ConversationsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ADeletedConversation_DoesNotComeBack_WhenTheOriginalGoesOn()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await a.AddConversationAsync("holiday", withMessage: true);
        await SyncAllAsync(a, b);
        await b.DeleteConversationAsync("holiday");
        await SyncAllAsync(a, b);

        await a.Conversations.AddMessageAsync(id, "user", "one more question");
        await SyncAllAsync(a, b);

        (await b.ConversationsAsync()).Should().BeEmpty();
        (await a.ConversationsAsync()).Should().Equal("holiday");
    }

    [Fact]
    public async Task TheBranchesOfADeletedConversation_StayElsewhere()
    {
        var (a, b) = await TwoComputersAsync();
        var root = await a.AddConversationAsync("root", withMessage: true);
        await a.AddConversationAsync("branch", withMessage: true, parentId: root);
        await SyncAllAsync(a, b);
        (await b.ConversationsAsync()).Should().BeEquivalentTo("root", "branch");

        await a.DeleteConversationAsync("root");
        await SyncAllAsync(a, b);

        (await b.ConversationsAsync()).Should().Equal("branch");
        (await b.Db.Conversations.AsNoTracking().SingleAsync()).ParentConversationId.Should().BeNull();
    }

    // ---- The later action wins ----

    [Fact]
    public async Task ADocumentImportedAgain_ReturnsToEveryComputer()
    {
        var (a, b) = await TwoComputersAsync();
        await a.Documents.DeleteDocumentAsync(await ImportEverywhereAsync(a, b, "plan.txt"));
        await SyncAllAsync(a, b);
        (await b.DocumentAsync("plan.txt")).Should().BeNull();

        await a.ImportAsync("plan.txt", "plan.txt");
        await SyncAllAsync(a, b);

        (await a.DocumentAsync("plan.txt")).Should().NotBeNull();
        (await b.DocumentAsync("plan.txt")).Should().NotBeNull();
    }

    [Fact]
    public async Task ADocumentDeletedAndImportedAgain_WhileTheOtherComputerWasOff_KeepsItsIndexAndNewerNotesThere()
    {
        // Deleted in one sync and imported again in the next. Read together, the document stays with
        // its index and the notes made since; the notes that were there before went with the deletion.
        var (a, b) = await TwoComputersAsync();
        var id = await ImportEverywhereAsync(a, b, "plan.txt");
        var onB = (await b.DocumentAsync("plan.txt"))!.Id;
        await b.AddNoteAsync(onB, "plan");

        await a.Documents.DeleteDocumentAsync(id);
        await a.Sync.SyncNowAsync();
        await b.AddNoteAsync(onB, "pl");
        await a.ImportAsync("plan.txt", "plan.txt");
        await a.Sync.SyncNowAsync();
        await b.Sync.ImportNowAsync();

        (await b.DocumentAsync("plan.txt"))!.Id.Should().Be(onB);
        (await b.NotesAsync()).Should().Equal("pl");
    }

    [Fact]
    public async Task ADocumentImportedAgain_Stays_WhenTheDeletionArrivesLast()
    {
        // A shared folder can deliver the packages in any order.
        var (a, b) = await TwoComputersAsync();
        var id = await ImportEverywhereAsync(a, b, "plan.txt");
        await a.Documents.DeleteDocumentAsync(id);
        var before = a.Packages();
        await a.Sync.SyncNowAsync();
        var deletion = a.Packages().Except(before).Single();
        await a.ImportAsync("plan.txt", "plan.txt");
        await a.Sync.SyncNowAsync();
        var late = Path.Combine(_root, "late.axs");
        File.Move(deletion, late);

        await b.Sync.ImportNowAsync();
        File.Move(late, deletion);
        await b.Sync.ImportNowAsync();

        (await b.DocumentAsync("plan.txt")).Should().NotBeNull();
    }

    [Fact]
    public async Task ANoteMadeAfterTheDeletion_KeepsTheDocument_AndBringsItBackWithAllItsNotes()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await a.ImportAsync("plan.txt", "an early word and a later word");
        await a.AddNoteAsync(id, "early");
        await SyncAllAsync(a, b);

        await a.Documents.DeleteDocumentAsync(id);
        await b.AddNoteAsync((await b.DocumentAsync("plan.txt"))!.Id, "later");
        await SyncAllAsync(a, b);

        foreach (var computer in new[] { a, b })
        {
            (await computer.DocumentAsync("plan.txt")).Should().NotBeNull();
            (await computer.NotesAsync()).Should().BeEquivalentTo("early", "later");
        }
    }

    [Fact]
    public async Task ALaterNote_ReadTogetherWithTheDeletion_LeavesTheDocumentWithItsIndex()
    {
        var a = await ComputerAsync("a");
        var b = await ComputerAsync("b");
        var c = await ComputerAsync("c");
        var id = await a.ImportAsync("plan.txt", "an early word and a later word");
        await a.AddNoteAsync(id, "early");
        await SyncAllAsync(a, b, c);
        var onB = (await b.DocumentAsync("plan.txt"))!.Id;

        await a.Documents.DeleteDocumentAsync(id);
        await a.Sync.SyncNowAsync();
        await c.AddNoteAsync((await c.DocumentAsync("plan.txt"))!.Id, "later");
        await c.Sync.SyncNowAsync();
        await b.Sync.ImportNowAsync();

        (await b.DocumentAsync("plan.txt"))!.Id.Should().Be(onB, "it was never removed");
        (await b.NotesAsync()).Should().BeEquivalentTo("early", "later");
    }

    [Fact]
    public async Task ANoteMadeBeforeTheDeletion_DoesNotKeepTheDocument()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await ImportEverywhereAsync(a, b, "plan.txt");
        await b.AddNoteAsync((await b.DocumentAsync("plan.txt"))!.Id, "plan");

        await a.Documents.DeleteDocumentAsync(id);
        await SyncAllAsync(a, b);

        foreach (var computer in new[] { a, b })
        {
            (await computer.DocumentAsync("plan.txt")).Should().BeNull();
            (await computer.NotesAsync()).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task ANoteChangedAfterItsDeletionElsewhere_StaysAndReturns()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await a.ImportAsync("plan.txt", "plan");
        var note = await a.AddNoteAsync(id, "plan");
        await SyncAllAsync(a, b);

        await a.Annotations.DeleteAnnotationAsync(note);
        await b.Annotations.UpdateAnnotationAsync((await b.Db.Annotations.AsNoTracking().SingleAsync()).Id, "changed", null);
        await SyncAllAsync(a, b);

        (await a.NotesAsync()).Should().Equal("plan");
        (await b.NotesAsync()).Should().Equal("plan");
    }

    [Fact]
    public async Task ACollectionChangedAfterItsDeletionElsewhere_StaysAndReturns()
    {
        var (a, b) = await TwoComputersAsync();
        await a.AddCollectionAsync("Work");
        await SyncAllAsync(a, b);

        await a.DeleteCollectionAsync("Work");
        await b.FileAsync(await b.ImportAsync("new.txt", "filed after the deletion"), "Work");
        await SyncAllAsync(a, b);

        (await a.CollectionsAsync()).Should().Equal("Work");
        (await b.CollectionsAsync()).Should().Equal("Work");
    }

    // ---- What is deleted does not come back ----

    [Fact]
    public async Task AComputerThatSendsEverythingAgain_DoesNotBringBackWhatWasDeleted()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await a.ImportAsync("plan.txt", "plan");
        await a.AddNoteAsync(id, "plan");
        await a.AddCollectionAsync("Work/2026");
        await SyncAllAsync(a, b);
        await a.Documents.DeleteDocumentAsync(id);
        await a.DeleteCollectionAsync("Work");

        // Everything it has, before it hears of the deletions
        await b.Sync.ExportChangesAsync();
        var result = await a.Sync.SyncNowAsync();

        (await a.DocumentAsync("plan.txt")).Should().BeNull();
        (await a.CollectionsAsync()).Should().Equal("2026");
        result.HasProblems.Should().BeFalse("a note of a deleted document is nothing to report");
    }

    [Fact]
    public async Task APackageReadAgain_ChangesNothing()
    {
        var (a, b) = await TwoComputersAsync();
        await a.Documents.DeleteDocumentAsync(await ImportEverywhereAsync(a, b, "plan.txt"));
        var before = a.Packages();
        await a.Sync.SyncNowAsync();
        var deletion = a.Packages().Except(before).Single();
        await b.Sync.ImportNowAsync();
        await b.ImportAsync("plan.txt", "plan.txt");

        File.Copy(deletion, deletion.Replace(".axs", "9.axs", StringComparison.Ordinal));
        await b.Sync.ImportNowAsync();

        (await b.DocumentAsync("plan.txt")).Should().NotBeNull();
    }

    [Fact]
    public async Task ADeletionThatFails_IsTriedAgain()
    {
        var (a, b) = await TwoComputersAsync();
        await a.Documents.DeleteDocumentAsync(await ImportEverywhereAsync(a, b, "plan.txt"));
        await a.Sync.SyncNowAsync();
        await b.Db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE DELETE ON documents BEGIN SELECT RAISE(ABORT, 'refused'); END;");

        var first = await b.Sync.ImportNowAsync();
        first.ChangesFailed.Should().Be(1);
        (await b.DocumentAsync("plan.txt")).Should().NotBeNull();

        await b.Db.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse;");
        (await b.Sync.ImportNowAsync()).ChangesFailed.Should().Be(0);
        (await b.DocumentAsync("plan.txt")).Should().BeNull();
    }

    // ---- A computer that joins ----

    [Fact]
    public async Task AComputerThatJoins_KeepsItsOwnDocuments_WhateverWasDeletedBefore()
    {
        var a = await ComputerAsync("a");
        var c = await ComputerAsync("c", joins: false);
        await c.ImportAsync("plan.txt", "plan.txt");
        await c.AddCollectionAsync("Work");
        await a.AddCollectionAsync("Work");
        await a.Documents.DeleteDocumentAsync(await a.ImportAsync("plan.txt", "plan.txt"));
        await a.DeleteCollectionAsync("Work");
        await a.Sync.SyncNowAsync();

        await c.JoinAsync();
        await SyncAllAsync(c, a);

        (await c.DocumentAsync("plan.txt")).Should().NotBeNull();
        (await c.CollectionsAsync()).Should().Equal("Work");
    }

    [Fact]
    public async Task AComputerThatJoins_DoesNotSendWhatItDeletedBefore()
    {
        var a = await ComputerAsync("a");
        await a.ImportAsync("plan.txt", "plan.txt");
        var c = await ComputerAsync("c", joins: false);
        await c.Documents.DeleteDocumentAsync(await c.ImportAsync("plan.txt", "plan.txt"));

        await c.JoinAsync();
        await SyncAllAsync(c, a);

        (await a.DocumentAsync("plan.txt")).Should().NotBeNull();
    }

    [Fact]
    public async Task AComputerThatJoins_NeverShowsWhatWasDeletedBefore_EvenWhenTheDeletionArrivesLater()
    {
        // A cloud folder that is still being downloaded delivers the oldest packages first.
        var a = await ComputerAsync("a");
        var id = await a.ImportAsync("plan.txt", "plan");
        await a.Sync.SyncNowAsync();
        await a.Documents.DeleteDocumentAsync(id);
        var before = a.Packages();
        await a.Sync.SyncNowAsync();
        var deletion = a.Packages().Except(before).Single();
        var late = Path.Combine(_root, "late.axs");
        File.Move(deletion, late);

        var c = await ComputerAsync("c");
        await c.Sync.SyncNowAsync();
        File.Move(late, deletion);
        await c.Sync.SyncNowAsync();

        (await c.DocumentAsync("plan.txt")).Should().BeNull();
    }

    [Theory]
    [InlineData("folder", false)]
    [InlineData("key", false)]
    [InlineData("interval", true)]
    [InlineData("scope", true)]
    public async Task OnlyANewFolderOrKey_CountsAsJoining(string changed, bool deletionIsSent)
    {
        var a = await ComputerAsync("a");
        var work = await a.AddCollectionAsync("Work");
        var id = await a.ImportAsync("plan.txt", "plan");
        await a.FileAsync(id, "Work");
        await a.Sync.SyncNowAsync();
        await a.Documents.DeleteDocumentAsync(id);

        var config = a.Configuration();
        switch (changed)
        {
            case "folder": config.SyncFolderPath = Path.Combine(_root, "another"); break;
            case "key": config.EncryptionKey = "another-passphrase"; break;
            case "interval": config.SyncIntervalMinutes = 5; break;
            default:
                config.SyncScope = SyncScope.SelectedCollections;
                config.SelectedCollectionIds = work.ToString();
                break;
        }

        await a.Sync.ConfigureAsync(config);
        var sent = await a.Sync.ExportChangesAsync();

        sent.Changes.Any(c => c.ChangeType == SyncChangeType.Deleted).Should().Be(deletionIsSent);
    }

    // ---- What a package says ----

    [Fact]
    public async Task ADeletion_IsSentOnce_AndNamesNothing()
    {
        var a = await ComputerAsync("a");
        var id = await a.ImportAsync("salary.txt", "salary of everyone");
        var note = await a.AddNoteAsync(id, "everyone");
        await a.AddCollectionAsync("Divorce");
        await a.AddConversationAsync("illness", withMessage: true);
        await a.Sync.SyncNowAsync();

        await a.Annotations.DeleteAnnotationAsync(note);
        await a.Documents.DeleteDocumentAsync(id);
        await a.DeleteCollectionAsync("Divorce");
        await a.DeleteConversationAsync("illness");
        var before = a.Packages();
        await a.Sync.SyncNowAsync();

        var package = a.Packages().Except(before).Single();
        var text = Encoding.UTF8.GetString(File.ReadAllBytes(package));
        foreach (var word in new[] { "salary", "everyone", "Divorce", "illness" })
        {
            text.Should().NotContain(word);
        }

        var deletions = new PlainCodec().Deserialise(File.ReadAllBytes(package)).Changes;
        deletions.Should().OnlyContain(c => c.ChangeType == SyncChangeType.Deleted && c.SerializedData == null);
        deletions.Select(c => c.EntityType).Should().BeEquivalentTo(
            DeletedKinds.Annotation, DeletedKinds.Document, DeletedKinds.Collection, DeletedKinds.Conversation);

        (await a.Sync.SyncNowAsync()).ExportedChanges.Should().Be(0, "it was sent");
    }

    [Fact]
    public async Task ADeletionFromAnotherComputer_IsNotSentOn()
    {
        var (a, b) = await TwoComputersAsync();
        await a.Documents.DeleteDocumentAsync(await ImportEverywhereAsync(a, b, "plan.txt"));
        await SyncAllAsync(a, b);

        var everything = await b.Sync.ExportChangesAsync();

        everything.Changes.Should().NotContain(c => c.ChangeType == SyncChangeType.Deleted);
    }

    [Fact]
    public async Task WithSelectedCollections_OnlyTheirDeletionsAreSent()
    {
        var a = await ComputerAsync("a");
        var chosen = await a.AddCollectionAsync("Chosen");
        await a.AddCollectionAsync("Other");
        var inside = await a.ImportAsync("in.txt", "inside");
        var outside = await a.ImportAsync("out.txt", "outside");
        await a.FileAsync(inside, "Chosen");
        await a.FileAsync(outside, "Other");
        await a.AddConversationAsync("chat", withMessage: false);
        await a.SelectAsync(chosen);
        await a.Sync.SyncNowAsync();

        await a.Documents.DeleteDocumentAsync(inside);
        await a.Documents.DeleteDocumentAsync(outside);
        await a.DeleteConversationAsync("chat");
        await a.DeleteCollectionAsync("Other");
        var first = await a.Sync.ExportChangesAsync(DateTime.UtcNow.AddMinutes(-5));
        await a.DeleteCollectionAsync("Chosen");
        var second = await a.Sync.ExportChangesAsync(DateTime.UtcNow.AddMinutes(-5));

        first.Changes.Where(c => c.ChangeType == SyncChangeType.Deleted).Select(c => c.EntityType)
            .Should().Equal(DeletedKinds.Document);
        second.Changes.Where(c => c.ChangeType == SyncChangeType.Deleted).Select(c => c.EntityType)
            .Should().BeEquivalentTo(DeletedKinds.Document, DeletedKinds.Collection);
    }

    [Fact]
    public async Task WithASelectedSubCollection_WhatIsFiledAboveItStaysOutOfSync()
    {
        var a = await ComputerAsync("a");
        var chosen = await a.AddCollectionAsync("Work/2026");
        var above = await a.ImportAsync("above.txt", "above");
        await a.FileAsync(above, "Work");
        await a.SelectAsync(chosen);

        (await a.Sync.DeletionReachesOthersAsync(DeletedKinds.Document, [above])).Should().BeFalse();
        await a.Documents.DeleteDocumentAsync(above);

        (await a.Sync.ExportChangesAsync(DateTime.UtcNow.AddMinutes(-5))).Changes
            .Should().NotContain(c => c.ChangeType == SyncChangeType.Deleted);
    }

    [Fact]
    public async Task ADeletionReachesOthers_OnlyForWhatIsSynced()
    {
        var a = await ComputerAsync("a", joins: false);
        var chosen = await a.AddCollectionAsync("Work/2026");
        var work = (await a.Db.Collections.AsNoTracking().SingleAsync(c => c.Name == "Work")).Id;
        var other = await a.AddCollectionAsync("Other");
        var inside = await a.ImportAsync("in.txt", "inside");
        var outside = await a.ImportAsync("out.txt", "outside");
        await a.FileAsync(inside, "Work/2026");
        await a.FileAsync(outside, "Other");
        var noteInside = await a.AddNoteAsync(inside, "inside");
        var noteOutside = await a.AddNoteAsync(outside, "outside");
        var chat = await a.AddConversationAsync("chat", withMessage: false);
        Task<bool> Reaches(string kind, params long[] ids) => a.Sync.DeletionReachesOthersAsync(kind, ids);

        (await Reaches(DeletedKinds.Document, inside)).Should().BeFalse("sync is not set up");

        await a.JoinAsync();
        (await Reaches(DeletedKinds.Document, outside)).Should().BeTrue();
        (await Reaches(DeletedKinds.Conversation, chat)).Should().BeTrue();

        await a.SelectAsync(chosen);
        (await Reaches(DeletedKinds.Document, inside)).Should().BeTrue();
        (await Reaches(DeletedKinds.Document, outside)).Should().BeFalse();
        (await Reaches(DeletedKinds.Document, outside, inside)).Should().BeTrue("one of them is synced");
        (await Reaches(DeletedKinds.Annotation, noteInside)).Should().BeTrue();
        (await Reaches(DeletedKinds.Annotation, noteOutside)).Should().BeFalse();
        (await Reaches(DeletedKinds.Collection, chosen)).Should().BeTrue();
        (await Reaches(DeletedKinds.Collection, work)).Should().BeTrue("it travels with the selected one below it");
        (await Reaches(DeletedKinds.Collection, other)).Should().BeFalse();
        (await Reaches(DeletedKinds.Conversation, chat)).Should().BeFalse();
    }

    [Fact]
    public async Task ADocumentWithANewNote_IsSentWithAllItsNotes_StampedWithTheNewest()
    {
        var a = await ComputerAsync("a");
        var id = await a.ImportAsync("plan.txt", "an early word and a later word");
        await a.AddNoteAsync(id, "early");
        await a.Sync.SyncNowAsync();
        await a.AddNoteAsync(id, "later");

        var since = await a.Db.Annotations.AsNoTracking().MaxAsync(n => n.UpdatedAt);
        var sent = await a.Sync.ExportChangesAsync(since);

        sent.Changes.Count(c => c.EntityType == nameof(AnnotationEntity)).Should().Be(2);
        sent.Changes.Single(c => c.EntityType == nameof(DocumentEntity)).Timestamp.Should().Be(since);
    }

    // ---- What only one computer shares ----

    [Fact]
    public async Task WideningTheScope_DoesNotSendWhatWasDeletedOutsideIt()
    {
        // Received documents belong to no collection. The question said that only this computer is
        // affected, and that has to stay true when everything is synced later.
        var (a, b) = await TwoComputersAsync();
        await a.SelectAsync(await a.AddCollectionAsync("Chosen"));
        for (var i = 0; i < 3; i++)
        {
            await b.AddNoteAsync(await b.ImportAsync($"{i}.txt", $"text {i}"), "text");
        }

        await SyncAllAsync(b, a);
        var received = await a.Db.Documents.AsNoTracking().Select(d => d.Id).ToListAsync();
        received.Should().HaveCount(3);
        (await a.Sync.DeletionReachesOthersAsync(DeletedKinds.Document, received)).Should().BeFalse();
        await a.Documents.BulkDeleteAsync(received);

        await a.JoinAsync(); // the same folder and key, with everything in scope
        await SyncAllAsync(a, b);

        (await b.Db.Documents.AsNoTracking().CountAsync()).Should().Be(3);
        (await b.NotesAsync()).Should().HaveCount(3);
    }

    [Fact]
    public async Task WideningTheScope_StillSendsWhatWasDeletedInsideIt()
    {
        var (a, b) = await TwoComputersAsync();
        var chosen = await a.AddCollectionAsync("Chosen");
        var id = await a.ImportAsync("plan.txt", "plan");
        await a.FileAsync(id, "Chosen");
        await a.SelectAsync(chosen);
        await SyncAllAsync(a, b);

        await a.Documents.DeleteDocumentAsync(id);
        await a.JoinAsync();
        await SyncAllAsync(a, b);

        (await b.DocumentAsync("plan.txt")).Should().BeNull();
    }

    [Fact]
    public async Task WideningTheScope_DoesNotLetAnOlderDeletionReachWhatWasPrivate()
    {
        var (a, b) = await TwoComputersAsync();
        await b.SelectAsync(await b.AddCollectionAsync("Shared"));
        var onA = await a.ImportAsync("plan.txt", "plan");
        await b.AddNoteAsync(await b.ImportAsync("plan.txt", "plan"), "plan");
        await SyncAllAsync(a, b);

        await a.Documents.DeleteDocumentAsync(onA);
        await a.Sync.SyncNowAsync();
        await b.JoinAsync(); // before it has heard of the deletion
        await SyncAllAsync(b, a);

        (await b.DocumentAsync("plan.txt")).Should().NotBeNull();
        (await b.NotesAsync()).Should().Equal("plan");
    }

    [Fact]
    public async Task WhatAComputerDoesNotShare_IsNotDeletedByAnother()
    {
        var (a, b) = await TwoComputersAsync();
        var shared = await b.AddCollectionAsync("Shared");
        await b.AddCollectionAsync("Invoices");
        await b.FileAsync(await b.ImportAsync("mine.txt", "only on b"), "Invoices");
        await b.SelectAsync(shared);
        var onA = await a.ImportAsync("plan.txt", "plan");
        var noteOnA = await a.AddNoteAsync(onA, "pl");
        await a.AddCollectionAsync("Invoices");
        var onB = await b.ImportAsync("plan.txt", "plan");
        await b.AddNoteAsync(onB, "pl");
        await SyncAllAsync(a, b);

        await a.Annotations.DeleteAnnotationAsync(noteOnA);
        await a.Sync.SyncNowAsync();
        await a.Documents.DeleteDocumentAsync(onA);
        await a.DeleteCollectionAsync("Invoices");
        await SyncAllAsync(a, b);

        (await b.DocumentAsync("plan.txt")).Should().NotBeNull();
        (await b.NotesAsync()).Should().Equal("pl");
        (await b.CollectionsAsync()).Should().BeEquivalentTo("Shared", "Invoices");
    }

    [Fact]
    public async Task WhatAComputerReceived_IsDeletedThereToo_WhenItSharesOnlySomeCollections()
    {
        var (a, b) = await TwoComputersAsync();
        await b.SelectAsync(await b.AddCollectionAsync("Shared"));
        var doomed = await a.ImportAsync("plan.txt", "plan");
        var kept = await a.ImportAsync("kept.txt", "kept");
        var note = await a.AddNoteAsync(kept, "kept");
        await a.AddCollectionAsync("Work/2026");
        await SyncAllAsync(a, b);
        (await b.CollectionsAsync()).Should().BeEquivalentTo("Shared", "Work", "Work/2026");

        await a.Documents.DeleteDocumentAsync(doomed);
        await a.Annotations.DeleteAnnotationAsync(note);
        await a.DeleteCollectionAsync("Work/2026");
        await SyncAllAsync(a, b);

        (await b.DocumentAsync("plan.txt")).Should().BeNull();
        (await b.DocumentAsync("kept.txt")).Should().NotBeNull();
        (await b.NotesAsync()).Should().BeEmpty();
        (await b.CollectionsAsync()).Should().BeEquivalentTo("Shared", "Work");
    }

    [Fact]
    public async Task WhatIsInTheSharedCollections_IsDeletedByAnother()
    {
        var (a, b) = await TwoComputersAsync();
        var shared = await b.AddCollectionAsync("Shared");
        var id = await b.ImportAsync("plan.txt", "plan");
        await b.FileAsync(id, "Shared", at: DateTime.UtcNow.AddDays(-1));
        await b.SelectAsync(shared);
        await SyncAllAsync(b, a);

        await a.Documents.DeleteDocumentAsync((await a.DocumentAsync("plan.txt"))!.Id);
        await SyncAllAsync(a, b);

        (await b.DocumentAsync("plan.txt")).Should().BeNull();
    }

    // ---- Documents whose file was changed ----

    [Fact]
    public async Task ADocumentWhoseFileChanged_IsDeletedElsewhere_AlsoInItsEarlierVersion()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await ImportEverywhereAsync(a, b, "plan.txt");
        await a.EditAsync(id, "plan.txt", "plan, second version");
        await a.EditAsync(id, "plan.txt", "plan, third version");
        await SyncAllAsync(a, b);

        (await a.Sync.DeletionReachesOthersAsync(DeletedKinds.Document, [id])).Should().BeTrue();
        await a.Documents.DeleteDocumentAsync(id);
        await SyncAllAsync(a, b);

        (await b.DocumentAsync("plan.txt")).Should().BeNull("the question said it is deleted there too");
        (await a.DocumentAsync("plan.txt")).Should().BeNull();
    }

    [Fact]
    public async Task TheEarlierVersionOfADeletedDocument_DoesNotComeBack()
    {
        var a = await ComputerAsync("a");
        var b = await ComputerAsync("b");
        var c = await ComputerAsync("c");
        var id = await a.ImportAsync("plan.txt", "plan");
        await a.AddNoteAsync(id, "plan");
        await SyncAllAsync(a, b, c);
        await a.EditAsync(id, "plan.txt", "plan, second version");
        await a.Documents.DeleteDocumentAsync(id);
        await a.Sync.SyncNowAsync();

        // Everything C has, before it hears of the deletion
        await c.Sync.ExportChangesAsync();
        await SyncAllAsync(a, b);

        (await a.Db.Documents.AsNoTracking().CountAsync()).Should().Be(0);
        (await b.Db.Documents.AsNoTracking().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ANoteOnADocumentWhoseFileChanged_ArrivesOnTheEarlierVersion_WithoutASecondCopy()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await ImportEverywhereAsync(a, b, "plan.txt");
        await a.EditAsync(id, "plan.txt", "plan, second version");

        await a.AddNoteAsync(id, "second");
        await SyncAllAsync(a, b);
        await b.AddNoteAsync((await b.DocumentAsync("plan.txt"))!.Id, "plan");
        await SyncAllAsync(a, b);

        foreach (var computer in new[] { a, b })
        {
            (await computer.Db.Documents.AsNoTracking().CountAsync()).Should().Be(1);
            (await computer.NotesAsync()).Should().BeEquivalentTo("second", "plan");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANoteOnADocumentWhoseFileChanged_IsDeletedElsewhere(bool whereTheFileChanged)
    {
        var (a, b) = await TwoComputersAsync();
        var id = await a.ImportAsync("plan.txt", "plan");
        await a.AddNoteAsync(id, "plan");
        await SyncAllAsync(a, b);
        await a.EditAsync(id, "plan.txt", "plan, second version");

        var computer = whereTheFileChanged ? a : b;
        await computer.Annotations.DeleteAnnotationAsync(
            (await computer.Db.Annotations.AsNoTracking().SingleAsync()).Id);
        await SyncAllAsync(a, b);

        (await a.NotesAsync()).Should().BeEmpty();
        (await b.NotesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ADocumentMadeFromATemplate_DoesNotTakeTheTemplateWithIt()
    {
        // Saved from a template and imported at once, it began with the content of the template.
        var (a, b) = await TwoComputersAsync();
        await b.ImportAsync("template.txt", "Dear ...");
        var letter = await a.ImportAsync("letter.txt", "Dear ...");
        await a.EditAsync(letter, "letter.txt", "Dear Kim");

        await a.Documents.DeleteDocumentAsync(letter);
        await SyncAllAsync(a, b);

        (await b.DocumentAsync("template.txt")).Should().NotBeNull();
        (await a.DocumentAsync("template.txt")).Should().NotBeNull();
    }

    [Fact]
    public async Task OneOfTwoCopies_ChangedAndDeleted_LeavesTheOtherEverywhere()
    {
        // The other computer keeps one document for both copies, under the name of the first.
        var (a, b) = await TwoComputersAsync();
        var first = await a.ImportAsync("one.txt", "the same words");
        await a.ImportAsync("two.txt", "the same words", again: true);
        await SyncAllAsync(a, b);
        (await b.DocumentAsync("one.txt")).Should().NotBeNull();

        await a.EditAsync(first, "one.txt", "other words");
        await a.Documents.DeleteDocumentAsync(first);
        await SyncAllAsync(a, b);

        (await b.Db.Documents.AsNoTracking().CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ATemplate_DoesNotTakeTheDocumentsMadeFromItWithIt()
    {
        var (a, b) = await TwoComputersAsync();
        await b.ImportAsync("template.txt", "Dear ...");
        var letter = await a.ImportAsync("letter.txt", "Dear ...");
        await a.EditAsync(letter, "letter.txt", "Dear Kim");
        await SyncAllAsync(a, b);

        await b.Documents.DeleteDocumentAsync((await b.DocumentAsync("template.txt"))!.Id);
        await SyncAllAsync(a, b);

        (await a.DocumentAsync("letter.txt")).Should().NotBeNull();
        (await a.DocumentAsync("template.txt")).Should().BeNull();
    }

    // ---- The order in which computers hear of things ----

    [Fact]
    public async Task AnOlderDeletionReadLate_DoesNotDeleteWhatAnotherImportedSince()
    {
        var a = await ComputerAsync("a");
        var b = await ComputerAsync("b");
        var c = await ComputerAsync("c");
        await a.ImportAsync("plan.txt", "plan");
        await a.Sync.SyncNowAsync();
        await c.Sync.SyncNowAsync();

        // C deletes it while it is offline; B imports the same file afterwards
        await c.Documents.DeleteDocumentAsync((await c.DocumentAsync("plan.txt"))!.Id);
        await b.ImportAsync("plan.txt", "plan");
        await b.Sync.SyncNowAsync();
        await a.Sync.SyncNowAsync(); // A hears of B's import first
        await SyncAllAsync(c, a, b);

        foreach (var computer in new[] { a, b, c })
        {
            (await computer.DocumentAsync("plan.txt")).Should().NotBeNull();
        }
    }

    [Fact]
    public async Task ADocumentImportedAgain_SurvivesTheOlderDeletionOfAThirdComputer()
    {
        var a = await ComputerAsync("a");
        var b = await ComputerAsync("b");
        var c = await ComputerAsync("c");
        var id = await a.ImportAsync("plan.txt", "plan");
        await SyncAllAsync(a, b, c);

        await a.Documents.DeleteDocumentAsync(id);
        await c.Documents.DeleteDocumentAsync((await c.DocumentAsync("plan.txt"))!.Id);
        await a.ImportAsync("plan.txt", "plan");
        await a.Sync.SyncNowAsync();
        await b.Sync.SyncNowAsync();
        await SyncAllAsync(c, a, b);

        foreach (var computer in new[] { a, b, c })
        {
            (await computer.DocumentAsync("plan.txt")).Should().NotBeNull();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANoteDeletedWithItsDocument_DoesNotReturn_WhenTheDocumentIsImportedAgain(bool sentBeforeItWasHeard)
    {
        var (a, b) = await TwoComputersAsync();
        var id = await a.ImportAsync("plan.txt", "a secret and more words");
        await a.AddNoteAsync(id, "a secret");
        await SyncAllAsync(a, b);

        await a.Documents.DeleteDocumentAsync(id);
        await a.Sync.SyncNowAsync();
        await a.ImportAsync("plan.txt", "a secret and more words");
        await a.Sync.SyncNowAsync();
        if (!sentBeforeItWasHeard)
        {
            await b.Sync.ImportNowAsync();
        }

        // Its new note makes B send the document with all the notes it has
        await b.AddNoteAsync((await b.DocumentAsync("plan.txt"))!.Id, "a sec");
        await SyncAllAsync(b, a);

        (await a.NotesAsync()).Should().Equal("a sec");
        (await b.NotesAsync()).Should().Equal("a sec");
    }

    [Fact]
    public async Task ADocumentThatCouldNotBeSavedOnce_StillArrives()
    {
        // It carries the time of an earlier deletion, which must not count before it is here.
        var a = await ComputerAsync("a");
        var b = await ComputerAsync("b");
        var first = await a.ImportAsync("one.txt", "the same words");
        await a.ImportAsync("two.txt", "the same words", again: true);
        await a.Documents.DeleteDocumentAsync(first);
        await a.Sync.SyncNowAsync();
        await b.Db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE INSERT ON documents BEGIN SELECT RAISE(ABORT, 'refused'); END;");
        (await b.Sync.ImportNowAsync()).ChangesFailed.Should().Be(1);

        await b.Db.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse;");
        await b.Sync.ImportNowAsync();

        (await b.DocumentAsync("two.txt")).Should().NotBeNull();
    }

    // ---- What an update or an interruption must not lose ----

    [Fact]
    public async Task ADeletionThatAnOlderVersionRead_IsCarriedOutAfterTheUpdate_Once()
    {
        var (a, b) = await TwoComputersAsync();
        var id = await ImportEverywhereAsync(a, b, "plan.txt");
        var before = a.Packages();
        await a.Documents.DeleteDocumentAsync(id);
        await a.Sync.SyncNowAsync();
        var deletion = Path.GetFileName(a.Packages().Except(before).Single());

        // What 2.5.1 leaves behind: it counted the deletion as unchanged and remembered the package
        await b.ChangeStateAsync(state =>
        {
            foreach (var unknown in state.Select(field => field.Key)
                         .Except(["exportWatermarkUtc", "exportTarget", "lastExportAtUtc", "lastImportAtUtc", "peers", "importedFiles"])
                         .ToList())
            {
                state.Remove(unknown);
            }

            state["importedFiles"]!.AsArray().Add(deletion);
        });

        var first = await b.Sync.SyncNowAsync();
        (await b.DocumentAsync("plan.txt")).Should().BeNull();
        first.PeerFilesFound.Should().Be(0, "it was read before");
        first.HasProblems.Should().BeFalse();

        b.Codec.Read = 0;
        await b.Sync.SyncNowAsync();
        b.Codec.Read.Should().Be(0, "the packages are read again only once");
    }

    [Fact]
    public async Task ALongFirstSync_KeepsWhatItHasDone_WhenItIsStopped()
    {
        var a = await ComputerAsync("a");
        await a.ImportAsync("plan.txt", "plan");
        await a.Sync.SyncNowAsync();
        var package = a.Packages().Single();
        for (var i = 1; i < SyncService.PackagesPerBatch + 5; i++)
        {
            File.Copy(package, package.Replace(".axs", $"{i:D4}.axs", StringComparison.Ordinal));
        }

        var b = await ComputerAsync("b");
        using var stop = new CancellationTokenSource();
        b.Codec.OnRead = count =>
        {
            if (count == SyncService.PackagesPerBatch + 2) stop.Cancel();
        };
        await FluentActions.Awaiting(() => b.Sync.ImportNowAsync(stop.Token)).Should().ThrowAsync<OperationCanceledException>();
        b.Codec.OnRead = null;

        (await b.DocumentAsync("plan.txt")).Should().NotBeNull();
        (await b.Sync.ImportNowAsync()).PeerFilesFound.Should().Be(5);
    }

    [Fact]
    public async Task ANewKeyWhileAPassRuns_CountsAsJoining()
    {
        var a = await ComputerAsync("a");
        await a.ImportAsync("plan.txt", "plan");
        await a.Sync.SyncNowAsync();
        var package = a.Packages().Single();
        for (var i = 1; i < 150; i++)
        {
            File.Copy(package, package.Replace(".axs", $"{i:D4}.axs", StringComparison.Ordinal));
        }

        var b = await ComputerAsync("b");
        await b.ImportAsync("plan.txt", "plan");
        var import = Task.Run(() => b.Sync.ImportNowAsync());
        var lost = 0;
        for (var i = 0; i < 1000 && !import.IsCompleted; i++)
        {
            var config = b.Configuration();
            config.EncryptionKey = $"another-passphrase-{i}";
            var at = DateTime.UtcNow;
            await Task.Run(() => b.Sync.ConfigureAsync(config));
            await Task.Delay(5);
            await b.ReadStateAsync(state =>
            {
                if (state["joinedAtUtc"]!.GetValue<DateTime>().ToUniversalTime() < at) lost++;
            });
        }

        await import;
        lost.Should().Be(0);
    }

    [Fact]
    public async Task AFirstMessageWrittenDuringTheImport_IsNeverDeleted()
    {
        var (a, b) = await TwoComputersAsync();
        for (var i = 0; i < 200; i++)
        {
            await a.AddConversationAsync($"c{i}", withMessage: false);
        }

        await SyncAllAsync(a, b);
        foreach (var id in await a.Db.Conversations.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).ToListAsync())
        {
            await a.Conversations.DeleteConversationAsync(id);
        }

        await a.Sync.SyncNowAsync();

        var written = new List<long>();
        var import = Task.Run(() => b.Sync.ImportNowAsync());
        while (!import.IsCompleted)
        {
            // Always the conversation that is about to go
            var next = await b.Db.Conversations.AsNoTracking()
                .Where(c => !b.Db.Messages.Any(m => m.ConversationId == c.Id))
                .OrderBy(c => c.Id)
                .Select(c => (long?)c.Id)
                .FirstOrDefaultAsync();
            if (next is not { } id)
            {
                break;
            }

            try
            {
                await Task.Run(() => b.Conversations.AddMessageAsync(id, "user", "exists nowhere else"));
                written.Add(id);
            }
            catch (Exception)
            {
                // Already gone, and the page says so
            }
        }

        await import;
        var left = await b.Db.Messages.AsNoTracking().Select(m => m.ConversationId).ToListAsync();
        written.Except(left).Should().BeEmpty($"{written.Count} messages were saved");
    }

    [Fact]
    public async Task ANoteMadeAtTheLastMoment_KeepsTheDocument()
    {
        var (a, b) = await TwoComputersAsync();
        await a.Documents.DeleteDocumentAsync(await ImportEverywhereAsync(a, b, "plan.txt"));
        await a.Sync.SyncNowAsync();

        b.BeforeDeletion = id => b.AddNoteAsync(id, "plan");
        await b.Sync.ImportNowAsync();

        (await b.DocumentAsync("plan.txt")).Should().NotBeNull();
        (await b.NotesAsync()).Should().Equal("plan");
    }

    [Fact]
    public async Task ManyDeletions_LeaveNoRecordsBehindInMemory()
    {
        // The app keeps one database context: whatever stays in it slows down every later save.
        var (a, b) = await TwoComputersAsync();
        var ids = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add(await a.ImportAsync($"{i}.txt", $"text {i}"));
        }

        await a.AddNoteAsync(ids[0], "text");
        await a.AddCollectionAsync("Work");
        await a.AddConversationAsync("empty", withMessage: false);
        await SyncAllAsync(a, b);

        await a.Annotations.DeleteAnnotationAsync((await a.Db.Annotations.AsNoTracking().SingleAsync()).Id);
        await a.Documents.BulkDeleteAsync(ids);
        await a.DeleteCollectionAsync("Work");
        await a.DeleteConversationAsync("empty");
        a.Db.ChangeTracker.Entries<DeletionEntity>().Should().BeEmpty();
        await SyncAllAsync(a, b);

        (await b.Db.Deletions.AsNoTracking().CountAsync()).Should().Be(8);
        b.Db.ChangeTracker.Entries<DeletionEntity>().Should().BeEmpty();
    }

    // ---- The computers ----

    private async Task<Computer> ComputerAsync(string name, bool joins = true)
    {
        var computer = new Computer(Path.Combine(_root, name), Path.Combine(_root, "shared"));
        _computers.Add(computer);
        await computer.Keywords.InitializeFtsAsync();
        if (joins)
        {
            await computer.JoinAsync();
        }

        return computer;
    }

    private async Task<(Computer A, Computer B)> TwoComputersAsync() =>
        (await ComputerAsync("a"), await ComputerAsync("b"));

    /// <summary>Two rounds: whatever one of them answers in the first reaches all in the second.</summary>
    private static async Task SyncAllAsync(params Computer[] computers)
    {
        for (var round = 0; round < 2; round++)
        {
            foreach (var computer in computers)
            {
                var result = await computer.Sync.SyncNowAsync();
                result.HasProblems.Should().BeFalse(string.Join("; ", result.Errors));
            }
        }
    }

    private static async Task<long> ImportEverywhereAsync(Computer first, Computer second, string name)
    {
        var id = await first.ImportAsync(name, name);
        await SyncAllAsync(first, second);
        (await second.DocumentAsync(name)).Should().NotBeNull("the test starts with the document on both");
        return id;
    }

    /// <summary>The real packages without their encryption, whose key takes long to derive.</summary>
    private sealed class PlainCodec : ISyncPackageCodec
    {
        private readonly SyncPackageCodec _codec = new(new LoggerConfiguration().CreateLogger());

        public byte[] Serialise(SyncChangeSet changeSet) => _codec.Serialise(changeSet);

        public SyncChangeSet Deserialise(byte[] jsonBytes) => _codec.Deserialise(jsonBytes);

        public byte[] Encrypt(byte[] plaintext, string passphrase) => plaintext;

        public byte[] Decrypt(byte[] cipherData, string passphrase)
        {
            Read++;
            OnRead?.Invoke(Read);
            return cipherData;
        }

        /// <summary>How many packages were read.</summary>
        public int Read { get; set; }

        public Action<int>? OnRead { get; set; }

        public bool IsValidHeader(byte[] data) => data.Length > 0;
    }

    private sealed class TextProcessor : IDocumentProcessor
    {
        public IReadOnlySet<string> SupportedExtensions { get; } = new HashSet<string> { ".txt" };

        public bool CanProcess(string filePath) => filePath.EndsWith(".txt", StringComparison.Ordinal);

        public async Task<ProcessedDocument> ProcessAsync(string filePath, CancellationToken ct = default) => new()
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            ExtractedText = await File.ReadAllTextAsync(filePath, ct),
            Metadata = new DocumentMetadata(),
        };
    }

    /// <summary>One installation: a database and the services that the pages use.</summary>
    private sealed class Computer : IDisposable
    {
        private readonly TestDbContextFactory _store = new();
        private readonly string _shared;

        public Computer(string files, string shared)
        {
            Files = files;
            _shared = shared;
            Directory.CreateDirectory(files);
            Directory.CreateDirectory(shared);
            var log = new LoggerConfiguration().CreateLogger();
            Db = _store.CreateContext();
            Keywords = new KeywordSearchService(Db, log);
            Documents = new DocumentService(
                Db, [new TextProcessor()], Mock.Of<ISettingsService>(), log, Vectors.Object, Keywords);
            Annotations = new AnnotationService(Db, log);
            Collections = new CollectionService(Db, log, Documents);
            Conversations = new ConversationService(Db, log);
            var documents = new Mock<IDocumentService>();
            documents.Setup(d => d.DeleteDocumentForSyncAsync(It.IsAny<long>(), It.IsAny<DateTime>())).Returns(async (long id, DateTime deletedAt) =>
            {
                if (BeforeDeletion is { } act) await act(id);
                return await Documents.DeleteDocumentForSyncAsync(id, deletedAt);
            });
            Sync = new SyncService(
                Db, log, new SyncTransport(log), Codec, new SyncConflictResolver(), documents.Object);
        }

        public string Files { get; }
        public AgentXDbContext Db { get; }
        public Mock<IVectorStore> Vectors { get; } = new();
        public KeywordSearchService Keywords { get; }
        public DocumentService Documents { get; }
        public AnnotationService Annotations { get; }
        public CollectionService Collections { get; }
        public ConversationService Conversations { get; }
        public SyncService Sync { get; }
        public PlainCodec Codec { get; } = new();

        /// <summary>What happens on this computer just before sync deletes a document.</summary>
        public Func<long, Task>? BeforeDeletion { get; set; }

        public SyncConfiguration Configuration() => new() { SyncFolderPath = _shared, EncryptionKey = "passphrase-123" };

        public Task JoinAsync() => Sync.ConfigureAsync(Configuration());

        /// <summary>Syncs only one collection from now on.</summary>
        public Task SelectAsync(long collectionId)
        {
            var config = Configuration();
            config.SyncScope = SyncScope.SelectedCollections;
            config.SelectedCollectionIds = collectionId.ToString();
            return Sync.ConfigureAsync(config);
        }

        public string[] Packages() => Directory.GetFiles(_shared, "*.axs");

        public async Task<long> ImportAsync(string name, string content, bool again = false)
        {
            var path = Path.Combine(Files, name);
            await File.WriteAllTextAsync(path, content);
            return again
                ? (await Documents.ImportFilesWithReportAsync([path], allowDuplicates: true)).Imported.Single().Id
                : (await Documents.ImportFileAsync(path)).Id;
        }

        /// <summary>Changes the file of a document and has it read again.</summary>
        public async Task EditAsync(long documentId, string name, string content)
        {
            await File.WriteAllTextAsync(Path.Combine(Files, name), content);
            await Documents.ReindexDocumentAsync(documentId);
        }

        public async Task ReadStateAsync(Action<JsonObject> read) =>
            read(JsonNode.Parse((await Db.UserSettings.AsNoTracking().SingleAsync(s => s.Key == "SyncState")).Value!)!.AsObject());

        public async Task ChangeStateAsync(Action<JsonObject> change)
        {
            var row = await Db.UserSettings.SingleAsync(s => s.Key == "SyncState");
            var state = JsonNode.Parse(row.Value!)!.AsObject();
            change(state);
            row.Value = state.ToJsonString();
            await Db.SaveChangesAsync();
        }

        public Task<DocumentEntity?> DocumentAsync(string name) =>
            Db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.FileName == name);

        public async Task IndexAsync(long documentId, string text)
        {
            Db.DocumentChunks.Add(new DocumentChunkEntity
            {
                DocumentId = documentId,
                ChunkIndex = 0,
                Content = text,
            });
            await Db.SaveChangesAsync();
            await Keywords.IndexDocumentChunksAsync(documentId);
        }

        public async Task<int> SearchAsync(string word) =>
            (await Keywords.SearchAsync(new AgentX.Core.Search.Models.SearchQuery { QueryText = word, MinScore = 0 })).Count;

        public async Task<long> AddNoteAsync(long documentId, string text) =>
            (await Annotations.CreateAnnotationAsync(documentId, null, 0, text.Length, text, "yellow", "a note")).Id;

        public Task<List<string>> NotesAsync() =>
            Db.Annotations.AsNoTracking().OrderBy(a => a.Id).Select(a => a.HighlightedText).ToListAsync();

        /// <summary>Makes the collections of a path like "Work/2026" and returns the id of the last.</summary>
        public async Task<long> AddCollectionAsync(string path)
        {
            long? parent = null;
            foreach (var name in path.Split('/'))
            {
                parent = (await Collections.CreateCollectionAsync(name, parentId: parent)).Id;
            }

            return parent!.Value;
        }

        public async Task<List<string>> CollectionsAsync() => [.. (await CollectionIdsAsync()).Keys];

        public async Task DeleteCollectionAsync(string path) =>
            await Collections.DeleteCollectionAsync((await CollectionIdsAsync())[path]);

        /// <summary>Files a document; <paramref name="at"/> sets the time of the collection's last change back.</summary>
        public async Task FileAsync(long documentId, string path, DateTime? at = null)
        {
            var id = (await CollectionIdsAsync())[path];
            await Collections.AddDocumentToCollectionAsync(documentId, id);
            if (at is { } time)
            {
                (await Db.Collections.FindAsync(id))!.UpdatedAt = time;
                await Db.SaveChangesAsync();
            }
        }

        public async Task<long> AddConversationAsync(string title, bool withMessage, long? parentId = null)
        {
            var now = DateTime.UtcNow;
            var conversation = new ConversationEntity
            {
                Title = title,
                ModelId = "m",
                CreatedAt = now,
                UpdatedAt = now,
                ParentConversationId = parentId,
            };
            Db.Conversations.Add(conversation);
            await Db.SaveChangesAsync();
            if (withMessage)
            {
                await Conversations.AddMessageAsync(conversation.Id, "user", "a question");
            }

            return conversation.Id;
        }

        public Task<List<string>> ConversationsAsync() =>
            Db.Conversations.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Title).ToListAsync();

        public async Task DeleteConversationAsync(string title) =>
            await Conversations.DeleteConversationAsync(
                (await Db.Conversations.AsNoTracking().SingleAsync(c => c.Title == title)).Id);

        public void Dispose()
        {
            Sync.StopAutoSyncAsync().GetAwaiter().GetResult();
            Db.Dispose();
            _store.Dispose();
        }

        private async Task<Dictionary<string, long>> CollectionIdsAsync() =>
            SyncNaturalKeys.CollectionKeysById(
                    (await Db.Collections.AsNoTracking().ToListAsync())
                        .Select(c => (c.Id, c.Name, ParentId: c.ParentCollectionId)).ToList())
                .ToDictionary(pair => pair.Value.Replace(SyncNaturalKeys.Separator, '/'), pair => pair.Key);
    }
}
