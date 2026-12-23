using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace AgentX.App.Controls;

/// <summary>
/// Holds pictures that follow the size of the control they lie under. A picture asks for its own
/// pixel size when it is measured, which would stretch the control; this panel asks for nothing.
/// </summary>
public sealed partial class Underlay : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(new Size(0, 0));
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Never measure here: that asks for another layout pass, and the pass never settles.
        foreach (var child in Children) child.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        return finalSize;
    }
}
