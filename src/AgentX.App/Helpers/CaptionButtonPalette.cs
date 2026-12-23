namespace AgentX.App.Helpers;

/// <summary>
/// The theme tokens that paint the system caption buttons (minimize, maximize, close).
/// The system draws them over the extended title bar, so XAML bindings never reach them:
/// the colours are pushed to AppWindowTitleBar in code, and pushed again when the mode
/// changes. They sit on the chassis, which is dark in both modes, so the Chassis* tokens
/// hold the same light ink in both halves of Styles/Colors.xaml.
/// </summary>
public static class CaptionButtonPalette
{
    /// <summary>Resource keys for each caption-button state; each must resolve to a SolidColorBrush.</summary>
    public sealed record Tokens(
        string Foreground,
        string HoverForeground,
        string PressedForeground,
        string InactiveForeground,
        string HoverBackground,
        string PressedBackground);

    /// <summary>The mapping for both modes. Resting backgrounds stay transparent.</summary>
    public static readonly Tokens Hardware = new(
        Foreground: "ChassisTextBrush",
        HoverForeground: "ChassisTextHoverBrush",
        PressedForeground: "ChassisTextBrush",
        InactiveForeground: "ChassisTextIdleBrush",
        HoverBackground: "ChassisHoverBrush",
        PressedBackground: "ChassisPressedBrush");

    /// <summary>
    /// The tokens for the current contrast mode, or null under HighContrast. HighContrast
    /// is exempt from the hardware skin (DESIGN.md Theme Policy): null means every caption
    /// color is reset so the system draws the buttons in the user's contrast theme.
    /// </summary>
    public static Tokens? For(bool highContrast) => highContrast ? null : Hardware;
}
