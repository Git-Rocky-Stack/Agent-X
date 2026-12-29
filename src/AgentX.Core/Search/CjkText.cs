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

    /// <summary>A word up to this many characters has to be in a passage as it was typed.</summary>
    private const int LongestExactWord = 4;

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
    /// letters, digits, katakana) and every two neighbours. Two hiragana are grammar, as "of the" is
    /// in English, and are left out unless there is nothing else.
    /// </summary>
    public static IReadOnlyList<string> Terms(string word)
    {
        if (!Has(word) || word.EnumerateRunes().Count() <= LongestExactWord)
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
                (left.IsHiragana && right.IsHiragana ? grammar : terms).Add(left.Text + right.Text);
            }

            if (unit is { IsWord: true } whole)
            {
                terms.Add(whole.Text);
            }

            previous = unit;
        }

        return (terms.Count > 0 ? terms : grammar).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>One character, or a run of Latin letters, digits or katakana.</summary>
    private readonly record struct Unit(string Text, bool IsWord, bool IsHiragana);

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

            yield return new Unit(string.Concat(runes.Skip(at).Take(end - at)), end - at > 1, Is(Hiragana, runes[at]));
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
