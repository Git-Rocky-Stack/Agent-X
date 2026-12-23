using AgentX.Core.Services.Intelligence.Models;

namespace AgentX.App.Helpers;

/// <summary>Where the items of a graph stand on the glass: the whole graph fitted to its size and centered.</summary>
public readonly record struct GraphFit(double Scale, double OffsetX, double OffsetY)
{
    /// <summary>Fits the nodes into a pane of the given size, with <paramref name="margin"/> free on every side.</summary>
    public static GraphFit For(IReadOnlyCollection<GraphNode> nodes, double width, double height, double margin)
    {
        if (nodes.Count == 0)
        {
            return new GraphFit(1, width / 2, height / 2);
        }

        var (left, right) = (nodes.Min(node => node.X), nodes.Max(node => node.X));
        var (top, bottom) = (nodes.Min(node => node.Y), nodes.Max(node => node.Y));

        // A single node, or nodes in one line, have no extent to scale by
        var scale = Math.Min(
            (width - (margin * 2)) / Math.Max(right - left, 1),
            (height - (margin * 2)) / Math.Max(bottom - top, 1));

        return new GraphFit(
            scale,
            (width / 2) - ((left + right) / 2 * scale),
            (height / 2) - ((top + bottom) / 2 * scale));
    }

    /// <summary>The node's place on a drawing that is <paramref name="zoom"/> times as large as the pane.</summary>
    public (double X, double Y) Place(GraphNode node, double zoom) =>
        (((node.X * Scale) + OffsetX) * zoom, ((node.Y * Scale) + OffsetY) * zoom);
}

/// <summary>
/// Keeps the names on a drawing readable: a name is placed only where no earlier one stands, so the
/// important ones go first.
/// </summary>
public sealed class LabelPlacer
{
    private readonly List<(double Left, double Top, double Right, double Bottom)> _taken = [];

    /// <summary>Takes the area for a name; false when another name already stands in it.</summary>
    public bool TryTake(double left, double top, double width, double height)
    {
        var (right, bottom) = (left + width, top + height);
        if (_taken.Any(area => left < area.Right && right > area.Left && top < area.Bottom && bottom > area.Top))
        {
            return false;
        }

        _taken.Add((left, top, right, bottom));
        return true;
    }
}
