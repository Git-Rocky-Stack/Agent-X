using System.Globalization;
using Serilog.Core;
using Serilog.Events;

namespace AgentX.Core.Observability;

/// <summary>
/// Keeps the user's own words out of the log files. The files are plain text beside a database that
/// may be encrypted, and users are asked to attach them to problem reports.
/// <para>
/// A search, a question, a message or a title is replaced by its length. That is decided by the name
/// of the log property, so it holds for every line that uses one of <see cref="Names"/>.
/// </para>
/// </summary>
public sealed class UserTextLogEnricher : ILogEventEnricher
{
    /// <summary>The names of the log properties that carry what the user or a model wrote.</summary>
    public static IReadOnlySet<string> Names { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "Query", "QueryText", "FocusQuery", "Question", "Title",
        "DocumentTitle", "BranchLabel"
    };

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        foreach (var name in Names)
        {
            if (logEvent.Properties.TryGetValue(name, out var value)
                && value is ScalarValue { Value: string text })
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, new ScalarValue(
                    string.Create(CultureInfo.InvariantCulture, $"[{text.Length} characters]"))));
            }
        }
    }
}
