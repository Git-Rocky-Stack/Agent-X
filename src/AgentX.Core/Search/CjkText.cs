using System.Text;

namespace AgentX.Core.Search;

/// <summary>
/// Japanese and Chinese for the keyword index. They are written without spaces, so FTS5 takes a
/// whole sentence for one word and finds nothing inside it. Each character is set apart instead, and
/// a word is searched for as its characters in a row. Korean has spaces and is left alone.
/// </summary>
internal static class CjkText
{
    /// <summary>Stands around each character in the index. A control character: no document shows it.</summary>
    public const char Separator = '\u001F';

    /// <summary>
    /// The most terms one query has from Japanese and Chinese text. Each costs time, and a search
    /// holds the database; a pasted page would have thousands.
    /// </summary>
    public const int MostTerms = 100;

    /// <summary>A word up to this many letters has to be in a passage as it was typed.</summary>
    private const int LongestExactWord = 4;

    /// <summary>The object particle; no word is written with it.</summary>
    private const char Wo = '\u3092';

    /// <summary>
    /// Pairs of hiragana that are grammar, as "of the" is in English. The others stay: many nouns
    /// are written in hiragana.
    /// </summary>
    private static readonly HashSet<string> GrammarPairs =
    [
        // desu, masu and their forms
        .. "\u3067\u3059 \u3059\u304B \u3067\u3057 \u3057\u3087 \u3087\u3046 \u3046\u304B \u307E\u3059 \u307E\u305B \u305B\u3093 \u307E\u3057 \u3057\u305F".Split(' '),
        // suru, iru, aru, naru and their forms
        .. "\u3057\u3066 \u3059\u308B \u3055\u308C \u308C\u308B \u308C\u305F \u308C\u3066 \u3066\u3044 \u3044\u308B \u3044\u305F \u3044\u307E \u3042\u308B \u3042\u308A \u308A\u307E \u306A\u308B \u306A\u3063 \u3063\u305F \u3063\u3066".Split(' '),
        // kara, made, yori and other particles
        .. "\u304B\u3089 \u307E\u3067 \u3088\u308A \u306E\u3067 \u306E\u306B \u306B\u306F \u3067\u306F \u3068\u306F \u3078\u306E \u3067\u306E \u3068\u306E \u306F\u3042 \u304C\u3042 \u308B\u306E \u305F\u306E".Split(' '),
        // koto, mono, tame, you, to iu, kudasai
        .. "\u3053\u3068 \u3082\u306E \u305F\u3081 \u3088\u3046 \u3068\u3044 \u3044\u3046 \u304F\u3060 \u3060\u3055 \u3055\u3044".Split(' '),
        // kono, sono, dono, dou, nani, itsu, doko, dare
        .. "\u3053\u306E \u305D\u306E \u3042\u306E \u3069\u306E \u3069\u3046 \u306A\u306B \u3044\u3064 \u3069\u3053 \u3060\u308C".Split(' '),
    ];

    private static readonly (int First, int Last)[] Hiragana = [(0x3041, 0x3096), (0x309D, 0x309F)];

    /// <summary>With the long mark, but not the middle dot, which stands between two words.</summary>
    private static readonly (int First, int Last)[] Katakana =
        [(0x30A1, 0x30FA), (0x30FC, 0x30FF), (0x31F0, 0x31FF), (0xFF66, 0xFF9F)];

    /// <summary>Ideographs, the marks that stand for one, and the rare ones outside the basic plane.</summary>
    private static readonly (int First, int Last)[] Han =
        [(0x3005, 0x3007), (0x3400, 0x4DBF), (0x4E00, 0x9FFF), (0xF900, 0xFAFF), (0x20000, 0x3FFFF)];

    /// <summary>What SQLite's GLOB finds a text with one of the characters by.</summary>
    public static string GlobPattern { get; } =
        "*[" + string.Concat(Hiragana.Concat(Katakana).Concat(Han).Select(range =>
            $"{char.ConvertFromUtf32(range.First)}-{char.ConvertFromUtf32(range.Last)}")) + "]*";

    /// <summary>The text for the index: every Japanese or Chinese character between separators.</summary>
    public static string Separate(string text)
    {
        if (!Has(text))
        {
            return text;
        }

        var separated = new StringBuilder(text.Length * 2);
        foreach (var rune in text.EnumerateRunes())
        {
            if (!IsCjk(rune))
            {
                separated.Append(rune);
                continue;
            }

            if (separated.Length > 0 && separated[^1] != Separator)
            {
                separated.Append(Separator);
            }

            separated.Append(rune).Append(Separator);
        }

        return separated.ToString();
    }

