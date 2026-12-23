using Microsoft.Maui.Graphics.Platform;
using IImage = Microsoft.Maui.Graphics.IImage;

namespace AgentX.Mobile.Controls;

/// <summary>A plate of brushed metal, held by a screw in each corner.</summary>
public sealed class Plate : DrawnSurface
{
    public static readonly BindableProperty HasScrewsProperty = Redraws(nameof(HasScrews), typeof(bool), typeof(Plate), true);

    private const float GrainSize = 320;
    private const float ScrewSize = 14;
    private const float ScrewInset = 8;

    private static readonly Lazy<IImage> DarkGrain = new(() => Art("grain-dark"));
    private static readonly Lazy<IImage> LightGrain = new(() => Art("grain-light"));
    private static readonly Lazy<IImage[]> Screws = new(() => [Art("screw-1"), Art("screw-2"), Art("screw-3"), Art("screw-4")]);

    public bool HasScrews
    {
        get => (bool)GetValue(HasScrewsProperty);
        set => SetValue(HasScrewsProperty, value);
    }

    public override void Draw(ICanvas canvas, RectF area)
    {
        var dark = Finish == Finish.Dark;

        Fill(canvas, dark
            ? Down((0, "#3A3D41"), (0.26f, "#2A2C2F"), (1, "#1D1F22"))
            : Down((0, "#E0E2E5"), (0.26f, "#C4C7CB"), (1, "#A6AAAF")), area, 2);

        canvas.SaveState();
        canvas.ClipRectangle(area);
        var grain = (dark ? DarkGrain : LightGrain).Value;
        for (var y = area.Top; y < area.Bottom; y += GrainSize)
        {
            for (var x = area.Left; x < area.Right; x += GrainSize)
                canvas.DrawImage(grain, x, y, GrainSize, GrainSize);
        }

        canvas.RestoreState();

        Line(canvas, dark ? "#33FFFFFF" : "#F2FFFFFF", area.Left, area.Top + 0.5f, area.Right);
        Line(canvas, dark ? "#CC000000" : "#8C000000", area.Left, area.Bottom - 0.5f, area.Right);

        if (HasScrews)
            DrawScrews(canvas, area);
    }

    private static void DrawScrews(ICanvas canvas, RectF area)
    {
        var right = area.Right - ScrewInset - ScrewSize;
        var bottom = area.Bottom - ScrewInset - ScrewSize;
        (float X, float Y)[] corners =
        [
            (area.Left + ScrewInset, area.Top + ScrewInset), (right, area.Top + ScrewInset),
            (area.Left + ScrewInset, bottom), (right, bottom),
        ];

        for (var i = 0; i < corners.Length; i++)
            canvas.DrawImage(Screws.Value[i], corners[i].X, corners[i].Y, ScrewSize, ScrewSize);
    }

    private static IImage Art(string name)
    {
        using var stream = typeof(Plate).Assembly.GetManifestResourceStream($"{name}.png")
            ?? throw new InvalidOperationException($"The app was built without the art {name}.png.");
        return PlatformImage.FromStream(stream);
    }
}
