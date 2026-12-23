using System.Globalization;

namespace AgentX.App.Helpers;

/// <summary>
/// The capitals that engraving, keys and readout labels are set in. Texts are stored in ordinary
/// case, because Narrator speaks them and body copy shows them.
/// </summary>
public static class Capitals
{
    /// <summary>
    /// The text in the capitals of the app's language. .NET leaves the German sharp s small, which
    /// stands out as a lower-case letter in a word of capitals, so it is written SS.
    /// </summary>
    public static string Of(string? text) =>
        (text ?? string.Empty).ToUpper(CultureInfo.CurrentUICulture).Replace("\u00df", "SS", StringComparison.Ordinal);
}
