using System.Text.RegularExpressions;
using AgentX.Core.Documents.Models;

namespace AgentX.Core.Helpers;

/// <summary>
/// Names the kind of a document: its category, and the label shown beside it.
/// </summary>
public static partial class FileTypeHelper
{
    /// <summary>
    /// Maps a file extension to a high-level category name.
    /// </summary>
    /// <param name="extension">The file extension including the leading dot (e.g., ".pdf").</param>
    /// <returns>One of: "PDF", "Document", "Text", "Markdown", "Image", "Code", or "Unknown".</returns>
    public static string GetFileCategory(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return "Unknown";

        var ext = NormalizeExtension(extension);

        if (SupportedFileTypes.Pdf.Contains(ext)) return "PDF";
        if (SupportedFileTypes.Office.Contains(ext)) return "Document";
        if (SupportedFileTypes.Text.Contains(ext)) return "Text";
        if (SupportedFileTypes.Markdown.Contains(ext)) return "Markdown";
        if (SupportedFileTypes.Image.Contains(ext)) return "Image";
        if (SupportedFileTypes.Code.Contains(ext)) return "Code";

        return "Unknown";
    }

    /// <summary>
    /// How a document's type reads beside its name: an extension in capitals, or what the document
    /// is when it did not come from a file. A plugin may name types of its own; those read as words.
    /// </summary>
    /// <param name="fileType">The stored type or an extension, with or without its dot.</param>
    public static string GetLabel(string? fileType)
    {
        var type = (fileType ?? string.Empty).Trim().TrimStart('.');
        return type.ToLowerInvariant() switch
        {
            "web" => LocalizedWords.Current.GetString("FileType_WebPage", "Web page"),
            "calendarevent" => LocalizedWords.Current.GetString("FileType_CalendarEvent", "Calendar event"),
            "emailmessage" => LocalizedWords.Current.GetString("FileType_EmailMessage", "Email"),
            "workflowresult" => LocalizedWords.Current.GetString("FileType_WorkflowResult", "Workflow result"),
            _ when IsNamedInWords(type) => WordStart().Replace(type, start => " " + start.Value.ToLowerInvariant()),
            _ => type.ToUpperInvariant()
        };
    }

    /// <summary>"FieldNote" is a name; "docx" and "PDF" are extensions.</summary>
    private static bool IsNamedInWords(string type) =>
        type.Length > 4 && type.Any(char.IsUpper) && type.Any(char.IsLower);

    [GeneratedRegex(@"(?<=\p{Ll})\p{Lu}")]
    private static partial Regex WordStart();

    // -- Private Helpers -----------------------------------------------------

    /// <summary>
    /// Normalizes an extension to lowercase with a leading dot.
    /// </summary>
    private static string NormalizeExtension(string extension)
    {
        var ext = extension.Trim().ToLowerInvariant();
        if (!ext.StartsWith('.'))
            ext = "." + ext;
        return ext;
    }

    // -- MIME Type Mappings --------------------------------------------------
}
