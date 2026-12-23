namespace AgentX.Mobile.Controls;

/// <summary>
/// The body of a <see cref="Key"/>: a rubber cap standing in its well. The lit cap is the one key a
/// page is for; a latching cap carries a slit that is lit, and stays down, while it is on.
/// </summary>
public sealed class KeyFace : DrawnSurface
{
    public static readonly BindableProperty IsLitProperty = Redraws(nameof(IsLit), typeof(bool), typeof(KeyFace), false);

    public static readonly BindableProperty HasSlitProperty = Redraws(nameof(HasSlit), typeof(bool), typeof(KeyFace), false);

    public static readonly BindableProperty IsOnProperty = Redraws(nameof(IsOn), typeof(bool), typeof(KeyFace), false);

    public static readonly BindableProperty IsDownProperty = Redraws(nameof(IsDown), typeof(bool), typeof(KeyFace), false);

    /// <summary>How far a cap travels into its well.</summary>
    public const float Travel = 3;

    public bool IsLit
    {
        get => (bool)GetValue(IsLitProperty);
        set => SetValue(IsLitProperty, value);
    }

    public bool HasSlit
    {
        get => (bool)GetValue(HasSlitProperty);
        set => SetValue(HasSlitProperty, value);
    }

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    public bool IsDown
    {
        get => (bool)GetValue(IsDownProperty);
        set => SetValue(IsDownProperty, value);
    }

    public override void Draw(ICanvas canvas, RectF area)
    {
        var well = new RectF(area.X, area.Y, area.Width, area.Height - 1);
        Line(canvas, Finish == Finish.Dark ? "#33FFFFFF" : "#D9FFFFFF", area.Left + 6, area.Bottom - 0.5f, area.Right - 6);
        Fill(canvas, Down((0, "#050506"), (1, "#17181A")), well, 8);

        var cap = new RectF(well.X + 3, well.Y + 3, well.Width - 6, well.Height - 10);
        if (IsDown || IsOn)
            cap = cap.Offset(0, Travel);

        Fill(canvas, IsLit
            ? From(0.5, 0.5, 0.75, (0, "#1A7BA3"), (0.58f, "#126285"), (1, "#0A3A4F"))
            : From(0.5, 0.32, 0.8, (0, "#34383C"), (0.58f, "#2D3034"), (1, "#1B1D20")), cap, 6);
        Fill(canvas, Down((0, "#26FFFFFF"), (0.14f, "#1AFFFFFF"), (0.44f, "#00FFFFFF"), (0.8f, "#00000000"), (1, "#80000000")), cap, 6);
        if (IsDown || IsOn)
            Fill(canvas, new SolidPaint(Color.FromArgb("#33000000")), cap, 6);

        canvas.StrokeColor = Color.FromArgb("#B8000000");
        canvas.StrokeSize = 1;
        canvas.DrawRoundedRectangle(cap.Inflate(-0.5f, -0.5f), 6);
        Line(canvas, "#42FFFFFF", cap.Left + 6, cap.Top + 1.5f, cap.Right - 6);

        if (HasSlit)
            DrawSlit(canvas, cap);
    }

    private void DrawSlit(ICanvas canvas, RectF cap)
    {
        var slit = new RectF(cap.Center.X - 10, cap.Top + 8, 20, 4);
        canvas.SaveState();
        if (IsOn)
            canvas.SetShadow(new SizeF(0, 0), 6, Color.FromArgb("#5DFF93"));
        Fill(canvas, new SolidPaint(Color.FromArgb(IsOn ? "#5DFF93" : "#08090A")), slit, 2);
        canvas.RestoreState();
    }
}
