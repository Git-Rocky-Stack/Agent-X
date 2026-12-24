using AgentX.Core.Data.Entities;
using AgentX.Core.Documents.Models;
using AgentX.Core.Documents.Processors;

namespace AgentX.Core.Documents;

/// <summary>
/// Turns a file type filter into the <see cref="DocumentEntity.FileType"/> values it matches.
/// A document's file type is its extension without the dot ("cs", "png"), or the name of what
/// was imported when that was no file ("web", "CalendarEvent"). A filter naming one type matches
/// that type; the constants below name families and match every type in them.
/// </summary>
public static class DocumentFileTypeFilter
{
    /// <summary>Word documents.</summary>
    public const string Word = "word";

    /// <summary>Plain text, data files and Markdown.</summary>
    public const string Text = "text";

    /// <summary>Source code.</summary>
    public const string Code = "code";

    /// <summary>Pictures.</summary>
    public const string Image = "image";

    /// <summary>Recordings.</summary>
    public const string Audio = "audio";

    private static readonly Dictionary<string, IReadOnlyList<string>> Families = new(StringComparer.Ordinal)
    {
        [Word] = ToFileTypes(SupportedFileTypes.Office),
        [Text] = ToFileTypes(SupportedFileTypes.Text.Concat(SupportedFileTypes.Markdown)),
        [Code] = ToFileTypes(SupportedFileTypes.Code),
        [Image] = ToFileTypes(SupportedFileTypes.Image),
        [Audio] = ToFileTypes(AudioProcessor.FileTypes),
    };

    /// <summary>
    /// The lower-case file types <paramref name="filter"/> selects. A leading dot and letter case
    /// are ignored. Compare them with the lower-case file type of a document: connectors store
    /// theirs with capitals.
    /// </summary>
    public static IReadOnlyList<string> Resolve(string filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var normalized = filter.Trim().TrimStart('.').ToLowerInvariant();
        return Families.TryGetValue(normalized, out var fileTypes) ? fileTypes : [normalized];
    }

    private static IReadOnlyList<string> ToFileTypes(IEnumerable<string> extensions) =>
        Array.AsReadOnly(extensions
            .Select(extension => extension.TrimStart('.').ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(fileType => fileType, StringComparer.Ordinal)
            .ToArray());
}
