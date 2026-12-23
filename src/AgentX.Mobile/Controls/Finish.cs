namespace AgentX.Mobile.Controls;

/// <summary>The metal's finish. It follows the phone's light or dark setting; glass, rubber and LEDs do not change.</summary>
public enum Finish
{
    Dark,
    Light,
}

/// <summary>
/// A surface that is drawn rather than composed. The values are those of the desktop app's
/// Styles/Hardware.xaml, so the two apps are cut from the same metal; DESIGN.md describes them.
/// </summary>
public abstract class DrawnSurface : GraphicsView, IDrawable
{
    public static readonly BindableProperty FinishProperty = Redraws(nameof(Finish), typeof(Finish), typeof(DrawnSurface), Finish.Dark);

    protected DrawnSurface()
    {
        Drawable = this;
        InputTransparent = true;
        this.SetAppTheme(FinishProperty, Finish.Light, Finish.Dark);
    }

    public Finish Finish
    {
        get => (Finish)GetValue(FinishProperty);
        set => SetValue(FinishProperty, value);
    }

    public abstract void Draw(ICanvas canvas, RectF area);

    /// <summary>A surface lies behind something and takes that one's size. A GraphicsView asks for all the room there is.</summary>
    protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
    {
        base.MeasureOverride(widthConstraint, heightConstraint);
        return Size.Zero;
    }

    /// <summary>A property whose change draws the surface anew.</summary>
    protected static BindableProperty Redraws(string name, Type type, Type owner, object defaultValue) =>
        BindableProperty.Create(name, type, owner, defaultValue,
            propertyChanged: (surface, _, _) => ((DrawnSurface)surface).Invalidate());

    protected static LinearGradientPaint Down(params (float Offset, string Color)[] stops) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops = Stops(stops),
    };

    protected static RadialGradientPaint From(double x, double y, double radius, params (float Offset, string Color)[] stops) => new()
    {
        Center = new Point(x, y),
        Radius = radius,
        GradientStops = Stops(stops),
    };

    protected static void Fill(ICanvas canvas, Paint paint, RectF area, float radius)
    {
        canvas.SetFillPaint(paint, area);
        canvas.FillRoundedRectangle(area, radius);
    }

    protected static void Line(ICanvas canvas, string color, float left, float y, float right)
    {
        canvas.StrokeColor = Color.FromArgb(color);
        canvas.StrokeSize = 1;
        canvas.DrawLine(left, y, right, y);
    }

    private static PaintGradientStop[] Stops((float Offset, string Color)[] stops) =>
        [.. stops.Select(stop => new PaintGradientStop(stop.Offset, Color.FromArgb(stop.Color)))];
}
