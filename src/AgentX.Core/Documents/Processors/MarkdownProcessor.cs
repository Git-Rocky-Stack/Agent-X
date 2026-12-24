using System.Text.RegularExpressions;
using AgentX.Core.Documents.Models;
using AgentX.Core.Helpers;
using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;
using Serilog;

namespace AgentX.Core.Documents.Processors;

/// <summary>
/// Processes Markdown files (.md, .mdx, .markdown) using Markdig 0.37.0.
/// <para>
/// Uses Markdig's <see cref="Markdown.ToPlainText"/> to strip all formatting and produce
/// clean plain text for indexing. Parses the document AST via <see cref="Markdown.Parse"/>
/// to extract <see cref="HeadingBlock"/> nodes for section structure. The first H1 heading
/// (if found) is used as the document title.
/// </para>
/// </summary>
public partial class MarkdownProcessor : IDocumentProcessor
{
    private static readonly ILogger Log = Serilog.Log.ForContext<MarkdownProcessor>();

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".mdx", ".markdown"
    };

    /// <summary>
    /// Markdig pipeline configuration used for parsing. Includes common extensions for
    /// maximum compatibility with real-world Markdown files.
    /// </summary>
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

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
        Log.Debug("Processing Markdown file: {FilePath}", filePath);

        var fileInfo = new FileInfo(filePath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("Markdown file not found.", filePath);

        var ext = Path.GetExtension(filePath).ToLowerInvariant();

        var document = new ProcessedDocument
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            FileType = ext.TrimStart('.'),
            FileSizeBytes = fileInfo.Length,
            PageCount = 1,
        };

        try
        {
            var hashTask = HashHelper.ComputeFileHashAsync(filePath, ct);

            var (rawMarkdown, _) = await TextFileReader.ReadAsync(filePath, ct);

            // Strip frontmatter (YAML between --- delimiters) if present, to avoid
            // polluting the extracted text with metadata keys
            var markdownContent = FrontMatter().Replace(rawMarkdown, string.Empty);

            // Convert Markdown to plain text (strips all formatting)
            var plainText = Markdown.ToPlainText(markdownContent, Pipeline);

            // Parse the AST to extract heading structure
            var ast = Markdown.Parse(markdownContent, Pipeline);
            var headings = ExtractHeadings(ast);
            var title = FindFirstH1(headings);

            document.ContentHash = await hashTask;
            document.ExtractedText = plainText.Trim();
            document.ExtractedTitle = title;
            document.WordCount = CountWords(plainText);

            // Store heading structure in metadata for downstream chunking/navigation
            if (headings.Count > 0)
            {
                document.Metadata.Custom["headingCount"] = headings.Count.ToString();
                document.Metadata.Custom["headings"] = string.Join(" | ", headings.Select(h => h.Title));
            }

            // File timestamps
            document.Metadata.CreatedDate = fileInfo.CreationTimeUtc;
            document.Metadata.ModifiedDate = fileInfo.LastWriteTimeUtc;

            Log.Information(
                "Successfully processed Markdown: {FileName} ({WordCount} words, {HeadingCount} headings)",
                document.FileName, document.WordCount, headings.Count);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to process Markdown file: {FilePath}", filePath);
            throw new DocumentExtractionException(
                $"Could not read the Markdown file '{document.FileName}': {ex.Message}", ex);
        }

        return document;
    }

    /// <summary>
    /// YAML front matter as static site generators write it: a first line of three dashes, lines
    /// of YAML (a key, a list item, an indented continuation, a comment or a blank line), and a
    /// line of three dashes or dots. Three dashes are also a horizontal rule, so text between
    /// two of them that is not YAML is part of the document.
    /// </summary>
    [GeneratedRegex(
        @"\A---[ \t]*\r?\n(?>(?:[ \t#].*|- .*|[^\s:#-][^:\r\n]*:(?:[ \t].*)?|)\r?\n)*(?:---|\.\.\.)[ \t]*(?:\r?\n|\z)")]
    private static partial Regex FrontMatter();

    /// <summary>
    /// Walks the Markdig AST and extracts all <see cref="HeadingBlock"/> nodes,
    /// returning their level and text content.
    /// </summary>
    private static List<(int Level, string Title)> ExtractHeadings(MarkdownDocument ast)
    {
        var headings = new List<(int Level, string Title)>();

        foreach (var block in ast.Descendants<HeadingBlock>())
        {
            var headingText = ToPlainText(block);
            if (!string.IsNullOrWhiteSpace(headingText))
            {
                headings.Add((block.Level, headingText.Trim()));
            }
        }

        return headings;
    }

    /// <summary>The text of one block without its formatting, as in the extracted text.</summary>
    private static string ToPlainText(Block block)
    {
        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer)
        {
            EnableHtmlForBlock = false,
            EnableHtmlForInline = false,
            EnableHtmlEscape = false
        };
        Pipeline.Setup(renderer);
        renderer.Render(block);
        return writer.ToString();
    }

    /// <summary>
    /// Returns the text of the first H1 heading found, or null if no H1 exists.
    /// </summary>
    private static string? FindFirstH1(List<(int Level, string Title)> headings)
    {
        var h1 = headings.FirstOrDefault(h => h.Level == 1);
        return h1 == default ? null : h1.Title;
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
