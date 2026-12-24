using System.Text.RegularExpressions;

namespace AgentX.App.Helpers;

/// <summary>How a stretch of text inside a line is set.</summary>
public enum InlineStyle
{
    Plain,
    Strong,
    Emphasis,
    Code
}

/// <summary>A stretch of text set in one way.</summary>
public readonly record struct InlineRun(string Text, InlineStyle Style);

/// <summary>Reads the marks a model writes inside a line: strong, emphasis and code.</summary>
public static partial class InlineMarkdown
{
    // Code comes first: marks inside it are part of the code. A single star or underscore only
    // counts at the edge of a word, so 2 * 3, a*b and snake_case stay as they were written.
    [GeneratedRegex(
        """
        `(?<code>[^`]+)`
        | (?<star>\*{2,3})(?=\S)(?<strong>.+?)(?<=\S)\k<star>
        | (?<!\w)__(?=\S)(?<strong>.+?)(?<=\S)__(?!\w)
        | (?<![\p{Ll}\p{Lu}\p{Nd}*])\*(?=[^\s*])(?<em>[^*]+?)(?<=\S)\*(?![\p{Ll}\p{Lu}\p{Nd}*])
        | (?<!\w)_(?=[^\s_])(?<em>[^_]+?)(?<=\S)_(?!\w)
        """,
        RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Marks();

    /// <summary>The line's stretches in order, without the marks.</summary>
    public static IReadOnlyList<InlineRun> Parse(string text)
    {
        var runs = new List<InlineRun>();
        var next = 0;
        foreach (Match match in Marks().Matches(text))
        {
            if (match.Index > next)
            {
                runs.Add(new InlineRun(text[next..match.Index], InlineStyle.Plain));
            }

            runs.Add(match switch
            {
                _ when match.Groups["code"] is { Success: true } code => new InlineRun(code.Value, InlineStyle.Code),
                _ when match.Groups["strong"] is { Success: true } strong => new InlineRun(strong.Value, InlineStyle.Strong),
                _ => new InlineRun(match.Groups["em"].Value, InlineStyle.Emphasis)
            });
            next = match.Index + match.Length;
        }

        if (next < text.Length)
        {
            runs.Add(new InlineRun(text[next..], InlineStyle.Plain));
        }

        return runs;
    }
}
