namespace AgentX.App.Controls;

/// <summary>One day on a <see cref="DayStrip"/>.</summary>
/// <param name="Count">How much happened that day.</param>
/// <param name="Tooltip">The date and the count, in the reader's language.</param>
public sealed record DayCount(int Count, string Tooltip);
