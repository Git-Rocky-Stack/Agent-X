using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace AgentX.App.Controls;

/// <summary>
/// Lays its children out left to right and starts a new line when the next one does not fit.
/// For rows of keys and facts whose words are longer in some languages than in others: a plain
/// horizontal StackPanel runs out of the plate and clips them.
/// </summary>
public sealed partial class FlowPanel : Panel
{
    public static readonly DependencyProperty ColumnSpacingProperty = DependencyProperty.Register(
        nameof(ColumnSpacing), typeof(double), typeof(FlowPanel), new PropertyMetadata(0d, OnSpacingChanged));

    public static readonly DependencyProperty RowSpacingProperty = DependencyProperty.Register(
        nameof(RowSpacing), typeof(double), typeof(FlowPanel), new PropertyMetadata(0d, OnSpacingChanged));

    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private static void OnSpacingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((FlowPanel)d).InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        return Place(availableSize.Width, static (_, _) => { });
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize.Width, static (child, slot) => child.Arrange(slot));
        return finalSize;
    }

    /// <summary>Walks the lines at this width, hands every child its slot, and returns the space used.</summary>
    private Size Place(double width, Action<UIElement, Rect> put)
    {
        double x = 0, y = 0, widest = 0;
        var line = new List<UIElement>();

        foreach (var child in Children)
        {
            var wanted = child.DesiredSize;
            if (child.Visibility == Visibility.Collapsed)
            {
                put(child, new Rect(0, 0, 0, 0));
                continue;
            }

            if (line.Count > 0 && x + ColumnSpacing + wanted.Width > width + 0.5)
            {
                y += EndLine(line, y, put) + RowSpacing;
                x = 0;
            }

            x += (line.Count > 0 ? ColumnSpacing : 0) + wanted.Width;
            widest = Math.Max(widest, x);
            line.Add(child);
        }

        return new Size(widest, y + EndLine(line, y, put));
    }

    private double EndLine(List<UIElement> line, double y, Action<UIElement, Rect> put)
    {
        var height = line.Count == 0 ? 0 : line.Max(static child => child.DesiredSize.Height);
        double x = 0;
        foreach (var child in line)
        {
            put(child, new Rect(x, y, child.DesiredSize.Width, height));
            x += child.DesiredSize.Width + ColumnSpacing;
        }

        line.Clear();
        return height;
    }
}
