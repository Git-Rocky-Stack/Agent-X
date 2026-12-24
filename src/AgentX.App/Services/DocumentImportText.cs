using AgentX.App.ViewModels;
using AgentX.Core.Documents;
using AgentX.Core.Services.Localization;

namespace AgentX.App.Services;

/// <summary>Says how an import of files went, in the user's language, one fact a line.</summary>
public static class DocumentImportText
{
    /// <summary>How many problems are named one by one before the log takes over.</summary>
    private const int NamedProblems = 5;

    /// <summary>A file that was not imported, by name, with what the user can do about it.</summary>
    public static string Problem(ILocalizationService localization, DocumentImportFailure failure) =>
        Problem(localization, failure.FilePath, failure.Problem switch
        {
            DocumentImportProblem.FileMissing => localization.GetString("Import_FileMissing"),
            DocumentImportProblem.UnsupportedType => localization.GetString("Import_FileUnsupported"),
            DocumentImportProblem.Unreadable => localization.GetString("Import_FileUnreadable"),
            _ => localization.GetString("Import_FileFailed"),
        });

    public static string Problem(ILocalizationService localization, string filePath, string reason) =>
        localization.GetString("Import_FileReason", Path.GetFileName(filePath), reason);

    /// <summary>
    /// The result of an import. A file the vault or the collection held before is where the user
    /// wants it, so it is no failure.
    /// </summary>
    /// <param name="done">How many files arrived, in words, or null when none did.</param>
    /// <param name="alreadyThere">How many were there before, in words, or null when none were.</param>
    /// <param name="withoutText">Files that arrived but hold no text that can be read.</param>
    /// <param name="notDone">How many files did not arrive, in words.</param>
    /// <param name="problems">Those files, each worded by <see cref="Problem(ILocalizationService, DocumentImportFailure)"/>.</param>
    public static Outcome Describe(
        ILocalizationService localization,
        string? done,
        string? alreadyThere,
        int withoutText,
        string notDone,
        IReadOnlyList<string> problems)
    {
        var lines = new[] { done, alreadyThere }.OfType<string>().ToList();
        if (withoutText > 0)
        {
            lines.Add(localization.GetString("Import_WithoutText", withoutText));
        }

        var nothingArrived = lines.Count == 0;
        if (problems.Count > 1 || (problems.Count == 1 && !nothingArrived))
        {
            lines.Add(notDone);
        }

        lines.AddRange(problems.Take(NamedProblems));
        if (problems.Count > NamedProblems)
        {
            lines.Add(localization.GetString("Import_OthersInLog"));
        }

        if (nothingArrived)
        {
            return Outcome.Failed(string.Join('\n', lines));
        }

        var detail = string.Join('\n', lines.Skip(1));
        return problems.Count > 0 || withoutText > 0
            ? Outcome.Partly(lines[0], detail)
            : Outcome.Done(lines[0], detail);
    }

    /// <summary><paramref name="outcome"/> with one more thing that went wrong.</summary>
    public static Outcome WithProblem(Outcome? outcome, string problem) => outcome switch
    {
        null => Outcome.Failed(problem),
        { IsFailure: true } => Outcome.Failed(string.Join('\n', outcome.Text, problem)),
        { Detail.Length: 0 } => Outcome.Partly(outcome.Text, problem),
        _ => Outcome.Partly(outcome.Text, string.Join('\n', outcome.Detail, problem)),
    };
}
