using AgentX.App.Helpers;
using AgentX.Core.Services.Intelligence.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace AgentX.App.Controls;

/// <summary>
/// The mark of a kind of item in the Knowledge Graph: a disc for a document, a square for a
/// collection, a diamond for a tag. Each kind also has its own light, but the form tells them apart
/// for a reader who does not see the difference, and in High Contrast, where all three are one color.
/// </summary>
public sealed class GraphMark : Grid
{
    // A square and a diamond that look as large as the disc beside them
    private const double SquareSide = 0.9;
    private const double DiamondWidth = 1.2;

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(GraphNodeType), typeof(GraphMark), new PropertyMetadata(GraphNodeType.Document, OnChanged));

    public static readonly DependencyProperty DiameterProperty = DependencyProperty.Register(
        nameof(Diameter), typeof(double), typeof(GraphMark), new PropertyMetadata(10d, OnChanged));

    public static readonly DependencyProperty HasEdgeProperty = DependencyProperty.Register(
        nameof(HasEdge), typeof(bool), typeof(GraphMark), new PropertyMetadata(false, OnChanged));

    public GraphMark()
    {
        Show();
        ActualThemeChanged += (_, _) => Show();
    }

    public GraphNodeType Kind
    {
        get => (GraphNodeType)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>The width of a disc; the other forms are cut to look as large.</summary>
    public double Diameter
    {
        get => (double)GetValue(DiameterProperty);
        set => SetValue(DiameterProperty, value);
    }

    /// <summary>A dark edge, for a mark that stands on a plate and not on the glass.</summary>
    public bool HasEdge
    {
        get => (bool)GetValue(HasEdgeProperty);
        set => SetValue(HasEdgeProperty, value);
    }

    /// <summary>The light of a kind. The glass is dark in both finishes, so these are display tones.</summary>
    public static Brush? LightOf(GraphNodeType kind) => ThemeResources.Brush(kind switch
    {
        GraphNodeType.Document => "LcdPhosphorBrush",
        GraphNodeType.Collection => "GraphCollectionBrush",
        _ => "LcdAmberBrush",
    });

    /// <summary>The form of a kind, drawn as large as a disc of <paramref name="diameter"/> looks.</summary>
    public static Shape FormOf(GraphNodeType kind, double diameter)
    {
        var (form, size) = kind switch
        {
            GraphNodeType.Document => (new Ellipse(), diameter),
            GraphNodeType.Collection => (new Rectangle(), diameter * SquareSide),
            _ => ((Shape)new Polygon { Points = [new(1, 0), new(2, 1), new(1, 2), new(0, 1)], Stretch = Stretch.Fill },
                diameter * DiamondWidth),
        };
        (form.Width, form.Height) = (size, size);
        return form;
    }

    private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((GraphMark)sender).Show();

    private void Show()
    {
        var form = FormOf(Kind, Diameter);
        form.Fill = LightOf(Kind);
        if (HasEdge)
        {
            form.Stroke = ThemeResources.Brush("MilledLineLowBrush");
            form.StrokeThickness = 1;
        }

        Children.Clear();
        Children.Add(form);
    }
}
