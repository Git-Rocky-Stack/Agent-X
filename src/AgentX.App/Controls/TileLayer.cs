using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace AgentX.App.Controls;

/// <summary>
/// Repeats one picture across whatever space it is given: the grain on a plate, the pixel raster on
/// a display. WinUI's ImageBrush can only stretch. It asks for no room of its own, and each tile is
/// laid one image pixel to one screen pixel, so the texture stays sharp at any display scale.
/// </summary>
public sealed partial class TileLayer : Panel
{
    private readonly RectangleGeometry _clip = new();

    public TileLayer()
    {
        IsHitTestVisible = false;
        Clip = _clip;
        SizeChanged += (_, e) => Lay(e.NewSize);
    }

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(ImageSource), typeof(TileLayer),
        new PropertyMetadata(null, static (d, _) => ((TileLayer)d).Repaint()));

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>The picture's width and height in pixels. Tiles are square.</summary>
    public int TilePixels { get; set; } = 256;

    private double TileSize => TilePixels / (XamlRoot?.RasterizationScale ?? 1);

    protected override Size MeasureOverride(Size availableSize)
    {
        var tile = new Size(TileSize, TileSize);
        foreach (var child in Children) child.Measure(tile);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = TileSize;
        var columns = Columns(finalSize);
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(i % columns * size, i / columns * size, size, size));
        }
        return finalSize;
    }

    private int Columns(Size size) => Math.Max(1, (int)Math.Ceiling(size.Width / TileSize));

    private void Lay(Size size)
    {
        _clip.Rect = new Rect(0, 0, size.Width, size.Height);
        var needed = Columns(size) * (int)Math.Ceiling(size.Height / TileSize);
        while (Children.Count > needed) Children.RemoveAt(Children.Count - 1);
        while (Children.Count < needed) Children.Add(new Image { Source = Source, Stretch = Stretch.Fill });
        InvalidateArrange();
    }

    private void Repaint()
    {
        foreach (var child in Children) ((Image)child).Source = Source;
    }
}
