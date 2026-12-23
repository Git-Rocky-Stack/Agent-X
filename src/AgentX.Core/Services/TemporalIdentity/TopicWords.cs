using System.Text.RegularExpressions;

namespace AgentX.Core.Services.TemporalIdentity;

/// <summary>Finds the words of a text that can name a topic, and compares two texts by them.</summary>
internal static class TopicWords
{
    /// <summary>
    /// Words that name no topic on their own (function words, and words for the kind of text
    /// being written), so they never make a recorded view look related to a request.
    /// </summary>
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "about", "after", "again", "also", "been", "before", "being", "believe", "between", "both",
        "could", "does", "doing", "draft", "each", "email", "feel", "from", "have", "having", "here",
        "into", "just", "letter", "like", "make", "message", "more", "most", "much", "must", "need",
        "note", "only", "other", "over", "post", "really", "reply", "same", "should", "some", "such",
        "than", "that", "their", "them", "then", "there", "these", "they", "thing", "think", "this",
        "those", "through", "very", "want", "were", "what", "when", "where", "which", "while",
        "will", "with", "would", "write", "writing", "your",
    };

    private static readonly Regex Separators = new(@"[^\p{L}\p{Nd}]+", RegexOptions.CultureInvariant);

    /// <summary>
    /// The distinct lower-case words of <paramref name="text"/> that can name a topic: four
    /// letters or more, and not a <see cref="StopWords">stop word</see>.
    /// </summary>
    public static IReadOnlyList<string> In(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : Separators.Split(text.ToLowerInvariant())
                .Where(word => word.Length >= 4 && !StopWords.Contains(word))
                .Distinct(StringComparer.Ordinal)
                .ToList();

    /// <summary>Folds a plain plural ("rocks" matches "rock"); both sides of a comparison are folded alike.</summary>
    public static string Stem(string word) =>
        word.Length > 4 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)
            ? word[..^1]
            : word;

    /// <summary>How many of <paramref name="stems"/> occur in <paramref name="text"/>.</summary>
    public static int Shared(string? text, IReadOnlySet<string> stems) =>
        In(text).Select(Stem).Distinct(StringComparer.Ordinal).Count(stems.Contains);
}
