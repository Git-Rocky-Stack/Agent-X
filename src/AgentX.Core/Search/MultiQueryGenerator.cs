using System.Text.RegularExpressions;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Configuration;
using AgentX.Core.Constants;
using Serilog;

namespace AgentX.Core.Search;

/// <summary>
/// Uses the local LLM to generate multiple phrasings of a user query.
/// Each variation captures a different perspective, improving overall retrieval recall
/// when used across parallel search requests.
/// </summary>
public sealed partial class MultiQueryGenerator : IMultiQueryGenerator
{
    private readonly IAiService _aiService;
    private readonly IRagPromptCatalog? _promptCatalog;
    private readonly ILogger _logger;

    /// <summary>
    /// P2-4: returns the active multi-query system prompt - catalog when
    /// registered, compile-time default otherwise.
    /// </summary>
    private string SystemPrompt
        => _promptCatalog?.MultiQuerySystem ?? RagPromptDefaults.MultiQuerySystem;

    public MultiQueryGenerator(IAiService aiService, ILogger logger)
        : this(aiService, null, logger)
    {
    }

    public MultiQueryGenerator(IAiService aiService, IRagPromptCatalog? promptCatalog, ILogger logger)
    {
        _aiService = aiService ?? throw new ArgumentNullException(nameof(aiService));
        _promptCatalog = promptCatalog;
        _logger = logger?.ForContext<MultiQueryGenerator>() ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GenerateQueryVariationsAsync(
        string query,
        int count = 3,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return new[] { query };

        var queries = new List<string> { query }; // Original always first

        try
        {
            var messages = new List<ChatMessage>
            {
                new() { Role = "user", Content = $"Generate {count} alternative phrasings for this search query:\n\n\"{query}\"" }
            };

            var options = new ChatOptions
            {
                Temperature = 0.7,
                MaxTokens = AppConstants.MultiQueryMaxTokens,
                // P1-1: the multi-query system prompt is static across every call;
                // cache it on Anthropic.
                CacheSystemPrompt = true
            };

            var response = await _aiService.ChatAsync(messages, SystemPrompt, options, ct)
                .ConfigureAwait(false);

            var variations = response
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(line => line.Length > 5 && !line.StartsWith('#'))
                .Select(line => ListMarker().Replace(line, string.Empty))
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Take(count)
                .ToList();

            queries.AddRange(variations);

            _logger.Debug("Generated {Count} query variations for: {Query}", variations.Count, query);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.Warning(ex, "Multi-query generation failed; using original query only");
        }

        return queries.AsReadOnly();
    }

    /// <summary>The bullet or number of a list line. A number that belongs to the query, such as a year, stays.</summary>
    [GeneratedRegex(@"^(?:[-*]|\d{1,2}[.)])\s+")]
    private static partial Regex ListMarker();
}
