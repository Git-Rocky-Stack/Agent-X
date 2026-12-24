using System.Text.RegularExpressions;
using AgentX.Core.AI;
using AgentX.Core.Documents.Models;
using Serilog;

namespace AgentX.Core.Documents;

/// <summary>
/// Recursive text splitter that breaks text into overlapping chunks.
///
/// Algorithm hierarchy:
/// 1. Split by paragraphs (blank lines)
/// 2. If a paragraph exceeds chunkSize, split by sentence boundaries
/// 3. If a sentence exceeds chunkSize, split between words, or between the characters of
///    scripts that write no spaces; a longer unbroken run is cut at the limit
/// 4. Apply overlap: a chunk starts with the last N tokens of the previous one
///
/// Every chunk is a piece of the source text between its two offsets, and none has more than
/// chunkSize tokens: the embedding model silently ignores what goes beyond its window.
/// </summary>
public sealed partial class ChunkingService : IChunkingService
{
    private readonly ILogger _logger;
    private readonly ITokenCounter? _tokenCounter;
    private readonly IAdaptiveChunkingService? _adaptive;

    /// <summary>A line end followed by at least one line without text.</summary>
    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex ParagraphGap();

    /// <summary>
    /// The place after a sentence: full stop, exclamation or question mark followed by
    /// whitespace, or one of their Chinese and Japanese forms, which no space follows.
    /// </summary>
    [GeneratedRegex(@"(?<=[.!?])\s|(?<=[\u3002\uFF01\uFF1F\uFF61])")]
    private static partial Regex SentenceEnd();

    /// <summary>
    /// Form-feed character used by many PDF extractors to denote page breaks.
    /// </summary>
    private const char PageBreakChar = '\f';

    public ChunkingService()
    {
        _logger = Log.ForContext<ChunkingService>();
        _tokenCounter = null;
        _adaptive = null;
    }

    public ChunkingService(ILogger logger)
    {
        _logger = logger ?? Log.ForContext<ChunkingService>();
        _tokenCounter = null;
        _adaptive = null;
    }

    public ChunkingService(ITokenCounter tokenCounter, ILogger logger)
    {
        _tokenCounter = tokenCounter;
        _logger = logger ?? Log.ForContext<ChunkingService>();
        _adaptive = null;
    }

    public ChunkingService(ITokenCounter? tokenCounter, IAdaptiveChunkingService? adaptive, ILogger logger)
    {
        _tokenCounter = tokenCounter;
        _adaptive = adaptive;
        _logger = logger ?? Log.ForContext<ChunkingService>();
    }

    /// <inheritdoc />
    public IReadOnlyList<DocumentChunk> ChunkDocument(
        ProcessedDocument document,
        int chunkSize = 512,
        int chunkOverlap = 50)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (string.IsNullOrWhiteSpace(document.ExtractedText))
        {
            _logger.Warning("Document '{FileName}' has no extracted text, returning empty chunk list",
                document.FileName);
            return Array.Empty<DocumentChunk>();
        }

        ValidateParameters(chunkSize, chunkOverlap);

