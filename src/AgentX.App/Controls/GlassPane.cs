using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace AgentX.App.Controls;

/// <summary>
/// The lens over a display: a diagonal reflection at the top left, a fainter second band, and light
/// along the top edge. The slant is the same on every display, so the shapes are worked out from the
/// size rather than stretched to it.
/// </summary>
public sealed partial class GlassPane : Canvas
{
    /// <summary>How far a reflection leans left for each unit it falls.</summary>
    private const double Lean = 0.47;

    private readonly Polygon _near = new() { Fill = Fade(new Point(0, 0), new Point(1, 0), 0x1A, 0x0D) };
    private readonly Polygon _far = new() { Fill = new SolidColorBrush(White(0x09)) };
    private readonly Rectangle _edge = new() { Fill = Fade(new Point(0, 0), new Point(0, 1), 0x1C, 0x00) };
    private readonly RectangleGeometry _clip = new();

    public GlassPane()
    {
        IsHitTestVisible = false;
        Clip = _clip;
        Children.Add(_near);
        Children.Add(_far);
        Children.Add(_edge);
        SizeChanged += (_, e) => Shape(e.NewSize.Width, e.NewSize.Height);
    }

    private void Shape(double width, double height)
    {
        _clip.Rect = new Rect(0, 0, width, height);
        _near.Points = Band(-height * Lean, width * 0.18, height);
        _far.Points = Band(width * 0.62, width * 0.80, height);
        _edge.Width = width;
        _edge.Height = Math.Min(height * 0.14, 24);
    }

    private static PointCollection Band(double left, double right, double height) =>
    [
        new(left, 0), new(right, 0), new(right - height * Lean, height), new(left - height * Lean, height),
    ];

    private static Color White(byte alpha) => Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF);

    private static LinearGradientBrush Fade(Point from, Point to, byte start, byte end) => new()
    {
        StartPoint = from,
        EndPoint = to,
        GradientStops =
        {
            new GradientStop { Color = White(start), Offset = 0 },
            new GradientStop { Color = White(end), Offset = 1 },
        },
    };
}
