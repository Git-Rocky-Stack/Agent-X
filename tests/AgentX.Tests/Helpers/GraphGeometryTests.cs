using AgentX.App.Helpers;
using AgentX.Core.Services.Intelligence.Models;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

public sealed class GraphGeometryTests
{
    private static GraphNode At(double x, double y) => new() { X = x, Y = y };

    [Fact]
    public void The_whole_graph_fits_inside_the_margin_and_is_centered()
    {
        GraphNode[] nodes = [At(-100, -50), At(100, 50)];

        var fit = GraphFit.For(nodes, width: 480, height: 400, margin: 40);

        fit.Place(nodes[0], zoom: 1).Should().Be((40, 100));
        fit.Place(nodes[1], zoom: 1).Should().Be((440, 300));
    }

    [Fact]
    public void A_closer_view_is_a_larger_drawing()
    {
        GraphNode[] nodes = [At(-100, -50), At(100, 50)];

        GraphFit.For(nodes, 480, 400, 40).Place(nodes[1], zoom: 2).Should().Be((880, 600));
    }

    [Fact]
    public void A_single_item_stands_in_the_middle()
    {
        var node = At(17, -3);

        GraphFit.For([node], 480, 400, 40).Place(node, 1).Should().Be((240, 200));
    }

    [Fact]
    public void A_name_is_not_placed_on_top_of_another()
    {
        var labels = new LabelPlacer();

        labels.TryTake(0, 0, 100, 18).Should().BeTrue();
        labels.TryTake(90, 10, 100, 18).Should().BeFalse();
        labels.TryTake(100, 0, 100, 18).Should().BeTrue("names may stand edge to edge");
        labels.TryTake(90, 18, 100, 18).Should().BeTrue();
    }
}
