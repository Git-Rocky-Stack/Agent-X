using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace AgentX.App.Controls;

/// <summary>
/// The head of a page: first its title, alone or in a stack with a line under it, then its keys.
/// The keys stand at the right on the title's line. Where the plate is too narrow for both, or the
/// words too long, they move below it: the name of the page is never cut.
/// </summary>
public sealed partial class PageHead : Panel
{
    private const double Gap = 16;
    private const double LineGap = 16;

    private bool _keysStandBelow;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2)
        {
            throw new InvalidOperationException("A page head holds its title and its keys.");
        }

        var (title, keys) = (Children[0], Children[1]);
        var width = availableSize.Width;

        keys.Measure(new Size(width, double.PositiveInfinity));
        var taken = keys.DesiredSize.Width > 0 ? keys.DesiredSize.Width + Gap : 0;

        // Unbounded, the name asks for all of its letters; a line below it may wrap and has no say.
        title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _keysStandBelow = taken > 0 && NameOf(title).DesiredSize.Width + taken > width;

        title.Measure(new Size(_keysStandBelow ? width : Math.Max(0, width - taken), double.PositiveInfinity));

        var (above, beside) = (title.DesiredSize.Height, keys.DesiredSize.Height);
        return new Size(
            double.IsInfinity(width) ? title.DesiredSize.Width + taken : width,
            _keysStandBelow ? above + LineGap + beside : Math.Max(above, beside));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (title, keys) = (Children[0], Children[1]);
        var (wanted, height) = (keys.DesiredSize.Width, keys.DesiredSize.Height);

        if (_keysStandBelow)
        {
            title.Arrange(new Rect(0, 0, finalSize.Width, title.DesiredSize.Height));
            keys.Arrange(new Rect(0, title.DesiredSize.Height + LineGap, Math.Min(wanted, finalSize.Width), height));
        }
        else
        {
            var taken = wanted > 0 ? wanted + Gap : 0;
            title.Arrange(new Rect(0, 0, Math.Max(0, finalSize.Width - taken), finalSize.Height));
            keys.Arrange(new Rect(Math.Max(0, finalSize.Width - wanted), 0, wanted, height));
        }

        return finalSize;
    }

    private static UIElement NameOf(UIElement title) =>
        title is Panel stack ? stack.Children.OfType<EngravedLabel>().First() : title;
}
