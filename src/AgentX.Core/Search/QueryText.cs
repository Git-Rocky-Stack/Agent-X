using AgentX.Core.AI;

namespace AgentX.Core.Search;

/// <summary>What the search services do with the text of a query besides searching for it.</summary>
internal static class QueryText
{
    private const int MaxLogLength = 80;

    /// <summary>
    /// The words an excerpt is centered on. Words of one or two letters occur everywhere and are
    /// left out, except in Chinese and Japanese, where most words are that short.
    /// </summary>
    public static IReadOnlyList<string> Words(string query) =>
        query
            .Split([' ', '\t', '\n', '\r', ',', '.', '!', '?', ';', ':', '"', '\'', '(', ')', '[', ']', '{', '}'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(word => word.Length >= 3 || word.Any(TokenEstimator.IsCjk))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The query in the length a log line has room for.</summary>
    public static string ForLog(string query) =>
        query.Length <= MaxLogLength ? query : query[..MaxLogLength] + "...";
}
