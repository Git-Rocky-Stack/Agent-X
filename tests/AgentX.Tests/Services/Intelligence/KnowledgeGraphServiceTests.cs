using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Serilog.Core;
using Xunit;

namespace AgentX.Tests.Services.Intelligence;

public sealed class KnowledgeGraphServiceTests
{
    private static async Task SeedAsync(AgentX.Core.Data.AgentXDbContext db, int documents = 3)
    {
        var now = DateTime.UtcNow;
        var tag = new TagEntity { Name = "finance", CreatedAt = now };
        db.Tags.Add(tag);
        for (var i = 1; i <= documents; i++)
        {
            var doc = new DocumentEntity
            {
                FileName = $"doc{i}.md",
                FilePath = $"/docs/doc{i}.md",
                FileType = "md",
                ContentHash = $"h{i}",
                ImportedAt = now,
                FileModifiedAt = now,
                IndexingStatus = "completed",
            };
            doc.DocumentTags.Add(new DocumentTagEntity { Document = doc, Tag = tag });
            db.Documents.Add(doc);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task BuildGraphAsync_joins_documents_to_their_tag_and_to_each_other()
    {
        using var factory = new TestDbContextFactory();
        using var db = factory.CreateContext();
        await SeedAsync(db);

        var graph = await new KnowledgeGraphService(db, Logger.None).BuildGraphAsync();

        graph.Nodes.Where(n => n.NodeType == GraphNodeType.Document).Should().OnlyContain(n => n.FileType == "MD");
        graph.Nodes.Where(n => n.NodeType == GraphNodeType.Tag).Should().OnlyContain(n => n.FileType == null);
        graph.Edges.Should().Contain(e => e.SourceId.StartsWith("doc-") && e.TargetId.StartsWith("tag-"));
        graph.Edges.Should().Contain(e => e.SourceId.StartsWith("doc-") && e.TargetId.StartsWith("doc-"));
    }

    [Theory]
    [InlineData(50, 50 * 49 / 2)]
    [InlineData(51, 0)]
    public async Task BuildGraphAsync_joins_the_documents_of_a_large_group_through_the_group_alone(int documents, int pairs)
    {
        using var factory = new TestDbContextFactory();
        using var db = factory.CreateContext();
        await SeedAsync(db, documents);

        var graph = await new KnowledgeGraphService(db, Logger.None).BuildGraphAsync();

        graph.Edges.Count(e => e.TargetId.StartsWith("tag-")).Should().Be(documents);
        graph.Edges.Count(e => e.TargetId.StartsWith("doc-")).Should().Be(pairs);
    }

    [Fact]
    public async Task BuildGraphAsync_stops_when_cancelled()
    {
        using var factory = new TestDbContextFactory();
        using var db = factory.CreateContext();
        await SeedAsync(db);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => new KnowledgeGraphService(db, Logger.None).BuildGraphAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