    /// <summary>The text as it was before <see cref="Separate"/>.</summary>
    public static string Join(string text) =>
        text.Contains(Separator) ? text.Replace(Separator.ToString(), string.Empty, StringComparison.Ordinal) : text;

    /// <summary>
    /// What to search for when a user typed <paramref name="word"/>. A short word stays whole. A
    /// longer one is a compound or a sentence: it becomes the words whose ends can be seen (Latin
    /// letters, digits, katakana) and every two neighbours, without the grammar unless there is
    /// nothing else.
    /// </summary>
    public static IReadOnlyList<string> Terms(string word)
    {
        if (!Has(word) || word.EnumerateRunes().Count(Rune.IsLetterOrDigit) <= LongestExactWord)
        {
            return [word];
        }

        var terms = new List<string>();
        var grammar = new List<string>();
        Unit? previous = null;
        foreach (var unit in Units(word))
        {
            if (previous is { } left && unit is { } right)
            {
                var pair = left.Text + right.Text;
                (IsGrammar(pair) ? grammar : terms).Add(pair);
            }

            if (unit is { IsWord: true } whole)
            {
                terms.Add(whole.Text);
            }

            previous = unit;
        }

        return (terms.Count > 0 ? terms : grammar).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// At most <see cref="MostTerms"/> of the Japanese and Chinese terms, and all others. The ones
    /// without hiragana say most and go first; what is left out is spread over the whole text.
    /// </summary>
    public static IReadOnlyList<string> Limit(IReadOnlyList<string> terms)
    {
        var cjk = terms.Where(Has).ToList();
        if (cjk.Count <= MostTerms)
        {
            return terms;
        }

        var byHiragana = cjk.ToLookup(term => term.EnumerateRunes().Any(rune => Is(Hiragana, rune)));
        var kept = Spread(byHiragana[false].ToList(), MostTerms).ToHashSet();
        kept.UnionWith(Spread(byHiragana[true].ToList(), MostTerms - kept.Count));

        return terms.Where(term => kept.Contains(term) || !Has(term)).ToList();
    }

    private static IEnumerable<string> Spread(List<string> terms, int count) =>
        terms.Count <= count ? terms : Enumerable.Range(0, count).Select(i => terms[i * terms.Count / count]);

    private static bool IsGrammar(string pair) =>
        GrammarPairs.Contains(pair) || (pair.Contains(Wo) && pair.EnumerateRunes().All(rune => Is(Hiragana, rune)));

    /// <summary>One character, or a run of Latin letters, digits or katakana.</summary>
    private readonly record struct Unit(string Text, bool IsWord);

    /// <summary>The units of a word in their order, and null where punctuation parts them.</summary>
    private static IEnumerable<Unit?> Units(string word)
    {
        var runes = word.EnumerateRunes().ToList();
        for (var at = 0; at < runes.Count;)
        {
            if (!IsCjk(runes[at]) && !Rune.IsLetterOrDigit(runes[at]))
            {
                at++;
                yield return null;
                continue;
            }

            var kind = KindOf(runes[at]);
            var end = at + 1;
            while (kind != Kind.Single && end < runes.Count && KindOf(runes[end]) == kind)
            {
                end++;
            }

            yield return new Unit(string.Concat(runes.Skip(at).Take(end - at)), end - at > 1);
            at = end;
        }
    }

    private enum Kind { None, Single, Katakana, Spaced }

    private static Kind KindOf(Rune rune) =>
        Is(Katakana, rune) ? Kind.Katakana
        : IsCjk(rune) ? Kind.Single
        : Rune.IsLetterOrDigit(rune) ? Kind.Spaced
        : Kind.None;

    private static bool Has(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsCjk(rune))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCjk(Rune rune) => Is(Han, rune) || Is(Hiragana, rune) || Is(Katakana, rune);

    private static bool Is((int First, int Last)[] ranges, Rune rune)
    {
        foreach (var (first, last) in ranges)
        {
            if (rune.Value >= first && rune.Value <= last)
            {
                return true;
            }
        }

        return false;
    }
}
