using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace AgentX.App.Controls;

/// <summary>
/// One lit bar per day on a <see cref="Display"/>, standing on a base line, the latest day at the right
/// end. The busiest day fills the height, so state its count beside the strip. Bars start and end on
/// whole pixels and the strip fills its width, so some are one pixel wider than others.
/// <para>
/// A screen reader gets the strip as one picture: give it its summary as the automation name.
/// </para>
/// </summary>
public sealed partial class DayStrip : Panel
{
    private const double Gap = 2;
    private const double BaseLine = 1;

    private readonly Rectangle _base = new() { Height = BaseLine };

    public DayStrip()
    {
        _base.SetBinding(Shape.FillProperty, new Binding { Source = this, Path = new PropertyPath(nameof(BaseLineBrush)) });
        Children.Add(_base);
    }

    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(
        nameof(Days), typeof(object), typeof(DayStrip),
        new PropertyMetadata(null, static (d, _) => ((DayStrip)d).BuildBars()));

    /// <summary>The days, oldest first.</summary>
    public IReadOnlyList<DayCount>? Days
    {
        get => GetValue(DaysProperty) as IReadOnlyList<DayCount>;
        set => SetValue(DaysProperty, value);
    }

    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(
        nameof(BarBrush), typeof(Brush), typeof(DayStrip), new PropertyMetadata(null));

    public Brush? BarBrush
    {
        get => (Brush?)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public static readonly DependencyProperty BaseLineBrushProperty = DependencyProperty.Register(
        nameof(BaseLineBrush), typeof(Brush), typeof(DayStrip), new PropertyMetadata(null));

    public Brush? BaseLineBrush
    {
        get => (Brush?)GetValue(BaseLineBrushProperty);
        set => SetValue(BaseLineBrushProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new StripPeer(this);

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(availableSize);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var days = Days ?? [];
        var pitch = days.Count == 0 ? 0 : (finalSize.Width + Gap) / days.Count;
        var room = Math.Max(0, finalSize.Height - BaseLine);
        var busiest = Math.Max(1, days.Count == 0 ? 0 : days.Max(day => day.Count));

        _base.Arrange(new Rect(0, room, finalSize.Width, BaseLine));
        for (var i = 0; i < days.Count; i++)
        {
            // The whole column answers the pointer; the bar inside it stands on the base line.
            var column = (Grid)Children[i + 1];
            var bar = (Rectangle)column.Children[0];
            bar.Height = days[i].Count <= 0 ? 0 : Math.Max(2, Math.Round(room * days[i].Count / busiest));
            var left = Math.Round(i * pitch);
            column.Arrange(new Rect(left, 0, Math.Max(1, Math.Round((i + 1) * pitch) - Gap - left), room));
        }

        return finalSize;
    }

    private void BuildBars()
    {
        while (Children.Count > 1) Children.RemoveAt(Children.Count - 1);

        foreach (var day in Days ?? [])
        {
            var bar = new Rectangle { VerticalAlignment = VerticalAlignment.Bottom, Height = 0 };
            bar.SetBinding(Shape.FillProperty, new Binding { Source = this, Path = new PropertyPath(nameof(BarBrush)) });

            var column = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            column.Children.Add(bar);
            ToolTipService.SetToolTip(column, day.Tooltip);
            Children.Add(column);
        }

        InvalidateMeasure();
        InvalidateArrange();
    }

    private sealed partial class StripPeer(DayStrip owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetClassNameCore() => nameof(DayStrip);

        protected override IList<AutomationPeer> GetChildrenCore() => [];
    }
}
