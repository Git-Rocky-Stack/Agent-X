using System.Text.RegularExpressions;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Documents;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Core.Services.Settings;
using Serilog;

namespace AgentX.Core.Services.Intelligence;

/// <inheritdoc />
public sealed class HierarchicalSummaryService : IHierarchicalSummaryService
{
    private readonly IAiService _aiService;
    private readonly IChunkingService _chunkingService;
    private readonly ISettingsService _settingsService;
    private readonly ILogger _logger;

    /// <summary>
    /// Most sections read of one document. Each is a request to the model, which takes from
    /// seconds to minutes on this computer. With the default context window this many hold
    /// about 160,000 tokens, or 300 pages.
    /// </summary>
    private const int MaxSections = 40;

    private const string Separator = "\n\n";

    public HierarchicalSummaryService(
        IAiService aiService, IChunkingService chunkingService, ISettingsService settingsService, ILogger logger)
    {
        _aiService = aiService ?? throw new ArgumentNullException(nameof(aiService));
        _chunkingService = chunkingService ?? throw new ArgumentNullException(nameof(chunkingService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _logger = logger?.ForContext<HierarchicalSummaryService>()
                  ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<HierarchicalSummaryResult> BuildSummaryAsync(
        string documentTitle,
        IReadOnlyList<string> passages,
        CancellationToken ct = default)
    {
        // The built-in model has a context size of its own. The smaller of the two is right for
        // every provider, and Ollama is told to use it.
        var settings = await _settingsService.GetSettingsAsync().ConfigureAwait(false);
        var window = Math.Min(settings.ContextWindow, settings.LocalContextSize);

        // Half the window for the text and a quarter for the answer leave a quarter for the
        // instructions and for what the token estimate is off by.
        var textBudget = Math.Max(1, window / 2);
        var options = new ChatOptions
        {
            Temperature = 0.2,
            MaxTokens = Math.Clamp(window / 4, 1, 1024),
            ContextWindow = window
        };

        var allSections = _chunkingService
            .ChunkText(string.Join(Separator, passages), textBudget, chunkOverlap: 0)
            .Select(chunk => chunk.Content)
            .ToList();
        if (allSections.Count == 0)
        {
            return new HierarchicalSummaryResult { DocumentTitle = documentTitle };
        }

        var sections = SpreadEvenly(allSections, MaxSections);
        if (sections.Count < allSections.Count)
        {
            _logger.Warning(
                "'{DocumentTitle}' has {Total} sections; its summary is written from {Included} of them, spread over the whole document",
                documentTitle, allSections.Count, sections.Count);
        }

        var sectionSummaries = new List<string>(sections.Count);
        foreach (var section in sections)
        {
            sectionSummaries.Add(await SummarizeSectionAsync(documentTitle, section, options, ct).ConfigureAwait(false));
        }

        // Combine neighbouring summaries until the rest fits in one request
        var summaries = sectionSummaries;
        for (var groups = GroupToFit(summaries, textBudget); groups.Count > 1; groups = GroupToFit(summaries, textBudget))
        {
            summaries = new List<string>(groups.Count);
            foreach (var group in groups)
            {
                summaries.Add(await CombineAsync(documentTitle, group, options, ct).ConfigureAwait(false));
            }
        }

        var documentSummary = await CombineAsync(documentTitle, summaries, options, ct).ConfigureAwait(false);

        // One section is short enough to take the key points from the text itself
        var keyPointSource = sections.Count == 1 ? sections[0] : string.Join(Separator, summaries);
        var keyPoints = await ExtractKeyPointsAsync(documentTitle, keyPointSource, options, ct).ConfigureAwait(false);

        _logger.Debug(
            "Built hierarchical summary for '{DocumentTitle}': {Included}/{Total} sections, {KeyPointCount} key points",
            documentTitle, sections.Count, allSections.Count, keyPoints.Count);

        return new HierarchicalSummaryResult
        {
            DocumentTitle = documentTitle,
            SectionSummaries = sectionSummaries,
            DocumentSummary = documentSummary,
            KeyPoints = keyPoints,
            TotalSections = allSections.Count,
            SectionsIncluded = sections.Count
        };
    }

    /// <summary>
    /// All items, or <paramref name="max"/> of them at even distances from the first to the last.
    /// </summary>
    private static List<string> SpreadEvenly(List<string> items, int max) =>
        items.Count <= max
            ? items
            : Enumerable.Range(0, max).Select(i => items[(int)((long)i * (items.Count - 1) / (max - 1))]).ToList();

    /// <summary>
    /// Neighbouring texts in groups that each fit in <paramref name="maxTokens"/>. A group has at
    /// least two texts when there are more, so combining the groups always gets further.
    /// </summary>
    private static List<List<string>> GroupToFit(List<string> texts, int maxTokens)
    {
        var groups = new List<List<string>>();
        var tokens = 0;
        foreach (var text in texts)
        {
            var added = TokenEstimator.Estimate(text + Separator);
            if (groups.Count == 0 || (tokens + added > maxTokens && groups[^1].Count > 1))
            {
                groups.Add([]);
                tokens = 0;
            }

            groups[^1].Add(text);
            tokens += added;
        }

        return groups;
    }

    private Task<string> SummarizeSectionAsync(
        string documentTitle, string section, ChatOptions options, CancellationToken ct)
    {
        var prompt = $$"""
                       Summarize this document section concisely.
                       Focus on durable facts, arguments, and conclusions.

                       DOCUMENT TITLE: {{documentTitle}}

                       SECTION:
                       {{section}}
                       """;

        return AskAsync(prompt, options, ct);
    }

    /// <summary>One summary for several; a single one is returned as it is.</summary>
    private async Task<string> CombineAsync(
        string documentTitle, List<string> summaries, ChatOptions options, CancellationToken ct)
    {
        if (summaries.Count == 1)
        {
            return summaries[0];
        }

        var prompt = $$"""
                       Combine the following section summaries into one concise document summary.
                       Focus on the main topics, findings, and conclusions.

                       DOCUMENT TITLE: {{documentTitle}}

                       SECTION SUMMARIES:
                       {{string.Join(Separator, summaries)}}
                       """;

        return await AskAsync(prompt, options, ct).ConfigureAwait(false);
    }

    private async Task<List<string>> ExtractKeyPointsAsync(
        string documentTitle, string content, ChatOptions options, CancellationToken ct)
    {
        var prompt = $$"""
                       Extract the key points from the following document content as a numbered list.
                       Each point should be one concise sentence.

                       DOCUMENT TITLE: {{documentTitle}}

                       CONTENT:
                       {{content}}
                       """;

        return ParseKeyPoints(await AskAsync(prompt, options, ct).ConfigureAwait(false));
    }

    private async Task<string> AskAsync(string prompt, ChatOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var answer = await _aiService
            .ChatAsync([ChatMessage.User(prompt)], options: options, ct: ct)
            .ConfigureAwait(false);
        return answer.Trim();
    }

    /// <summary>
    /// One list marker at the start of a line: "1." or "2)" or a bullet, followed by whitespace.
    /// Only that marker is removed, so content that begins with a number ("2024 revenue grew
    /// 15%", "3.5% inflation") is kept intact.
    /// </summary>
    private static readonly Regex ListMarker = new(
        @"^\s*(?:\d+[.)]|[-*\u2022])\s+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static List<string> ParseKeyPoints(string response)
    {
        var keyPoints = new List<string>();
        foreach (var rawLine in response.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            line = ListMarker.Replace(line, string.Empty).Trim();

            if (!string.IsNullOrWhiteSpace(line))
            {
                keyPoints.Add(line);
            }
        }

        return keyPoints;
    }
}
