using System.Runtime.CompilerServices;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Configuration;
using AgentX.Core.Data;
using AgentX.Core.Observability;
using AgentX.Core.Search;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Search;
using AgentX.Core.Services.Settings;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Search;

/// <summary>
/// FU-6: integration tests covering the RAG pipeline behaviors added across
/// the audit waves - HyDE gating, PII redaction, search-mode routing, eval
/// sample-rate gating, multi-block system prompt selection, and fail-open
/// behavior on optional service exceptions.
///
/// These tests mock all dependencies (`IHybridSearchOrchestrator`, `IAiService`,
/// `ICitationService`, `IRagReranker`, optional services) and assert on the
/// observable orchestration: which dependencies were called, with what
/// arguments, and what response was produced.
/// </summary>
public sealed class RagPipelineTests
{
    private readonly Mock<IHybridSearchOrchestrator> _searchOrchestrator = new();
    private readonly Mock<IAiService> _aiService = new();
    private readonly Mock<ICitationService> _citationService = new();
    private readonly Mock<IRagReranker> _reranker = new();
    private readonly Mock<AgentXDbContext> _db = new();
    private readonly Mock<IRagConfiguration> _config = new();
    private readonly ILogger _logger = new LoggerConfiguration().CreateLogger();

    public RagPipelineTests()
    {
        // Sensible defaults - individual tests override as needed.
        _config.Setup(c => c.DefaultTopK).Returns(8);
        _config.Setup(c => c.DefaultMinScore).Returns(0.25f);
        _config.Setup(c => c.DefaultSearchMode).Returns("Hybrid");
        _config.Setup(c => c.EnableHyde).Returns(false);
        _config.Setup(c => c.HydeMinQueryLength).Returns(80);
        _config.Setup(c => c.EnablePiiRedaction).Returns(false);
        _config.Setup(c => c.PiiRedactionMask).Returns("***");
        _config.Setup(c => c.EvalSampleRate).Returns(0.0); // disabled by default in tests

        // Default reranker just returns input unchanged so tests can focus on
        // orchestration without re-implementing rerank semantics.
        _reranker
            .Setup(r => r.Rerank(It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<int>()))
            .Returns<List<RagContextChunk>, string, int>((chunks, _, _) => chunks);

        _citationService
            .Setup(c => c.ExtractCitations(It.IsAny<string>(), It.IsAny<IReadOnlyList<RagContextChunk>>()))
            .Returns(new List<Citation>());
    }

    private RagPipeline BuildPipeline(
        IMultiQueryGenerator? multiQuery = null,
        IHydeService? hyde = null,
        ILlmReranker? llmReranker = null,
        IParentDocumentRetriever? parentRetriever = null,
        IContextualCompressor? compressor = null,
        IRagEvaluator? evaluator = null,
        IPiiDetector? piiDetector = null,
        ISettingsService? settingsService = null,
        IWebSearchService? webSearchService = null)
    {
        return new RagPipeline(
            _searchOrchestrator.Object,
            _aiService.Object,
            _citationService.Object,
            _reranker.Object,
            _db.Object,
            _logger,
            _config.Object,
            multiQueryGenerator: multiQuery,
            hydeService: hyde,
            llmReranker: llmReranker,
            parentRetriever: parentRetriever,
            compressor: compressor,
            evaluator: evaluator,
            webSearchService: webSearchService,
            piiDetector: piiDetector,
            settingsService: settingsService);
    }

    /// <summary>A context window that no passage fits, so the compressor runs.</summary>
    private const int TooSmall = 256;

