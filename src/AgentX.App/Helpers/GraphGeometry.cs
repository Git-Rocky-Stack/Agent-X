using AgentX.Core.Services.Intelligence.Models;

namespace AgentX.App.Helpers;

/// <summary>
/// Where the items of a graph stand on the glass: the whole graph fitted to its size and centered,
/// with items that would lie on each other moved apart.
/// </summary>
public sealed class GraphPlaces
{
    /// <summary>Glass left between two circles, so that a line from one to the other can be seen.</summary>
    private const double CircleGap = 10;

    /// <summary>How much further apart the items may stand along the longer side of the glass.</summary>
    private const double MostStretch = 1.5;

    /// <summary>A crowd too large for the glass never comes to rest; it is left as it is after this.</summary>
    private const int SpreadPasses = 60;

    private readonly Dictionary<GraphNode, (double X, double Y)> _places;

    private GraphPlaces(Dictionary<GraphNode, (double X, double Y)> places) => _places = places;

    /// <summary>Fits the nodes into a pane of the given size, with <paramref name="margin"/> free on every side.</summary>
    public static GraphPlaces For(IReadOnlyList<GraphNode> nodes, double width, double height, double margin)
    {
        var places = Fit(nodes, width, height, margin);
        Spread(nodes, places, width, height, margin);

        var byNode = new Dictionary<GraphNode, (double X, double Y)>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < nodes.Count; i++)
        {
            byNode[nodes[i]] = places[i];
        }

        return new GraphPlaces(byNode);
    }

    /// <summary>The node's place on a drawing that is <paramref name="zoom"/> times as large as the pane.</summary>
    public (double X, double Y) Place(GraphNode node, double zoom)
    {
        var (x, y) = _places[node];
        return (x * zoom, y * zoom);
    }

    private static (double X, double Y)[] Fit(IReadOnlyList<GraphNode> nodes, double width, double height, double margin)
    {
        if (nodes.Count == 0)
        {
            return [];
        }

        var (left, right) = (nodes.Min(node => node.X), nodes.Max(node => node.X));
        var (top, bottom) = (nodes.Min(node => node.Y), nodes.Max(node => node.Y));

        // A single node, or nodes in one line, have no extent to scale by
        var across = (width - (margin * 2)) / Math.Max(right - left, 1);
        var down = (height - (margin * 2)) / Math.Max(bottom - top, 1);
        var scale = Math.Min(across, down) * MostStretch;
        (across, down) = (Math.Min(across, scale), Math.Min(down, scale));

        return nodes
            .Select(node => (
                (width / 2) + ((node.X - ((left + right) / 2)) * across),
                (height / 2) + ((node.Y - ((top + bottom) / 2)) * down)))
            .ToArray();
    }

    private static void Spread(
        IReadOnlyList<GraphNode> nodes, (double X, double Y)[] places, double width, double height, double margin)
    {
        for (var pass = 0; pass < SpreadPasses; pass++)
        {
            var isAtRest = true;
            for (var i = 0; i < places.Length; i++)
            {
                for (var j = i + 1; j < places.Length; j++)
                {
                    var (x, y) = (places[j].X - places[i].X, places[j].Y - places[i].Y);
                    var distance = Math.Sqrt((x * x) + (y * y));
                    var push = (((nodes[i].Size + nodes[j].Size) / 2) + CircleGap - distance) / 2;
                    if (push <= 0.5)
                    {
                        continue;
                    }

                    // Two items on the same spot have no direction to part in; each pair gets its own
                    (x, y) = distance > 0.01 ? (x / distance, y / distance) : (Math.Cos(i + j), Math.Sin(i + j));
                    places[i] = Inside(places[i].X - (x * push), places[i].Y - (y * push));
                    places[j] = Inside(places[j].X + (x * push), places[j].Y + (y * push));
                    isAtRest = false;
                }
            }

            if (isAtRest)
            {
                return;
            }
        }

        (double X, double Y) Inside(double x, double y) => (
            Math.Clamp(x, margin, Math.Max(width - margin, margin)),
            Math.Clamp(y, margin, Math.Max(height - margin, margin)));
    }
}

/// <summary>
/// Keeps the names on a drawing readable: a name is placed only where no circle and no earlier name
/// stands, so the circles are reserved first and the important names go before the others.
/// </summary>
public sealed class LabelPlacer
{
    private const double Gap = 4;

    private readonly double _width;
    private readonly double _height;
    private readonly List<(double Left, double Top, double Right, double Bottom)> _taken = [];

    public LabelPlacer(double width, double height) => (_width, _height) = (width, height);

    public void ReserveCircle(double x, double y, double radius) =>
        _taken.Add((x - radius, y - radius, x + radius, y + radius));

    /// <summary>
    /// The top left corner for a name of the given size: under its circle, else above it, else beside
    /// it. Null when there is no free glass on any side.
    /// </summary>
    public (double Left, double Top)? TakePlaceFor(double x, double y, double radius, double width, double height)
    {
        // A name at the edge moves in rather than being cut
        var centered = Math.Clamp(x - (width / 2), 0, Math.Max(_width - width, 0));
        (double Left, double Top)[] sides =
        [
            (centered, y + radius + Gap),
            (centered, y - radius - Gap - height),
            (x + radius + Gap, y - (height / 2)),
            (x - radius - Gap - width, y - (height / 2)),
        ];

        foreach (var (left, top) in sides)
        {
            var (right, bottom) = (left + width, top + height);
            if (left < 0 || top < 0 || right > _width || bottom > _height
                || _taken.Any(area => left < area.Right && right > area.Left && top < area.Bottom && bottom > area.Top))
            {
                continue;
            }

            _taken.Add((left, top, right, bottom));
            return (left, top);
        }

        return null;
    }
}
