namespace AgentX.Tests.Helpers;

/// <summary>A clock that stands still in a chosen time zone, for code that asks which day it is.</summary>
internal sealed class FixedClock(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
{
    /// <summary>UTC-8, and UTC-7 from 2026-03-08 to 2026-11-01.</summary>
    public static readonly TimeZoneInfo Pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");

    /// <summary>The present moment, in a zone whose days are the days of the stored timestamps.</summary>
    public static FixedClock UtcNow => new(DateTimeOffset.UtcNow, TimeZoneInfo.Utc);

    public override TimeZoneInfo LocalTimeZone => zone;

    public override DateTimeOffset GetUtcNow() => now;
}
