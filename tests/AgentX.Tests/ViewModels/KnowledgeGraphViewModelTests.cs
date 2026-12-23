using AgentX.App.ViewModels;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class KnowledgeGraphViewModelTests
{
    private readonly Mock<IKnowledgeGraphService> _graphService = new();

    /// <summary>
    /// Budget and Notes share the collection Plans and the tag money; Notes also has the tag old.
    /// Scan is on its own.
    /// </summary>
    private static KnowledgeGraphData Sample()
    {
        var graph = new KnowledgeGraphData
        {
            Nodes =
            [
                Node("doc-1", "Budget.pdf", GraphNodeType.Document, "PDF"),
                Node("doc-2", "Notes.md", GraphNodeType.Document, "MD"),
                Node("doc-3", "Scan.pdf", GraphNodeType.Document, "PDF"),
                Node("col-1", "Plans", GraphNodeType.Collection),
                Node("tag-1", "money", GraphNodeType.Tag),
                Node("tag-2", "old", GraphNodeType.Tag),
            ],
            Edges =
            [
                Edge("doc-1", "col-1", 1.5), Edge("doc-2", "col-1", 1.5),
                Edge("doc-1", "tag-1"), Edge("doc-2", "tag-1"), Edge("doc-2", "tag-2"),
                Edge("doc-1", "doc-2", 2),
            ],
        };
        foreach (var node in graph.Nodes)
        {
            node.ConnectionCount = graph.Edges.Count(edge => edge.SourceId == node.Id || edge.TargetId == node.Id);
        }

        return graph;
    }

    private static GraphNode Node(string id, string label, GraphNodeType type, string? fileType = null) =>
        new() { Id = id, Label = label, NodeType = type, FileType = fileType };

    private static GraphEdge Edge(string source, string target, double weight = 1) =>
        new() { SourceId = source, TargetId = target, Weight = weight };

    private async Task<KnowledgeGraphViewModel> LoadedAsync(KnowledgeGraphData? graph = null, string locale = "en-US")
    {
        _graphService
            .Setup(service => service.BuildGraphAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => graph ?? Sample());
        var viewModel = new KnowledgeGraphViewModel(_graphService.Object, ReswLocalization.For(locale));
        await viewModel.InitializeAsync();
        return viewModel;
    }

    private static IEnumerable<string> Names(GraphRowGroup group) => group.Rows.Select(row => row.Name);

    [Fact]
    public async Task The_whole_graph_lists_the_most_connected_items_and_those_that_stand_alone()
    {
        var viewModel = await LoadedAsync();

        viewModel.PlateTitle.Should().Be("Most connected");
        viewModel.PlateNote.Should().BeEmpty();
        viewModel.ConnectionSummary.Should().Be("Connections: 6");
        viewModel.LitNodeIds.Should().BeNull("nothing is picked, so no item stands out");

        viewModel.Groups.Should().HaveCount(2);
        viewModel.Groups[0].Title.Should().BeEmpty("the plate's title already says it");
        Names(viewModel.Groups[0]).Should().Equal("Notes.md", "Budget.pdf", "money", "Plans", "old");
        viewModel.Groups[0].Rows[0].Detail.Should().Be("Document, connections: 4");
        viewModel.Groups[1].Title.Should().Be("Not connected");
        Names(viewModel.Groups[1]).Should().Equal("Scan.pdf");
    }

    [Fact]
    public async Task Kinds_and_counts_are_in_the_users_language()
    {
        var viewModel = await LoadedAsync(locale: "de");

        viewModel.Groups[0].Rows[0].Detail.Should().Be("Dokument, Verbindungen: 4");
        viewModel.CaptionOf(viewModel.GraphData!.Nodes[3]).Should().Be("Sammlung, Verbindungen: 2");
    }

    [Fact]
    public async Task A_picked_document_lights_and_lists_what_it_is_connected_to()
    {
        var viewModel = await LoadedAsync();

        viewModel.SelectNodeCommand.Execute(viewModel.GraphData!.Nodes[0]);

        viewModel.PlateTitle.Should().Be("Document");
        viewModel.SelectedDetail.Should().Be("PDF, connections: 3");
        viewModel.IsDocumentSelected.Should().BeTrue();
        viewModel.LitNodeIds.Should().BeEquivalentTo("doc-1", "col-1", "tag-1", "doc-2");
        viewModel.Groups.Select(group => group.Title).Should().Equal("Collections", "Tags", "Documents");
        viewModel.Groups[2].Rows.Should().ContainSingle().Which.Detail.Should().Be("In common: 2");
        viewModel.Groups[0].Rows.Should().ContainSingle().Which.Detail.Should().Be("Connections: 2");
    }

    [Fact]
    public async Task Picking_the_picked_item_again_or_closing_it_goes_back_to_the_whole_graph()
    {
        var viewModel = await LoadedAsync();
        var plans = viewModel.GraphData!.Nodes[3];

        viewModel.SelectNodeCommand.Execute(plans);
        viewModel.SelectedDetail.Should().Be("Connections: 2");
        viewModel.IsDocumentSelected.Should().BeFalse();
        viewModel.SelectNodeCommand.Execute(plans);
        viewModel.SelectedNode.Should().BeNull();

        viewModel.SelectNodeCommand.Execute(plans);
        viewModel.ClearSelectionCommand.Execute(null);

        viewModel.LitNodeIds.Should().BeNull();
        viewModel.PlateTitle.Should().Be("Most connected");
    }

    [Fact]
    public async Task An_item_without_connections_says_so()
    {
        var viewModel = await LoadedAsync();

        viewModel.SelectNodeCommand.Execute(viewModel.GraphData!.Nodes[2]);

        viewModel.Groups.Should().BeEmpty();
        viewModel.PlateNote.Should().Be("Nothing is connected to it yet.");
        viewModel.LitNodeIds.Should().Equal("doc-3");
    }

    [Fact]
    public async Task A_search_lights_and_lists_its_matches_and_enter_picks_the_first()
    {
        var viewModel = await LoadedAsync();

        viewModel.SearchText = " o";

        viewModel.PlateTitle.Should().Be("Matches");
        viewModel.MatchCount.Should().Be("3");
        Names(viewModel.Groups.Single()).Should().Equal("old", "money", "Notes.md");
        viewModel.LitNodeIds.Should().BeEquivalentTo("tag-2", "tag-1", "doc-2");

        viewModel.SelectFirstMatchCommand.Execute(null);
        viewModel.SelectedNode!.Label.Should().Be("old");
        viewModel.MatchCount.Should().BeEmpty();

        viewModel.ClearSelectionCommand.Execute(null);
        viewModel.PlateTitle.Should().Be("Matches", "the search still stands in the field");
    }

    [Fact]
    public async Task A_new_search_lets_go_of_the_picked_item()
    {
        var viewModel = await LoadedAsync();
        viewModel.SelectNodeCommand.Execute(viewModel.GraphData!.Nodes[3]);

        viewModel.SearchText = "pdf";

        viewModel.SelectedNode.Should().BeNull();
        Names(viewModel.Groups.Single()).Should().Equal("Budget.pdf", "Scan.pdf");
    }

    [Fact]
    public async Task A_search_without_a_match_says_so_and_dims_nothing()
    {
        var viewModel = await LoadedAsync();

        viewModel.SearchText = "zebra";
        viewModel.SelectFirstMatchCommand.Execute(null);

        viewModel.SelectedNode.Should().BeNull();
        viewModel.Groups.Should().BeEmpty();
        viewModel.PlateNote.Should().Be("Nothing in the graph has this name.");
        viewModel.LitNodeIds.Should().BeNull();

        viewModel.SearchText = string.Empty;
        viewModel.PlateTitle.Should().Be("Most connected");
    }

    [Fact]
    public async Task The_view_goes_from_the_whole_graph_to_four_times_as_close()
    {
        var viewModel = await LoadedAsync();
        viewModel.ZoomOutCommand.CanExecute(null).Should().BeFalse("the whole graph is in view");
        viewModel.ResetZoomCommand.CanExecute(null).Should().BeFalse();

        while (viewModel.ZoomInCommand.CanExecute(null))
        {
            viewModel.ZoomInCommand.Execute(null);
        }

        viewModel.ZoomLevel.Should().Be(4);
        viewModel.ResetZoomCommand.Execute(null);
        viewModel.ZoomLevel.Should().Be(KnowledgeGraphViewModel.WholeGraph);
    }

    [Fact]
    public async Task A_refresh_keeps_the_picked_item_while_it_still_exists()
    {
        var viewModel = await LoadedAsync();
        var picked = viewModel.GraphData!.Nodes[0];
        viewModel.SelectNodeCommand.Execute(picked);

        await viewModel.RefreshGraphCommand.ExecuteAsync(null);

        viewModel.SelectedNode.Should().NotBeSameAs(picked).And.BeEquivalentTo(picked);

        _graphService
            .Setup(service => service.BuildGraphAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new KnowledgeGraphData { Nodes = [Node("doc-3", "Scan.pdf", GraphNodeType.Document, "PDF")] });
        await viewModel.RefreshGraphCommand.ExecuteAsync(null);

        viewModel.SelectedNode.Should().BeNull();
        Names(viewModel.Groups.Single()).Should().Equal("Scan.pdf");
    }

    [Fact]
    public async Task An_empty_vault_is_reported_only_once_it_was_read()
    {
        var viewModel = new KnowledgeGraphViewModel(_graphService.Object, ReswLocalization.For());
        viewModel.IsEmpty.Should().BeFalse();

        viewModel = await LoadedAsync(new KnowledgeGraphData());

        viewModel.IsEmpty.Should().BeTrue();
        viewModel.PlateNote.Should().NotBeEmpty();
    }

    [Fact]
    public async Task A_failed_build_says_so_and_keeps_the_graph_drawn_before()
    {
        var viewModel = await LoadedAsync();
        _graphService
            .Setup(service => service.BuildGraphAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("layout failed"));

        await viewModel.RefreshGraphCommand.ExecuteAsync(null);

        viewModel.LoadError.Should().Be("The graph could not be drawn. Choose Refresh to try again; the log has the reason.");
        viewModel.IsLoading.Should().BeFalse();
        viewModel.IsEmpty.Should().BeFalse();
        viewModel.GraphData!.Nodes.Should().HaveCount(6);
    }
}