    private static ISettingsService SettingsWithWindow(int contextWindow, string provider = "ollama", int localContext = 8192)
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(new AppSettings
        {
            ActiveProviderId = provider,
            ContextWindow = contextWindow,
            LocalContextSize = localContext,
        });
        return settings.Object;
    }

    private void SetupSearchReturns(params SearchResult[] results)
    {
        _searchOrchestrator
            .Setup(s => s.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(results.ToList());
    }

    private void SetupAiStreamReturns(string answer)
    {
        _aiService
            .Setup(a => a.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string>(),
                It.IsAny<ChatOptions>(),
                It.IsAny<CancellationToken>()))
            .Returns((IReadOnlyList<ChatMessage> _, string? _, ChatOptions? _, CancellationToken ct) =>
                ToAsyncEnumerable(answer, ct));
    }

    private static async IAsyncEnumerable<string> ToAsyncEnumerable(
        string text,
        [EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var ch in text)
        {
            ct.ThrowIfCancellationRequested();
            yield return ch.ToString();
            await Task.Yield();
        }
    }

    private static SearchResult MakeResult(long id, float score = 0.9f, string text = "context text") => new()
    {
        ChunkId = id,
        DocumentId = id * 10,
        FileName = $"doc{id}.txt",
        FilePath = $"/path/doc{id}.txt",
        FileType = "txt",
        ChunkIndex = 0,
        MatchedText = text,
        Excerpt = text,
        Score = score,
        CollectionNames = new List<string>()
    };

    // -- HyDE gating --

    [Fact]
    public async Task AskAsync_HydeDisabled_DoesNotInvokeHyde()
    {
        _config.Setup(c => c.EnableHyde).Returns(false);
        var hyde = new Mock<IHydeService>();
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(hyde: hyde.Object);

        // Long question - would clear the length gate if HyDE were enabled.
        var longQuestion = new string('x', 200);
        await pipeline.AskAsync(longQuestion);

        hyde.Verify(h => h.GenerateHypotheticalDocumentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task AskAsync_HydeEnabledShortQuestion_DoesNotInvokeHyde()
    {
        _config.Setup(c => c.EnableHyde).Returns(true);
        _config.Setup(c => c.HydeMinQueryLength).Returns(100);
        var hyde = new Mock<IHydeService>();
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(hyde: hyde.Object);

        await pipeline.AskAsync("short question");

        hyde.Verify(h => h.GenerateHypotheticalDocumentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task AskAsync_HydeEnabledLongQuestion_InvokesHydeAndAddsAsQuery()
    {
        _config.Setup(c => c.EnableHyde).Returns(true);
        _config.Setup(c => c.HydeMinQueryLength).Returns(20);
        var hyde = new Mock<IHydeService>();
        const string hypotheticalDoc = "Paris is the capital city of France, located on the Seine.";
        hyde.Setup(h => h.GenerateHypotheticalDocumentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(hypotheticalDoc);

        // Wave 3b: capture the actual SearchQuery.QueryText values seen by the
        // orchestrator so we can assert the HyDE doc was added as a query, not
        // just count calls. The previous Times.Exactly(2) check verified the
        // call-count but didn't catch a hypothetical regression where the HyDE
        // doc was generated but never wired into the search loop.
        var seenQueries = new List<string>();
        _searchOrchestrator
            .Setup(s => s.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback<SearchQuery, CancellationToken>((q, _) => seenQueries.Add(q.QueryText))
            .ReturnsAsync(new List<SearchResult> { MakeResult(1) });

        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(hyde: hyde.Object);

        var longQuestion = "This is a long question that exceeds the HyDE minimum length";
        await pipeline.AskAsync(longQuestion);

        hyde.Verify(h => h.GenerateHypotheticalDocumentAsync(longQuestion, It.IsAny<CancellationToken>()),
            Times.Once);

        // Search fires twice: once with the original question, once with the HyDE doc.
        seenQueries.Should().HaveCount(2);
        seenQueries.Should().Contain(longQuestion, "the original question is always searched");
        seenQueries.Should().Contain(hypotheticalDoc,
            "the hypothetical document text must be added as a second search query - that's the whole point of HyDE");
    }

    [Fact]
    public async Task AskAsync_HydeThrows_FailsOpenAndContinues()
    {
        _config.Setup(c => c.EnableHyde).Returns(true);
        _config.Setup(c => c.HydeMinQueryLength).Returns(0);
        var hyde = new Mock<IHydeService>();
        hyde.Setup(h => h.GenerateHypotheticalDocumentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("hyde down"));

        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(hyde: hyde.Object);

        var response = await pipeline.AskAsync("any question");

        response.AnswerText.Should().Be("answer");
        // Search still fires once with the original query despite HyDE failure.
        _searchOrchestrator.Verify(s => s.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // -- PII redaction --

    [Fact]
    public async Task AskAsync_PiiEnabled_RedactsContextBeforeLlmCall()
    {
        _config.Setup(c => c.EnablePiiRedaction).Returns(true);
        _config.Setup(c => c.PiiRedactionMask).Returns("###");

        var pii = new Mock<IPiiDetector>();
        pii.Setup(p => p.ContainsPii(It.IsAny<string>())).Returns(true);
        pii.Setup(p => p.RedactPii(It.IsAny<string>(), "###")).Returns("[REDACTED]");

        SetupSearchReturns(MakeResult(1, text: "user@example.com"));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(piiDetector: pii.Object);

        await pipeline.AskAsync("question");

        pii.Verify(p => p.ContainsPii(It.IsAny<string>()), Times.AtLeastOnce);
        pii.Verify(p => p.RedactPii(It.IsAny<string>(), "###"), Times.AtLeastOnce);
    }

    [Fact]
    public async Task AskAsync_PiiEnabled_RedactsChunkTextBeforeTheLlmRerankerAndCompressorSeeIt()
    {
        // The LLM reranker and the compressor both send chunk text to the model. Redaction
        // used to run only before the final prompt, after both had already sent it.
        _config.Setup(c => c.EnablePiiRedaction).Returns(true);
        _config.Setup(c => c.EnableLlmReranking).Returns(true);

        List<RagContextChunk>? rerankerInput = null;
        var reranker = new Mock<ILlmReranker>();
        reranker
            .Setup(r => r.RerankAsync(It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<List<RagContextChunk>, string, int, CancellationToken>((chunks, _, _, _) => rerankerInput = chunks.ToList())
            .ReturnsAsync((List<RagContextChunk> chunks, string _, int _, CancellationToken _) => chunks);

        List<RagContextChunk>? compressorInput = null;
        var compressor = new Mock<IContextualCompressor>();
        compressor
            .Setup(c => c.CompressAsync(It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<List<RagContextChunk>, string, CancellationToken>((chunks, _, _) => compressorInput = chunks.ToList())
            .ReturnsAsync((List<RagContextChunk> chunks, string _, CancellationToken _) => chunks);

        SetupSearchReturns(
            MakeResult(1, text: "Contact jane.doe@example.com about the renewal."),
            MakeResult(2, text: "Her phone is 555-123-4567."),
            MakeResult(3, text: "Nothing sensitive here."));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(llmReranker: reranker.Object, compressor: compressor.Object,
            piiDetector: new PiiDetector(_logger), settingsService: SettingsWithWindow(TooSmall));

        await pipeline.AskAsync("question");

        rerankerInput.Should().NotBeNull();
        rerankerInput!.Select(c => c.ChunkText).Should().NotContain(t => t.Contains("jane.doe@example.com") || t.Contains("555-123-4567"));
        compressorInput!.Select(c => c.ChunkText).Should().NotContain(t => t.Contains("jane.doe@example.com") || t.Contains("555-123-4567"));
    }

    [Fact]
    public async Task AskAsync_PiiEnabled_RedactsTextThatParentRetrievalAdds()
    {
        _config.Setup(c => c.EnablePiiRedaction).Returns(true);

        var parent = new Mock<IParentDocumentRetriever>();
        parent
            .Setup(p => p.RetrieveParentChunksAsync(It.IsAny<List<RagContextChunk>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<RagContextChunk> chunks, CancellationToken _) => chunks
                .Select(c => new RagContextChunk
                {
                    ChunkId = c.ChunkId,
                    DocumentId = c.DocumentId,
                    FileName = c.FileName,
                    ChunkText = c.ChunkText + " Neighbouring chunk: card 4111111111111111."
                })
                .ToList());

        List<RagContextChunk>? compressorInput = null;
        var compressor = new Mock<IContextualCompressor>();
        compressor
            .Setup(c => c.CompressAsync(It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<List<RagContextChunk>, string, CancellationToken>((chunks, _, _) => compressorInput = chunks.ToList())
            .ReturnsAsync((List<RagContextChunk> chunks, string _, CancellationToken _) => chunks);

        SetupSearchReturns(MakeResult(1, text: "Plain context."));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(parentRetriever: parent.Object, compressor: compressor.Object,
            piiDetector: new PiiDetector(_logger), settingsService: SettingsWithWindow(TooSmall));

        await pipeline.AskAsync("question");

        compressorInput!.Single().ChunkText.Should().NotContain("4111111111111111");
    }

    [Fact]
    public async Task AskAsync_LlmRerankingDisabledInConfiguration_DoesNotCallTheReranker()
    {
        // Rag:EnableLlmReranking was validated but never read, so the reranker always ran.
        _config.Setup(c => c.EnableLlmReranking).Returns(false);
        var reranker = new Mock<ILlmReranker>();
        SetupSearchReturns(MakeResult(1), MakeResult(2), MakeResult(3));
        SetupAiStreamReturns("answer");

        await BuildPipeline(llmReranker: reranker.Object).AskAsync("question");

        reranker.Verify(r => r.RerankAsync(
            It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(80, 50)] // capped at MaxTopK
    public async Task AskAsync_UsesTheTopKFromSettings(int settingsTopK, int expected)
    {
        // Settings > Top-K Results was validated and saved but never used by search or RAG.
        _config.Setup(c => c.MaxTopK).Returns(50);
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(new AppSettings { TopKResults = settingsTopK });

        SearchQuery? captured = null;
        _searchOrchestrator
            .Setup(s => s.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback<SearchQuery, CancellationToken>((q, _) => captured = q)
            .ReturnsAsync(new List<SearchResult> { MakeResult(1) });
        SetupAiStreamReturns("answer");

        await BuildPipeline(settingsService: settings.Object).AskAsync("question");

        captured!.TopK.Should().Be(expected);
        _reranker.Verify(r => r.Rerank(It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), expected), Times.Once);
    }

    [Theory]
    [InlineData(15, 15)]
    [InlineData(20, 20)]
    [InlineData(3, 3)]
    [InlineData(50, 20)] // above the range Settings offers
    [InlineData(0, 10)] // not set
    public async Task AskAsync_ResearchMode_AsksForTheConfiguredNumberOfWebResults(int setting, int expected)
    {
        // The pipeline always asked for 10 web results and the web search service caps the
        // request at Max Search Results, so the setting could lower the count but not raise it.
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(new AppSettings { MaxSearchResults = setting });
        var webSearch = new Mock<IWebSearchService>();
        webSearch.SetupGet(w => w.IsConfigured).Returns(true);
        webSearch
            .Setup(w => w.SearchAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WebSearchResponse());
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        await BuildPipeline(settingsService: settings.Object, webSearchService: webSearch.Object)
            .AskAsync("question", enableResearchMode: true);

        webSearch.Verify(w => w.SearchAsync("question", expected, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AskAsync_ResearchModeWithoutSettings_AsksForTheDefaultNumberOfWebResults()
    {
        var webSearch = new Mock<IWebSearchService>();
        webSearch.SetupGet(w => w.IsConfigured).Returns(true);
        webSearch
            .Setup(w => w.SearchAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WebSearchResponse());
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        await BuildPipeline(webSearchService: webSearch.Object).AskAsync("question", enableResearchMode: true);

        webSearch.Verify(w => w.SearchAsync("question", 10, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AskAsync_WithoutSettings_UsesTheConfiguredDefaultTopK()
    {
        SearchQuery? captured = null;
        _searchOrchestrator
            .Setup(s => s.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback<SearchQuery, CancellationToken>((q, _) => captured = q)
            .ReturnsAsync(new List<SearchResult> { MakeResult(1) });
        SetupAiStreamReturns("answer");

        await BuildPipeline().AskAsync("question");

        captured!.TopK.Should().Be(8);
    }

    [Fact]
    public async Task AskAsync_PiiDisabled_DoesNotInvokeDetector()
    {
        _config.Setup(c => c.EnablePiiRedaction).Returns(false);

        var pii = new Mock<IPiiDetector>();
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(piiDetector: pii.Object);

        await pipeline.AskAsync("question");

        pii.Verify(p => p.ContainsPii(It.IsAny<string>()), Times.Never);
        pii.Verify(p => p.RedactPii(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    // -- Search-mode routing --

    [Fact]
    public async Task AskAsync_SemanticSearchMode_RoutesToSemantic()
    {
        _config.Setup(c => c.DefaultSearchMode).Returns("Semantic");
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline();
        await pipeline.AskAsync("question");

        _searchOrchestrator.Verify(
            s => s.SearchAsync(It.Is<SearchQuery>(q => q.Mode == SearchMode.Semantic), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public async Task AskAsync_KeywordSearchMode_RoutesToKeyword()
    {
        _config.Setup(c => c.DefaultSearchMode).Returns("Keyword");
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline();
        await pipeline.AskAsync("question");

        _searchOrchestrator.Verify(
            s => s.SearchAsync(It.Is<SearchQuery>(q => q.Mode == SearchMode.Keyword), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public async Task AskAsync_InvalidSearchMode_FallsBackToHybrid()
    {
        _config.Setup(c => c.DefaultSearchMode).Returns("Quantum");
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline();
        await pipeline.AskAsync("question");

        _searchOrchestrator.Verify(
            s => s.SearchAsync(It.Is<SearchQuery>(q => q.Mode == SearchMode.Hybrid), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    // -- Eval sample-rate gating --

    [Fact]
    public async Task AskAsync_EvalSampleRateZero_DoesNotInvokeEvaluator()
    {
        _config.Setup(c => c.EvalSampleRate).Returns(0.0);
        var evaluator = new Mock<IRagEvaluator>();

        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(evaluator: evaluator.Object);
        await pipeline.AskAsync("question");

        // Give the fire-and-forget Task.Run a chance - should be a no-op anyway.
        await Task.Delay(50);

        evaluator.Verify(e => e.EvaluateAsync(
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<IReadOnlyList<RagContextChunk>>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AskAsync_EvalSampleRateOne_InvokesEvaluator()
    {
        _config.Setup(c => c.EvalSampleRate).Returns(1.0);
        var evaluated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var evaluator = new Mock<IRagEvaluator>();
        evaluator
            .Setup(e => e.EvaluateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<IReadOnlyList<RagContextChunk>>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => evaluated.TrySetResult())
            .ReturnsAsync(new RagEvalMetrics { ContextRelevance = 0.9 });

        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(evaluator: evaluator.Object);
        await pipeline.AskAsync("question");

        // Evaluation is fire-and-forget. Wait for the call itself: a fixed 200 ms delay was
        // sometimes too short on a loaded machine, and the call arrived just after the check.
        await evaluated.Task.WaitAsync(TimeSpan.FromSeconds(10));

        evaluator.Verify(e => e.EvaluateAsync(
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<IReadOnlyList<RagContextChunk>>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // -- Multi-block system prompt --

    [Fact]
    public async Task AskAsync_AlwaysSetsSystemPromptBlocks()
    {
        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        ChatOptions? capturedOptions = null;
        _aiService
            .Setup(a => a.StreamChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(),
                It.IsAny<string>(),
                It.IsAny<ChatOptions>(),
                It.IsAny<CancellationToken>()))
            .Returns((IReadOnlyList<ChatMessage> _, string? _, ChatOptions? opts, CancellationToken ct) =>
            {
                capturedOptions = opts;
                return ToAsyncEnumerable("answer", ct);
            });

        var pipeline = BuildPipeline();
        await pipeline.AskAsync("question");

        capturedOptions.Should().NotBeNull();
        capturedOptions!.SystemPromptBlocks.Should().NotBeNull();
        capturedOptions.SystemPromptBlocks!.Should().HaveCount(2,
            "the RAG pipeline emits one cacheable static prefix block and one non-cacheable context block");

        capturedOptions.SystemPromptBlocks![0].Cacheable.Should().BeTrue("the static instruction prefix is cacheable");
        capturedOptions.SystemPromptBlocks![1].Cacheable.Should().BeFalse("the per-question context is not cacheable");
    }

    // -- No-results path --

    [Fact]
    public async Task AskAsync_NoSearchResults_ReturnsNoResultsMessageAndDoesNotCallLlm()
    {
        SetupSearchReturns(); // empty
        var pipeline = BuildPipeline();

        var response = await pipeline.AskAsync("question");

        response.AnswerText.Should().Be("Nothing in the searched documents matches this question. Ask it in other words.");
        response.ContextChunksUsed.Should().Be(0);
        response.Citations.Should().BeEmpty();
        _aiService.Verify(a => a.StreamChatAsync(
            It.IsAny<IReadOnlyList<ChatMessage>>(),
            It.IsAny<string>(),
            It.IsAny<ChatOptions>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    // -- Fail-open on optional services --

    [Fact]
    public async Task AskAsync_MultiQueryThrows_FailsOpenWithOriginalQueryOnly()
    {
        var multiQuery = new Mock<IMultiQueryGenerator>();
        multiQuery
            .Setup(m => m.GenerateQueryVariationsAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("model down"));

        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(multiQuery: multiQuery.Object);

        var response = await pipeline.AskAsync("question");

        response.AnswerText.Should().Be("answer");
        // Pipeline still completes successfully despite the multi-query failure.
        _searchOrchestrator.Verify(s => s.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AskAsync_Prompt_HeadsEachPassageWithItsNumberAndEndsWithTheCitationRule()
    {
        string? prompt = null;
        _aiService
            .Setup(a => a.StreamChatAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<string>(), It.IsAny<ChatOptions>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<ChatMessage>, string?, ChatOptions?, CancellationToken>((_, system, _, _) => prompt = system)
            .Returns((IReadOnlyList<ChatMessage> _, string? _, ChatOptions? _, CancellationToken ct) => ToAsyncEnumerable("answer", ct));
        var withPage = new SearchResult { ChunkId = 1, DocumentId = 10, FileName = "doc1.txt", PageNumber = 4, MatchedText = "First text.", Score = 0.9f };
        SetupSearchReturns(withPage, MakeResult(2, text: "Second text."));

        await BuildPipeline().AskAsync("question");

        // Small models copied the "(Source: ..., Page: 4)" that used to stand here into the answer,
        // and forgot the rules above the passages.
        prompt.Should().Contain("[1] doc1.txt, page 4" + Environment.NewLine + "First text.");
        prompt.Should().Contain("[2] doc2.txt" + Environment.NewLine + "Second text.");
        prompt!.IndexOf("write the number of the passage", StringComparison.Ordinal)
            .Should().BeGreaterThan(prompt.IndexOf("Second text.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AskAsync_CitationOfTheWrongPassage_IsCorrectedBeforeTheSourcesAreListed()
    {
        SetupSearchReturns(
            MakeResult(1, text: "Tomas will read the lease before the next meeting."),
            MakeResult(2, text: "The Tenant may end this Lease on 30 June 2027 with six months written notice."));
        SetupAiStreamReturns("The Tenant may end this Lease on 30 June 2027 [1].");

        var response = await BuildPipeline().AskAsync("question");

        response.AnswerText.Should().Be("The Tenant may end this Lease on 30 June 2027 [2].");
        _citationService.Verify(c => c.ExtractCitations(response.AnswerText, It.IsAny<IReadOnlyList<RagContextChunk>>()));
    }

    [Fact]
    public async Task AskAsync_CompressorThrows_FailsOpenAndUsesUncompressedChunks()
    {
        var compressor = new Mock<IContextualCompressor>();
        compressor
            .Setup(c => c.CompressAsync(It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("compressor down"));

        SetupSearchReturns(MakeResult(1));
        SetupAiStreamReturns("answer");

        var pipeline = BuildPipeline(compressor: compressor.Object, settingsService: SettingsWithWindow(TooSmall));

        var response = await pipeline.AskAsync("question");

        response.AnswerText.Should().Be("answer");
        response.ContextChunksUsed.Should().BeGreaterThan(0,
            "the pipeline should fall back to uncompressed chunks rather than dropping them");
        compressor.Verify(c => c.CompressAsync(
            It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("local", 8192, 8192, false)]
    [InlineData("local", 8192, 4096, true)] // the built-in model is loaded with the smaller context
    [InlineData("ollama", 8192, 4096, false)]
    [InlineData("ollama", 4096, 8192, true)]
    public async Task AskAsync_ShortensThePassagesOnlyWhenTheyDoNotFit(
        string provider, int contextWindow, int localContext, bool shortened)
    {
        // About 3,000 tokens: they fit a window of 8,192 beside the answer, not one of 4,096.
        var compressor = new Mock<IContextualCompressor>();
        compressor
            .Setup(c => c.CompressAsync(It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<RagContextChunk> chunks, string _, CancellationToken _) => chunks);
        SetupSearchReturns(MakeResult(1, text: new string('a', 6_000)), MakeResult(2, text: new string('b', 6_000)));
        SetupAiStreamReturns("answer");

        await BuildPipeline(compressor: compressor.Object, settingsService: SettingsWithWindow(contextWindow, provider, localContext))
            .AskAsync("question");

        compressor.Verify(
            c => c.CompressAsync(It.IsAny<List<RagContextChunk>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            shortened ? Times.Once() : Times.Never());

        // The provider has to be told the window that was reckoned with: Ollama cuts the prompt otherwise.
        var expected = provider == "local" ? Math.Min(contextWindow, localContext) : contextWindow;
        _aiService.Verify(a => a.StreamChatAsync(
            It.IsAny<IReadOnlyList<ChatMessage>>(),
            It.IsAny<string>(),
            It.Is<ChatOptions>(o => o.ContextWindow == expected),
            It.IsAny<CancellationToken>()));
    }
}
