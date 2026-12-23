using System.Globalization;

namespace AgentX.App.Helpers;

/// <summary>Formats figures for <c>x:Bind</c>, which has no StringFormat of its own.</summary>
public static class Figures
{
    /// <summary>A count with the reader's own thousands separators: 13870 reads as 13,870.</summary>
    public static string Grouped(long value) => value.ToString("N0", CultureInfo.CurrentCulture);
}
