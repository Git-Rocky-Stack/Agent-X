using System.Globalization;
using System.Text;
using AgentX.Core.Documents.Models;
using AgentX.Core.Helpers;
using Serilog;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace AgentX.Core.Documents.Processors;

/// <summary>
/// Reads the text layer of PDF files with PdfPig, which applies the fonts' encodings and Unicode
/// maps and puts words and lines back together from the positions on the page. There is no OCR: a
/// scanned PDF without a text layer is reported as a failed extraction.
/// </summary>
public class PdfProcessor : IDocumentProcessor
{
    private static readonly ILogger Log = Serilog.Log.ForContext<PdfProcessor>();

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".pdf" };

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
        Log.Debug("Processing PDF file: {FilePath}", filePath);

        var fileInfo = new FileInfo(filePath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("PDF file not found.", filePath);

        var document = new ProcessedDocument
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            FileType = "pdf",
            FileSizeBytes = fileInfo.Length,
            PageCount = 0,
        };

        try
        {
            // Compute file hash in parallel with PDF processing
            var hashTask = HashHelper.ComputeFileHashAsync(filePath, ct);

            // PdfPig reads synchronously; offload to the thread pool
            var (text, pageCount, metadata) = await Task.Run(() => ExtractPdfContent(filePath, ct), ct);

            // An empty or undecodable result is a failed extraction, not an empty document:
            // importing it as a "successful" zero-word file hides the problem from the user.
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new DocumentExtractionException(
                    $"'{document.FileName}' has no extractable text layer. Scanned PDFs need OCR, which is not supported for PDF files.");
            }

            if (LooksUndecodable(text))
            {
                throw new DocumentExtractionException(
                    $"The text in '{document.FileName}' uses font encodings this PDF reader cannot decode, so it would be indexed as unreadable characters.");
            }

            text = RemoveControlCharacters(text);

            document.ContentHash = await hashTask;
            document.ExtractedText = text;
            document.PageCount = pageCount;
            document.WordCount = CountWords(text);
            document.Metadata = metadata;
            document.ExtractedTitle = metadata.Custom.GetValueOrDefault("Title");

            Log.Information(
                "Successfully processed PDF: {FileName} ({PageCount} pages, {WordCount} words)",
                document.FileName, document.PageCount, document.WordCount);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DocumentExtractionException ex)
        {
            Log.Warning("PDF produced no usable text: {FilePath}: {Reason}", filePath, ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            // Encrypted, corrupt or unsupported files land here.
            Log.Error(ex, "Failed to process PDF file: {FilePath}", filePath);
            throw new DocumentExtractionException($"Could not read the PDF '{document.FileName}': {ex.Message}", ex);
        }

        return document;
    }

    /// <summary>
    /// Heuristic for text whose font does not say which characters its glyphs stand for. It comes
    /// out as control, private-use or unassigned characters, while real text is almost entirely
    /// letters, digits, punctuation and whitespace.
    /// </summary>
    internal static bool LooksUndecodable(string text)
    {
        var considered = 0;
        var suspicious = 0;

        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                continue;
            }

            considered++;
            if (char.IsControl(c)
                || c == '\uFFFD'
                || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
            {
                suspicious++;
            }
        }

        return considered > 0 && suspicious * 4 > considered;
    }

    /// <summary>
    /// Drops stray control characters (keeping line, tab and page breaks) so they are not
    /// embedded or indexed as part of otherwise readable text.
    /// </summary>
    private static string RemoveControlCharacters(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsControl(c) || c is '\n' or '\r' or '\t' or '\f')
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Page break marker understood by <see cref="ChunkingService"/>.
    /// </summary>
    internal const char PageSeparator = '\f';

    /// <summary>
    /// Real files break the specification in small ways, and neither a font that is not embedded nor
    /// a clipped area matters to the text.
    /// </summary>
    private static readonly ParsingOptions Lenient = new()
    {
        UseLenientParsing = true,
        SkipMissingFonts = true,
        ClipPaths = false,
    };

    /// <summary>Paragraphs are kept apart, because the chunker prefers to split between them.</summary>
    private static readonly ContentOrderTextExtractor.Options ReadingOrder = new()
    {
        ReplaceWhitespaceWithSpace = true,
        SeparateParagraphsWithDoubleNewline = true,
    };

    private static (string Text, int PageCount, DocumentMetadata Metadata) ExtractPdfContent(
        string filePath, CancellationToken ct)
    {
        using var pdf = PdfDocument.Open(filePath, Lenient);
        var text = new StringBuilder();

        for (var number = 1; number <= pdf.NumberOfPages; number++)
        {
            ct.ThrowIfCancellationRequested();

            // Pages are separated by a form feed, and empty pages keep theirs, so the chunker
            // (which splits on '\f') can attach the right page number to every chunk.
            if (number > 1)
                text.Append(PageSeparator);

            text.Append(ReadPage(pdf, number));
        }

        return (text.ToString(), pdf.NumberOfPages, ReadMetadata(pdf.Information));
    }

    /// <summary>One damaged page does not cost the reader the rest of the document.</summary>
    private static string ReadPage(PdfDocument pdf, int number)
    {
        try
        {
            return ContentOrderTextExtractor.GetText(pdf.GetPage(number), ReadingOrder).Trim();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to read the text of PDF page {PageNumber}", number);
            return string.Empty;
        }
    }

    private static DocumentMetadata ReadMetadata(DocumentInformation info)
    {
        var metadata = new DocumentMetadata
        {
            Author = Filled(info.Author),
            Subject = Filled(info.Subject),
            CreatedDate = info.GetCreatedDateTimeOffset()?.LocalDateTime,
            ModifiedDate = info.GetModifiedDateTimeOffset()?.LocalDateTime,
        };

        Keep("Author", info.Author);
        Keep("Title", info.Title);
        Keep("Subject", info.Subject);
        Keep("Creator", info.Creator);
        Keep("Producer", info.Producer);
        Keep("Keywords", info.Keywords);
        return metadata;

        static string? Filled(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

        void Keep(string name, string? value)
        {
            if (Filled(value) is { } filled)
                metadata.Custom[name] = filled;
        }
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
}
