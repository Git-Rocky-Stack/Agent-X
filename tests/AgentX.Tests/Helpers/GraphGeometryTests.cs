using AgentX.App.Helpers;
using AgentX.Core.Services.Intelligence.Models;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

public sealed class GraphGeometryTests
{
    private static GraphNode At(double x, double y) => new() { X = x, Y = y, Size = 16 };

    [Fact]
    public void The_whole_graph_fits_inside_the_margin_and_is_centered()
    {
        GraphNode[] nodes = [At(-100, -100), At(100, 100)];

        var places = GraphPlaces.For(nodes, width: 480, height: 400, margin: 40);

        places.Place(nodes[0], zoom: 1).Should().Be((40d, 40d));
        places.Place(nodes[1], zoom: 1).Should().Be((440d, 360d));
    }

    [Fact]
    public void A_closer_view_is_a_larger_drawing()
    {
        GraphNode[] nodes = [At(-100, -100), At(100, 100)];

        GraphPlaces.For(nodes, 480, 400, 40).Place(nodes[1], zoom: 2).Should().Be((880d, 720d));
    }

    [Fact]
    public void A_graph_uses_the_length_of_the_glass_but_keeps_its_shape_recognizable()
    {
        GraphNode[] nodes = [At(-10, -100), At(10, 100)];

        // Down it fits 1.6 times, across it would fit 20 times; it is stretched to 2.4
        GraphPlaces.For(nodes, 480, 400, 40).Place(nodes[1], 1).Should().Be((264d, 360d));
    }

    [Fact]
    public void A_single_item_stands_in_the_middle()
    {
        var node = At(17, -3);

        GraphPlaces.For([node], 480, 400, 40).Place(node, 1).Should().Be((240d, 200d));
    }

    [Fact]
    public void Circles_do_not_lie_on_each_other()
    {
        // Three on one spot, one close by, and two far away that set the scale
        GraphNode[] nodes = [At(0, 0), At(0, 0), At(0, 0), At(1, 1), At(-100, -50), At(100, 50)];

        var places = GraphPlaces.For(nodes, 480, 400, 40);

        var pairs = from first in nodes
                    from second in nodes
                    where !ReferenceEquals(first, second)
                    select Distance(places.Place(first, 1), places.Place(second, 1));
        pairs.Should().OnlyContain(distance => distance > 16 + 8);
    }

    [Fact]
    public void A_crowd_stays_inside_the_glass()
    {
        var nodes = Enumerable.Range(0, 400).Select(_ => At(0, 0)).ToArray();

        var places = GraphPlaces.For(nodes, 480, 400, 40);

        nodes.Select(node => places.Place(node, 1))
            .Should().OnlyContain(place => place.X >= 40 && place.X <= 440 && place.Y >= 40 && place.Y <= 360);
    }

    [Fact]
    public void A_name_stands_on_the_first_free_side_of_its_circle()
    {
        var labels = new LabelPlacer(400, 400);
        labels.ReserveCircle(200, 200, 10);

        labels.TakePlaceFor(200, 200, 10, 80, 16).Should().Be((160d, 214d), "under the circle");
        labels.TakePlaceFor(200, 200, 10, 80, 16).Should().Be((160d, 170d), "above it");
        labels.TakePlaceFor(200, 200, 10, 80, 16).Should().Be((214d, 192d), "to its right");
        labels.TakePlaceFor(200, 200, 10, 80, 16).Should().Be((106d, 192d), "to its left");
        labels.TakePlaceFor(200, 200, 10, 80, 16).Should().BeNull("no side is free");
    }

    [Fact]
    public void A_name_keeps_off_other_circles()
    {
        var labels = new LabelPlacer(400, 400);
        labels.ReserveCircle(200, 200, 10);
        labels.ReserveCircle(230, 222, 10);

        labels.TakePlaceFor(200, 200, 10, 80, 16).Should().Be((160d, 170d));
    }

    [Fact]
    public void A_name_at_the_edge_moves_in()
    {
        var labels = new LabelPlacer(400, 400);
        labels.ReserveCircle(20, 390, 10);

        labels.TakePlaceFor(20, 390, 10, 80, 16).Should().Be((0d, 360d));
    }

    private static double Distance((double X, double Y) first, (double X, double Y) second) =>
        Math.Sqrt(Math.Pow(first.X - second.X, 2) + Math.Pow(first.Y - second.Y, 2));
}