        // -- Adaptive chunking (P0-5) -------------------------------------
        // When the adaptive analyzer is registered, consult it. For content types
        // where prose-sized chunks demonstrably hurt retrieval (Code, Table), honor
        // the analyzer's recommendation. For Prose / Mixed / List, respect the
        // caller's explicit chunkSize because that's the user-tuned setting.
        if (_adaptive is not null)
        {
            try
            {
                var info = _adaptive.AnalyzeContent(document.ExtractedText, document.FileName);
                var shouldOverride = info.ContentType is ContentType.Code or ContentType.Table;

                if (shouldOverride && info.RecommendedChunkSize != chunkSize)
                {
                    _logger.Information(
                        "Adaptive chunking override: {ContentType} content detected for '{FileName}' - " +
                        "size {Original} -> {Adaptive}",
                        info.ContentType, document.FileName, chunkSize, info.RecommendedChunkSize);

                    // The overlap keeps its share of the chunk. Taken along unchanged it could
                    // fill almost all of a smaller chunk, and be rejected by ChunkText.
                    chunkOverlap = (int)((long)chunkOverlap * info.RecommendedChunkSize / chunkSize);
                    chunkSize = info.RecommendedChunkSize;
                }
                else
                {
                    _logger.Debug(
                        "Adaptive analysis: {ContentType} (avgLine={AvgLine}, recommended={Recommended}); honoring caller's chunkSize={ChunkSize}",
                        info.ContentType, info.AverageLineLength, info.RecommendedChunkSize, chunkSize);
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Adaptive chunk analysis failed; falling back to caller-supplied chunkSize");
            }
        }

        _logger.Information(
            "Chunking document '{FileName}' ({PageCount} pages, {WordCount} words) with chunkSize={ChunkSize}, overlap={Overlap}",
            document.FileName, document.PageCount, document.WordCount, chunkSize, chunkOverlap);

        // If the document has multiple pages and the text contains form-feed page breaks,
        // process page-by-page to preserve page number metadata.
        if (document.PageCount > 1 && document.ExtractedText.Contains(PageBreakChar))
        {
            return ChunkByPages(document, chunkSize, chunkOverlap);
        }

        // Otherwise, chunk the full extracted text as a single stream.
        var chunks = ChunkText(document.ExtractedText, chunkSize, chunkOverlap);

        _logger.Information("Document '{FileName}' chunked into {Count} chunks", document.FileName, chunks.Count);
        return chunks;
    }

    /// <inheritdoc />
    public IReadOnlyList<DocumentChunk> ChunkText(
        string text,
        int chunkSize = 512,
        int chunkOverlap = 50,
        string? sectionTitle = null,
        int? pageNumber = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<DocumentChunk>();
        }

        ValidateParameters(chunkSize, chunkOverlap);

        // A sentence that is cut by size leaves room in each piece for the overlap. With an
        // overlap close to the chunk size a piece is still half a chunk, or every few words
        // would become a chunk of their own.
        var pieceSize = Math.Max(chunkSize - chunkOverlap, (chunkSize + 1) / 2);

        var segments = new List<TextRange>();
        foreach (var paragraph in Split(text, new TextRange(0, text.Length), ParagraphGap()))
        {
            if (CountTokens(text, paragraph) <= chunkSize)
            {
                segments.Add(paragraph);
                continue;
            }

            foreach (var sentence in Split(text, paragraph, SentenceEnd()))
            {
                if (CountTokens(text, sentence) <= chunkSize)
                {
                    segments.Add(sentence);
                }
                else
                {
                    segments.AddRange(SplitToSize(text, sentence, pieceSize));
                }
            }
        }

        var chunks = GroupIntoChunks(text, segments, chunkSize, chunkOverlap, sectionTitle, pageNumber);

