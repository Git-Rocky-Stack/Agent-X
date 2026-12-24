using System.Text.RegularExpressions;
using AgentX.Core.Documents.Models;

namespace AgentX.Core.Helpers;

/// <summary>
/// Provides file type classification, MIME type mapping, and
/// human-readable display names for document file extensions used throughout Agent-X.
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
    /// Returns the MIME type for a given file extension.
    /// Falls back to "application/octet-stream" for unrecognized extensions.
    /// </summary>
    /// <param name="extension">The file extension including the leading dot (e.g., ".pdf").</param>
    /// <returns>A MIME type string.</returns>
    public static string GetMimeType(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return "application/octet-stream";

        var ext = NormalizeExtension(extension);

        return MimeTypes.GetValueOrDefault(ext, "application/octet-stream");
    }

    /// <summary>
    /// Checks whether the given file extension is in the set of supported file types
    /// defined by <see cref="SupportedFileTypes.All"/>.
    /// </summary>
    /// <param name="extension">The file extension including the leading dot (e.g., ".pdf").</param>
    /// <returns><c>true</c> if the extension is supported; otherwise <c>false</c>.</returns>
    public static bool IsSupported(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return false;

        return SupportedFileTypes.All.Contains(NormalizeExtension(extension));
    }

    /// <summary>
    /// Returns a human-readable display name for a file extension (e.g., ".pdf" becomes "PDF Document").
    /// </summary>
    /// <param name="extension">The file extension including the leading dot (e.g., ".pdf").</param>
    /// <returns>A human-readable file type name.</returns>
    public static string GetDisplayName(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return "Unknown File";

        var ext = NormalizeExtension(extension);

        return DisplayNames.GetValueOrDefault(ext, $"{ext.TrimStart('.').ToUpperInvariant()} File");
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

    private static readonly Dictionary<string, string> MimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        // PDF
        [".pdf"] = "application/pdf",

        // Office / Documents
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".doc"] = "application/msword",

        // Text
        [".txt"] = "text/plain",
        [".csv"] = "text/csv",
        [".log"] = "text/plain",
        [".xml"] = "application/xml",
        [".json"] = "application/json",

        // Markdown
        [".md"] = "text/markdown",
        [".markdown"] = "text/markdown",

        // Images
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".bmp"] = "image/bmp",
        [".tiff"] = "image/tiff",

        // Code
        [".cs"] = "text/x-csharp",
        [".js"] = "text/javascript",
        [".ts"] = "text/typescript",
        [".py"] = "text/x-python",
        [".java"] = "text/x-java-source",
        [".cpp"] = "text/x-c++src",
        [".c"] = "text/x-csrc",
        [".h"] = "text/x-chdr",
        [".go"] = "text/x-go",
        [".rs"] = "text/x-rust",
        [".swift"] = "text/x-swift",
        [".kt"] = "text/x-kotlin",
        [".rb"] = "text/x-ruby",
        [".php"] = "text/x-php",
        [".html"] = "text/html",
        [".css"] = "text/css",
        [".scss"] = "text/x-scss",
        [".sql"] = "application/sql",
        [".sh"] = "text/x-shellscript",
        [".yaml"] = "text/yaml",
        [".yml"] = "text/yaml",
        [".toml"] = "application/toml",
        [".ini"] = "text/plain",
        [".cfg"] = "text/plain",
        [".xaml"] = "application/xaml+xml",
    };

    // -- Display Name Mappings ----------------------------------------------

    private static readonly Dictionary<string, string> DisplayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // PDF
        [".pdf"] = "PDF Document",

        // Office / Documents
        [".docx"] = "Word Document",
        [".doc"] = "Word Document (Legacy)",

        // Text
        [".txt"] = "Text File",
        [".csv"] = "CSV Spreadsheet",
        [".log"] = "Log File",
        [".xml"] = "XML Document",
        [".json"] = "JSON File",

        // Markdown
        [".md"] = "Markdown Document",
        [".markdown"] = "Markdown Document",

        // Images
        [".png"] = "PNG Image",
        [".jpg"] = "JPEG Image",
        [".jpeg"] = "JPEG Image",
        [".bmp"] = "Bitmap Image",
        [".tiff"] = "TIFF Image",

        // Code
        [".cs"] = "C# Source File",
        [".js"] = "JavaScript File",
        [".ts"] = "TypeScript File",
        [".py"] = "Python Script",
        [".java"] = "Java Source File",
        [".cpp"] = "C++ Source File",
        [".c"] = "C Source File",
        [".h"] = "C/C++ Header File",
        [".go"] = "Go Source File",
        [".rs"] = "Rust Source File",
        [".swift"] = "Swift Source File",
        [".kt"] = "Kotlin Source File",
        [".rb"] = "Ruby Script",
        [".php"] = "PHP Source File",
        [".html"] = "HTML Document",
        [".css"] = "CSS Stylesheet",
        [".scss"] = "SCSS Stylesheet",
        [".sql"] = "SQL Script",
        [".sh"] = "Shell Script",
        [".yaml"] = "YAML Configuration",
        [".yml"] = "YAML Configuration",
        [".toml"] = "TOML Configuration",
        [".ini"] = "INI Configuration",
        [".cfg"] = "Configuration File",
        [".xaml"] = "XAML Markup",
    };
}
