namespace AgentX.Mobile.Controls;

/// <summary>Cyan is what the machine reports; amber is what the user types.</summary>
public enum GlassTone
{
    Cyan,
    Amber,
}

/// <summary>A pane of dark glass in its bezel. Texts stand over it in the same grid cell.</summary>
public sealed class Glass : DrawnSurface
{
    public static readonly BindableProperty ToneProperty = Redraws(nameof(Tone), typeof(GlassTone), typeof(Glass), GlassTone.Cyan);

    public static readonly BindableProperty IsLitProperty = Redraws(nameof(IsLit), typeof(bool), typeof(Glass), false);

    private const float Bezel = 4;

    public GlassTone Tone
    {
        get => (GlassTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    /// <summary>Whether the field over this glass has the keyboard.</summary>
    public bool IsLit
    {
        get => (bool)GetValue(IsLitProperty);
        set => SetValue(IsLitProperty, value);
    }

    public override void Draw(ICanvas canvas, RectF area)
    {
        // The last unit of height is the light that the well's lower lip catches.
        var well = new RectF(area.X, area.Y, area.Width, area.Height - 1);
        Line(canvas, Finish == Finish.Dark ? "#33FFFFFF" : "#D9FFFFFF", area.Left + 4, area.Bottom - 0.5f, area.Right - 4);

        Fill(canvas, Down((0, "#23262A"), (0.45f, "#0A0B0C"), (1, "#131517")), well, 6);

        var pane = well.Inflate(-Bezel, -Bezel);
        Fill(canvas, Tone == GlassTone.Cyan
            ? From(0.5, 0.45, 0.8, (0, "#0D303C"), (0.55f, "#072029"), (1, "#030F14"))
            : From(0.5, 0.45, 0.8, (0, "#2E1D05"), (0.55f, "#1E1303"), (1, "#0C0701")), pane, 3);

        if (!IsLit)
            return;

        canvas.StrokeColor = Color.FromArgb("#58C7FF");
        canvas.StrokeSize = 2;
        canvas.DrawRoundedRectangle(well.Inflate(-1, -1), 5);
    }
}