        _logger.Debug("ChunkText produced {Count} chunks from {TextLength} chars", chunks.Count, text.Length);
        return chunks;
    }

    // -- Private: Page-level chunking ------------------------------------

    /// <summary>
    /// Splits a multi-page document by form-feed characters, then chunks each page
    /// independently while maintaining a global chunk index.
    /// </summary>
    private IReadOnlyList<DocumentChunk> ChunkByPages(
        ProcessedDocument document,
        int chunkSize,
        int chunkOverlap)
    {
        var allChunks = new List<DocumentChunk>();
        var pages = document.ExtractedText.Split(PageBreakChar);
        var globalCharOffset = 0;
        var globalIndex = 0;

        for (var pageIndex = 0; pageIndex < pages.Length; pageIndex++)
        {
            var pageText = pages[pageIndex];

            if (string.IsNullOrWhiteSpace(pageText))
            {
                // Account for the form-feed character between pages.
                globalCharOffset += pageText.Length + (pageIndex < pages.Length - 1 ? 1 : 0);
                continue;
            }

            // Page numbers are 1-based.
            var pageNumber = pageIndex + 1;
            var pageChunks = ChunkText(pageText, chunkSize, chunkOverlap, pageNumber: pageNumber);

            foreach (var chunk in pageChunks)
            {
                allChunks.Add(new DocumentChunk
                {
                    Index = globalIndex++,
                    Content = chunk.Content,
                    StartCharOffset = globalCharOffset + chunk.StartCharOffset,
                    EndCharOffset = globalCharOffset + chunk.EndCharOffset,
                    PageNumber = pageNumber,
                    SectionTitle = chunk.SectionTitle,
                    TokenCount = chunk.TokenCount
                });
            }

            // Move the global offset past this page's text + the form-feed separator.
            globalCharOffset += pageText.Length + (pageIndex < pages.Length - 1 ? 1 : 0);
        }

        _logger.Information(
            "Page-based chunking of '{FileName}' produced {Count} chunks across {PageCount} pages",
            document.FileName, allChunks.Count, document.PageCount);

        return allChunks.AsReadOnly();
    }

    // -- Private: Text splitting -----------------------------------------

    /// <summary>
    /// The parts of <paramref name="range"/> between the matches of <paramref name="separator"/>,
    /// without the whitespace around them and without empty parts.
    /// </summary>
    private static IEnumerable<TextRange> Split(string text, TextRange range, Regex separator)
    {
        var start = range.Start;
        for (var match = separator.Match(text, range.Start, range.Length); match.Success; match = match.NextMatch())
        {
            if (Trim(text, start, match.Index) is { Length: > 0 } part)
            {
                yield return part;
            }

            start = match.Index + match.Length;
        }

        if (Trim(text, start, range.End) is { Length: > 0 } last)
        {
            yield return last;
        }
    }

    /// <summary>
    /// Cuts <paramref name="range"/> into pieces of at most <paramref name="maxTokens"/> tokens,
    /// each as long as possible.
    /// </summary>
    private IEnumerable<TextRange> SplitToSize(string text, TextRange range, int maxTokens)
    {
        while (range.Length > 0)
        {
            var start = range.Start;
            var length = LongestFit(range.Length, n => CountTokens(text, new TextRange(start, start + n)) <= maxTokens);
            var end = start + length;
            if (end < range.End)
            {
                var wordEnd = end;
                while (wordEnd > start && !IsBreak(text, wordEnd))
                {
                    wordEnd--;
                }

                end = wordEnd > start ? wordEnd : CutInsideWord(text, start, end);
            }

            yield return Trim(text, start, end);
            range = Trim(text, end, range.End);
        }
    }

    /// <summary>Whether text can be split before <paramref name="index"/> without cutting a word.</summary>
    private static bool IsBreak(string text, int index) =>
        char.IsWhiteSpace(text[index - 1]) || char.IsWhiteSpace(text[index])
        || TokenEstimator.IsCjk(text[index - 1]) || TokenEstimator.IsCjk(text[index]);

    /// <summary>
    /// The cut for an unbroken run that is longer than a chunk: at <paramref name="limit"/>, but
    /// after at least one character and never between the two halves of one.
    /// </summary>
    private static int CutInsideWord(string text, int start, int limit)
    {
        var cut = Math.Max(limit, start + 1);
        if (cut == text.Length || !char.IsSurrogatePair(text[cut - 1], text[cut]))
        {
            return cut;
        }

        return cut - 1 > start ? cut - 1 : cut + 1;
    }

    /// <summary>
    /// The largest number up to <paramref name="max"/> that <paramref name="fits"/>, or 0.
    /// Whatever is smaller than a number that fits has to fit too.
    /// </summary>
    private static int LongestFit(int max, Func<int, bool> fits)
    {
        var fitting = 0;
        var candidate = Math.Min(max, 256);
        while (fits(candidate))
        {
            if (candidate == max)
            {
                return max;
            }

            fitting = candidate;
            candidate = Math.Min(max, candidate * 2);
        }

        var tooLong = candidate;
        while (tooLong - fitting > 1)
        {
            var middle = fitting + ((tooLong - fitting) / 2);
            if (fits(middle))
            {
                fitting = middle;
            }
            else
            {
                tooLong = middle;
            }
        }

        return fitting;
    }

    private static TextRange Trim(string text, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        return new TextRange(start, end);
    }

    // -- Private: Chunk grouping with overlap ----------------------------

    /// <summary>
    /// Joins consecutive segments into chunks of up to chunkSize tokens. A chunk after the first
    /// starts with the last tokens of the one before it: at most chunkOverlap, and no more than
    /// the room its first segment leaves.
    /// </summary>
    private List<DocumentChunk> GroupIntoChunks(
        string text,
        List<TextRange> segments,
        int chunkSize,
        int chunkOverlap,
        string? sectionTitle,
        int? pageNumber)
    {
        var chunks = new List<DocumentChunk>();
        if (segments.Count == 0)
        {
            return chunks;
        }

        var current = segments[0];
        var currentTokens = CountTokens(text, current);

        foreach (var segment in segments.Skip(1))
        {
            // The gap before the segment becomes part of the chunk. Counting the parts one by
            // one never gives less than counting the whole, so the limit holds.
            var addedTokens = CountTokens(text, new TextRange(current.End, segment.End));
            if (currentTokens + addedTokens <= chunkSize)
            {
                current = new TextRange(current.Start, segment.End);
                currentTokens += addedTokens;
                continue;
            }

            chunks.Add(BuildChunk(text, current, chunks.Count, sectionTitle, pageNumber));

            var overlap = TakeTail(text, current, Math.Min(chunkOverlap, chunkSize - addedTokens));
            current = new TextRange(overlap.Length > 0 ? overlap.Start : segment.Start, segment.End);
            currentTokens = CountTokens(text, current);
        }

        chunks.Add(BuildChunk(text, current, chunks.Count, sectionTitle, pageNumber));
        return chunks;
    }

    private DocumentChunk BuildChunk(
        string text, TextRange range, int index, string? sectionTitle, int? pageNumber) => new()
        {
            Index = index,
            Content = text[range.Start..range.End],
            StartCharOffset = range.Start,
            EndCharOffset = range.End,
            PageNumber = pageNumber,
            SectionTitle = sectionTitle,
            TokenCount = CountTokens(text, range)
        };

    /// <summary>
    /// The longest end of <paramref name="range"/> that starts at a word and has at most
    /// <paramref name="maxTokens"/> tokens; empty when not even the last word fits.
    /// </summary>
    private TextRange TakeTail(string text, TextRange range, int maxTokens)
    {
        if (maxTokens <= 0)
        {
            return new TextRange(range.End, range.End);
        }

        var length = LongestFit(
            range.Length, n => CountTokens(text, new TextRange(range.End - n, range.End)) <= maxTokens);
        var start = range.End - length;
        while (start > range.Start && start < range.End && !IsBreak(text, start))
        {
            start++;
        }

        return Trim(text, start, range.End);
    }

    // -- Private: Token counting -----------------------------------------

    /// <summary>
    /// Counts tokens with the token counter, or whitespace-separated words without one.
    /// </summary>
    private int CountTokens(string text, TextRange range)
    {
        var part = text[range.Start..range.End];
        return _tokenCounter?.CountTokens(part)
            ?? part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    // -- Private: Validation ---------------------------------------------

    private static void ValidateParameters(int chunkSize, int chunkOverlap)
    {
        if (chunkSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(chunkSize), chunkSize,
                "Chunk size must be a positive integer.");

        if (chunkOverlap < 0)
            throw new ArgumentOutOfRangeException(nameof(chunkOverlap), chunkOverlap,
                "Chunk overlap must be a non-negative integer.");

        if (chunkOverlap >= chunkSize)
            throw new ArgumentOutOfRangeException(nameof(chunkOverlap), chunkOverlap,
                "Chunk overlap must be less than chunk size to ensure forward progress.");
    }

    // -- Private: Internal types -----------------------------------------

    /// <summary>A piece of the source text, from Start up to but not including End.</summary>
    private readonly record struct TextRange(int Start, int End)
    {
        public int Length => End - Start;
    }
}
