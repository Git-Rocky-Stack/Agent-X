using AgentX.Core.AI;

namespace AgentX.Core.Search;

/// <summary>What the search services do with the text of a query besides searching for it.</summary>
internal static class QueryText
{
    /// <summary>
    /// What stands between two words: spaces, and the punctuation of English and of Japanese and
    /// Chinese (its space, comma, full stop, quotes, title marks, brackets, and the full-width signs).
    /// </summary>
    public static readonly char[] Separators =
    [
        ' ', '\t', '\n', '\r', ',', '.', '!', '?', ';', ':', '(', ')', '[', ']', '{', '}', '"', '\'',
        '\u3000', '\u3001', '\u3002', '\u300C', '\u300D', '\u300E', '\u300F', '\u3010', '\u3011',
        '\u3008', '\u3009', '\u300A', '\u300B', '\u3014', '\u3015', '\u201C', '\u201D',
        '\uFF01', '\uFF08', '\uFF09', '\uFF0C', '\uFF1A', '\uFF1B', '\uFF1F'
    ];

    /// <summary>
    /// The words an excerpt is centered on. Words of one or two letters occur everywhere and are
    /// left out, except in Chinese and Japanese, where most words are that short. A question in these
    /// languages is one long word, so its parts are among them.
    /// </summary>
    public static IReadOnlyList<string> Words(string query) =>
        query
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(word => word.Length >= 3 || word.Any(TokenEstimator.IsCjk))
            .SelectMany(word => CjkText.Terms(word).Prepend(word))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
