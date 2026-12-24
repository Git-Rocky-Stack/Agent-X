using System.Text;
using System.Text.RegularExpressions;

namespace AgentX.Core.Helpers;

/// <summary>
/// Turns stored text into the short form a list or a card shows. Every place that shortens a text
/// for reading goes through here, so none of them ends in the middle of a word.
/// </summary>
public static partial class Excerpt
{
    private const string Dots = "...";

    /// <summary>How far a cut may move to fall between two words.</summary>
    private const int WordReach = 30;

    private enum LineKind { Text, Heading, Item }

    /// <summary>The text with every run of spaces and line breaks as one space.</summary>
    public static string OnOneLine(string? text) =>
        string.IsNullOrWhiteSpace(text) ? string.Empty : WhiteSpace().Replace(text.Trim(), " ");

    /// <summary>
    /// What a model wrote, on one line and without its Markdown marks. The entries of a list that
    /// have no punctuation of their own are set apart by commas, a heading by a colon.
    /// </summary>
    public static string Plain(string? markdown)
    {
        var plain = new StringBuilder();
        var previous = LineKind.Text;
        foreach (var written in (markdown ?? string.Empty).Split('\n', '\r'))
        {
            if (FenceOrRule().IsMatch(written))
            {
                continue;
            }

            var kind = Heading().IsMatch(written) ? LineKind.Heading
                : Item().IsMatch(written) ? LineKind.Item
                : LineKind.Text;
            var line = OnOneLine(WithoutMarks(written));
            if (line.Length == 0)
            {
                continue;
            }

            if (plain.Length > 0)
            {
                if (char.IsLetterOrDigit(plain[^1]))
                {
                    plain.Append((previous, kind) switch
                    {
                        (LineKind.Heading, _) => ":",
                        (LineKind.Item, LineKind.Item) => ",",
                        _ => string.Empty
                    });
                }

                plain.Append(' ');
            }

            plain.Append(line);
            previous = kind;
        }

        return plain.ToString();
    }

    /// <summary>
    /// The first <paramref name="maxLength"/> characters at most, up to the end of a word, and
    /// dots when something is missing.
    /// </summary>
    public static string Cut(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        var end = char.IsLowSurrogate(text[maxLength]) ? maxLength - 1 : maxLength;
        var space = text.LastIndexOfAny([' ', '\n'], end);
        if (space > maxLength / 2)
        {
            end = space;
        }

        return text[..end].TrimEnd(' ', '\r', '\n', '.', ',', ';', ':') + Dots;
    }

    /// <summary>
    /// The part of <paramref name="text"/> around the longest of <paramref name="words"/> that
    /// occurs in it, or its beginning when none does.
    /// </summary>
    public static string Around(string? text, int maxLength, IEnumerable<string> words)
    {
        var line = OnOneLine(text);
        if (line.Length <= maxLength)
        {
            return line;
        }

        var found = words
            .OrderByDescending(word => word.Length)
            .Select(word => line.IndexOf(word, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(index => index >= 0);

        // Room before the match for a few words; at the end of the text the room goes in front.
        var start = Math.Clamp(found - (maxLength / 2), 0, line.Length - maxLength);
        if (start == 0)
        {
            return Cut(line, maxLength);
        }

        var space = line.IndexOf(' ', start, Math.Min(WordReach, line.Length - start));
        if (space >= 0 && space < found)
        {
            start = space + 1;
        }
        else if (char.IsLowSurrogate(line[start]))
        {
            start++;
        }

        return Dots + Cut(line[start..], maxLength);
    }

    private static string WithoutMarks(string line)
    {
        var text = LineMark().Replace(line, string.Empty);
        text = Link().Replace(text, "$1");
        text = text.Replace("**", string.Empty, StringComparison.Ordinal).Replace("`", string.Empty, StringComparison.Ordinal);

        // A list that was put on one line before it was stored
        return ItemWithinALine().Replace(text, " ");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    [GeneratedRegex(@"^\s*(```.*|([-*_=]\s*){3,})$")]
    private static partial Regex FenceOrRule();

    [GeneratedRegex(@"^\s*#{1,6}\s")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*([-*+]|\d+[.)])\s")]
    private static partial Regex Item();

    /// <summary>The number of a numbered list stays: it says something.</summary>
    [GeneratedRegex(@"^\s*(>\s*)*(#{1,6}\s+|[-*+]\s+(\[[ xX]\]\s+)?)?")]
    private static partial Regex LineMark();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)\s]+\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"(?<=[.!?:;\]])\s+[-*]\s+")]
    private static partial Regex ItemWithinALine();
}
