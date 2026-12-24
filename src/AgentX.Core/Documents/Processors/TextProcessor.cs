using AgentX.Core.Documents.Models;
using AgentX.Core.Helpers;
using Serilog;

namespace AgentX.Core.Documents.Processors;

/// <summary>
/// Processes plain text and structured text files (.txt, .csv, .log, .json, .xml, .yaml, etc.).
/// <para>
/// Reads file content as-is without format-specific parsing. Structured formats like
/// JSON, XML, YAML, and CSV are treated as raw text - no schema-aware parsing is performed.
/// <see cref="TextFileReader"/> finds out the encoding.
/// </para>
/// </summary>
public class TextProcessor : IDocumentProcessor
{
    private static readonly ILogger Log = Serilog.Log.ForContext<TextProcessor>();

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".csv", ".log", ".json", ".xml", ".yaml", ".yml", ".toml", ".ini", ".cfg"
    };

    /// <summary>
    /// Maps file extensions to human-readable file type identifiers for the <see cref="ProcessedDocument.FileType"/> field.
    /// </summary>
    private static readonly Dictionary<string, string> FileTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [".txt"] = "txt",
        [".csv"] = "csv",
        [".log"] = "log",
        [".json"] = "json",
        [".xml"] = "xml",
        [".yaml"] = "yaml",
        [".yml"] = "yaml",
        [".toml"] = "toml",
        [".ini"] = "ini",
        [".cfg"] = "cfg",
    };

    /// <inheritdoc />
    public IReadOnlySet<string> SupportedExtensions => Extensions;

    /// <inheritdoc />
    public bool CanProcess(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return !string.IsNullOrEmpty(ext) && Extensions.Contains(ext);
    }

    /// <inheritdoc />
    public async Task<ProcessedDocument> ProcessAsync(string filePath, CancellationToken ct = default)
    {
        Log.Debug("Processing text file: {FilePath}", filePath);

        var fileInfo = new FileInfo(filePath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("Text file not found.", filePath);

        var ext = Path.GetExtension(filePath).ToLowerInvariant();

        var document = new ProcessedDocument
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            FileType = FileTypeNames.GetValueOrDefault(ext, ext.TrimStart('.')),
            FileSizeBytes = fileInfo.Length,
            PageCount = 1,
        };

        try
        {
            var hashTask = HashHelper.ComputeFileHashAsync(filePath, ct);

            var (text, encodingName) = await TextFileReader.ReadAsync(filePath, ct);

            document.ContentHash = await hashTask;
            document.ExtractedText = text;
            document.WordCount = CountWords(text);
            document.Metadata.Custom["encoding"] = encodingName;
            document.Metadata.Custom["lineCount"] = CountLines(text).ToString();

            // Use the file name (without extension) as a rudimentary title
            document.ExtractedTitle = Path.GetFileNameWithoutExtension(filePath);

            // Set file timestamps as metadata
            document.Metadata.CreatedDate = fileInfo.CreationTimeUtc;
            document.Metadata.ModifiedDate = fileInfo.LastWriteTimeUtc;

            Log.Information(
                "Successfully processed text file: {FileName} ({WordCount} words, {Encoding})",
                document.FileName, document.WordCount, encodingName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to process text file: {FilePath}", filePath);
            throw new DocumentExtractionException(
                $"Could not read the text file '{document.FileName}': {ex.Message}", ex);
        }

        return document;
    }

    /// <summary>
    /// Counts words by splitting on whitespace, filtering out empty entries.
    /// </summary>
    private static long CountWords(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;

        return text.Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries).LongLength;
    }

    /// <summary>
    /// Counts the number of lines in the text.
    /// </summary>
    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;

        var lineCount = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
                lineCount++;
        }

        return lineCount;
    }
}
