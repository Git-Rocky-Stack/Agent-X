namespace AgentX.App.Helpers;

/// <summary>
/// Width of a page's content column: the scroller's viewport, capped at the column's
/// MaxWidth. Bound to the column grid's MinWidth from XAML.
/// <para>
/// Why a helper exists for one line of arithmetic: a WinUI element with
/// <c>HorizontalAlignment="Stretch"</c> and a MaxWidth is arranged at the MaxWidth but
/// positioned where its content-sized self would be centered, so Weekly Digest and
/// Model Manager rendered up to 540px right of center and off the window (measured
/// 2026-09-06, reproduced on two Stretch variants). <c>Left</c> places the column
/// correctly but sizes it to its content. Binding MinWidth to <see cref="Fill"/> gives
/// both: the column is as wide as the cap allows, never wider than the viewport, and
/// starts on the same line as every other page.
/// </para>
/// </summary>
public static class ContentColumn
{
    /// <summary>The column width: <paramref name="viewportWidth"/> capped at <paramref name="maxWidth"/>.</summary>
    public static double Fill(double viewportWidth, double maxWidth)
    {
        if (double.IsNaN(viewportWidth) || double.IsInfinity(viewportWidth) || viewportWidth <= 0)
        {
            return 0;
        }

        return System.Math.Min(viewportWidth, maxWidth);
    }

    /// <summary>
    /// The width of a reading column, whose page margins lie outside it so that the text itself is
    /// <paramref name="maxWidth"/> wide.
    /// </summary>
    public static double FillInside(double viewportWidth, double maxWidth) => Fill(viewportWidth - PageMargins, maxWidth);

    /// <summary>The left and right margin of a page together (PaddingPage).</summary>
    private const double PageMargins = 72;
}
