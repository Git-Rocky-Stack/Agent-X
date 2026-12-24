using System.Globalization;
using System.Text.RegularExpressions;
using AgentX.Core.Helpers;

namespace AgentX.Core.Search;

/// <summary>
/// Checks the citations of an answer against the passages it was written from. Small models find the
/// right passage and then cite the first one, or the number of a clause inside it. A sentence whose
/// words and figures are in another passage gets that passage's number; where the passages do not
/// decide it, the answer stays as the model wrote it.
/// </summary>
internal static partial class CitationCheck
{
    /// <summary>Share of a sentence that a passage must contain before a citation is moved to it.</summary>
    private const double Supported = 0.5;

    /// <summary>How much better than the cited passage it must be.</summary>
    private const double Margin = 0.25;

    /// <summary>Shorter sentences say too little to be told apart.</summary>
    private const int FewestTerms = 4;

    public static string Correct(string answer, IReadOnlyList<RagContextChunk> passages)
    {
        if (string.IsNullOrWhiteSpace(answer) || passages.Count == 0 || !Citation().IsMatch(answer))
        {
            return answer;
        }

        var passageTerms = passages.Select(p => Terms(p.ChunkText)).ToList();
        return Sentence().Replace(answer, sentence => CorrectSentence(sentence.Value, passageTerms));
    }

    /// <summary>
    /// The part of a passage that a source shows: from the sentence that shares the most words and
    /// figures with the statements citing it, or from the beginning when none shares any.
    /// </summary>
    public static string Evidence(string answer, int number, string passage, int maxLength)
    {
        var line = Excerpt.OnOneLine(passage);
        if (line.Length <= maxLength)
        {
            return line;
        }

        var claim = Sentence().Matches(answer)
            .Where(sentence => Citation().Matches(sentence.Value).Any(c => Number(c.Groups[1].Value) == number))
            .SelectMany(sentence => Terms(Citation().Replace(sentence.Value, " ")))
            .ToHashSet(StringComparer.Ordinal);
        var best = Sentence().Matches(line)
            .MaxBy(sentence => Terms(sentence.Value).Where(claim.Contains).Sum(Weight));
        var start = best is null ? 0 : best.Index + best.Value.TakeWhile(char.IsWhiteSpace).Count();

        return (start > 0 ? "..." : string.Empty) + Excerpt.Cut(line[start..], maxLength);
    }

    private static string CorrectSentence(string sentence, List<HashSet<string>> passages)
    {
        var citations = Citation().Matches(sentence);
        if (citations.Count == 0)
        {
            return sentence;
        }

        // One number stands for the whole sentence. Several split it: each stands for the words before it.
        var several = citations.Select(c => c.Value).Distinct().Count() > 1;
        var whole = Terms(Citation().Replace(sentence, " "));
        var from = 0;
        var claim = whole;
        var changed = false;

        var corrected = Citation().Replace(sentence, citation =>
        {
            if (several)
            {
                var words = sentence[from..citation.Index];
                from = citation.Index + citation.Length;
                if (words.Any(char.IsLetterOrDigit))
                {
                    claim = Terms(words);
                }
            }

            var number = BestPassage(claim, citation.Groups[1].Value, passages);
            changed |= number != citation.Groups[1].Value;
            return $"[{number}]";
        });

        return changed ? RepeatedCitation().Replace(corrected, "$1") : sentence;
    }

    private static string BestPassage(HashSet<string> claim, string cited, List<HashSet<string>> passages)
    {
        if (claim.Count < FewestTerms)
        {
            return cited;
        }

        var scores = passages.Select(passage => Support(claim, passage)).ToList();
        var best = scores.Max();
        var number = Number(cited);
        var citedScore = number >= 1 && number <= passages.Count ? scores[number - 1] : double.NegativeInfinity;

        return best >= Supported && best - citedScore >= Margin
            ? (scores.IndexOf(best) + 1).ToString(CultureInfo.InvariantCulture)
            : cited;
    }

    private static int Number(string digits) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    /// <summary>Share of the claim's terms in the passage. A figure or a date counts twice.</summary>
    private static double Support(HashSet<string> claim, HashSet<string> passage) =>
        claim.Where(passage.Contains).Sum(Weight) / claim.Sum(Weight);

    private static double Weight(string term) => char.IsDigit(term[0]) ? 2 : 1;

    /// <summary>Words of four letters and more, and every number; "12,600" is one number.</summary>
    private static HashSet<string> Terms(string text) =>
        Word().Matches(DigitGroup().Replace(text, string.Empty))
            .Select(word => word.Value.ToLowerInvariant())
            .Where(word => word.Length >= 4 || char.IsDigit(word[0]))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>A sentence with the citations behind its full stop, or the rest of a line.</summary>
    [GeneratedRegex(@"[^\n]*?[.!?](?:[ \t]*\[\d+\])*(?=\s|$)|[^\n]+")]
    private static partial Regex Sentence();

    /// <summary>[3], but not the index in months[3].</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}_])\[(\d+)\]")]
    private static partial Regex Citation();

    [GeneratedRegex(@"(\[\d+\])(?:[ \t]*\1)+")]
    private static partial Regex RepeatedCitation();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"(?<=\d)[.,\u00A0\u202F](?=\d{3}(?!\d))")]
    private static partial Regex DigitGroup();
}
