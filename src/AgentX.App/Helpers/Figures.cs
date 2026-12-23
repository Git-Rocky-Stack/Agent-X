using System.Globalization;

namespace AgentX.App.Helpers;

/// <summary>Formats figures the reader's own way, for view models and for <c>x:Bind</c>, which has no StringFormat.</summary>
public static class Figures
{
    /// <summary>A count with the reader's own thousands separators: 13870 reads as 13,870.</summary>
    public static string Grouped(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>A share out of a hundred, whole: 66.7 reads as 67%.</summary>
    public static string Percent(double share) => (share / 100).ToString("P0", CultureInfo.CurrentCulture);
}
