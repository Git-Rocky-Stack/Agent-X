using System.Globalization;

namespace AgentX.Mobile.Models;

/// <summary>Dates as the lists show them. The desktop app sends UTC times.</summary>
internal static class DisplayText
{
    public static string Date(DateTime time) => Local(time).ToString("d", CultureInfo.CurrentCulture);

    /// <summary>"5m ago", as the desktop app writes it; a date from a week on.</summary>
    public static string TimeAgo(DateTime time)
    {
        var age = DateTime.Now - Local(time);
        return age switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalHours: < 1 } => $"{(int)age.TotalMinutes}m ago",
            { TotalDays: < 1 } => $"{(int)age.TotalHours}h ago",
            { TotalDays: < 7 } => $"{(int)age.TotalDays}d ago",
            _ => Date(time),
        };
    }

    private static DateTime Local(DateTime time) =>
        time.Kind == DateTimeKind.Local ? time : DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime();
}
