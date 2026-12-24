using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Search;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Workspace;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class SearchViewModelTests
{
    private readonly Mock<ISemanticSearchService> _searchService = new();
    private readonly Mock<IHybridSearchOrchestrator> _hybridSearch = new();
    private readonly Mock<ICollectionService> _collectionService = new();
    private readonly Mock<IActiveProfileService> _activeProfile = new();
    private readonly Mock<ILogger> _logger = new();
    private readonly Mock<IWorkflowLaunchService> _workflowLaunchService = new();

    [Fact]
    public void Search_waits_for_something_to_look_for()
    {
        var viewModel = CreateViewModel();

        viewModel.SearchCommand.CanExecute(null).Should().BeFalse();
        viewModel.QueryText = "  ";
        viewModel.SearchCommand.CanExecute(null).Should().BeFalse();
        viewModel.QueryText = "permit";
        viewModel.SearchCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public void ShowInFolder_SaysWhenTheFileIsGone()
    {
        var viewModel = CreateViewModel();

        viewModel.ShowInFolderCommand.Execute(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "gone.pdf"));

        viewModel.StatusMessage.Should().Be("The original file is no longer where it was imported from.");
    }

    [Fact]
    public void LaunchResultIntoWorkflow_stages_request_and_navigates()
    {
        WorkflowLaunchRequest? stagedRequest = null;
        string? navigatedPage = null;

        _workflowLaunchService.Setup(service => service.StageRequest(It.IsAny<WorkflowLaunchRequest>()))
            .Callback<WorkflowLaunchRequest>(request => stagedRequest = request);

        var viewModel = new SearchViewModel(
            _searchService.Object,
            _hybridSearch.Object,
            _collectionService.Object,
            _activeProfile.Object,
            _logger.Object,
            ReswLocalization.For(),
            _workflowLaunchService.Object)
        {
            QueryText = "market outlook",
            NavigateRequested = (page, _) => navigatedPage = page
        };

        viewModel.LaunchResultIntoWorkflowCommand.Execute(new SearchResultItem
        {
            DocumentId = 42,
            FileName = "MarketNotes.md",
            FilePath = @"C:\docs\MarketNotes.md",
            FileType = "md",
            Excerpt = "A focused excerpt from the matched section.",
            RelevancePercent = 87,
            PageNumber = 3
        });

        stagedRequest.Should().NotBeNull();
        stagedRequest!.InputText.Should().Contain("Query: market outlook");
        stagedRequest.InputText.Should().Contain("Document: MarketNotes.md");
        stagedRequest.InputText.Should().Contain("Relevance: 87%");
        stagedRequest.InputText.Should().Contain("Page: 3");
        stagedRequest.InputText.Should().Contain("Excerpt" + Environment.NewLine + "-------" + Environment.NewLine);
        stagedRequest.SourceLabel.Should().Be("Loaded search context from \"MarketNotes.md\"");
        stagedRequest.RecommendedWorkflowName.Should().Be("Research Brief");
        navigatedPage.Should().Be("Workflows");
    }

    // -- Status wording -------------------------------------------------------
    [Theory]
    [InlineData(0, "Results: 0, in ")]
    [InlineData(1, "Results: 1, in ")]
    public async Task SearchAsync_ReportsTheResultCountInTheStatusLine(int count, string expectedStart)
    {
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(1, count).Select(id => Result(id, $"doc{id}.md", 0.9f)).ToArray());
        var viewModel = CreateViewModel();
        viewModel.StatusMessage.Should().BeEmpty("nothing has been searched, so there is nothing to report");
        viewModel.QueryText = "plan";

        await viewModel.SearchCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().StartWith(expectedStart).And.EndWith(" ms");
    }

    [Fact]
    public async Task SavedFilters_ShowTheModeNameAndRestoreTheMode()
    {
        // The row shows the mode's name from the resources, and applying the filter
        // restores the mode itself rather than parsing that name.
        _searchService.Setup(service => service.GetSavedFiltersAsync())
            .ReturnsAsync(new[]
            {
                new SearchHistoryEntry { Id = 7, QueryText = "invoice", SearchType = "hybrid", SearchedAt = DateTime.UtcNow }
            });
        _searchService.Setup(service => service.GetSearchHistoryAsync(It.IsAny<int>()))
            .ReturnsAsync(Array.Empty<SearchHistoryEntry>());
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<SearchResult>());
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        var filter = viewModel.SavedFilters.Should().ContainSingle().Subject;
        filter.SearchType.Should().Be("Hybrid", "a saved filter names its mode with the word on the mode key");
        filter.Mode.Should().Be(SearchMode.Hybrid);

        await viewModel.ApplySavedFilterCommand.ExecuteAsync(filter);

        viewModel.SearchMode.Should().Be(SearchMode.Hybrid);
        viewModel.Scope.Options.First().Name.Should().Be("All collections");
    }

    // -- Filters --------------------------------------------------------------

    [Fact]
    public async Task ClearFiltersCommand_LiftsTheHiddenFiltersTooAndSearchesOnce()
    {
        // Only the file type used to be cleared: a collection or a date set behind Advanced kept
        // hiding results, and the drop-down kept showing the collection.
        var queries = new List<SearchQuery>();
        var searched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback((SearchQuery query, CancellationToken _) =>
            {
                queries.Add(query);
                searched.TrySetResult();
            })
            .ReturnsAsync(Array.Empty<SearchResult>());
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync([new CollectionEntity { Id = 7, Name = "Research", DocumentCount = 3 }]);
        _searchService.Setup(service => service.GetSavedFiltersAsync()).ReturnsAsync(Array.Empty<SearchHistoryEntry>());
        _searchService.Setup(service => service.GetSearchHistoryAsync(It.IsAny<int>())).ReturnsAsync(Array.Empty<SearchHistoryEntry>());
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.QueryText = "plan";
        viewModel.SelectedFileTypeFilter = "pdf";
        viewModel.ChosenScope = viewModel.Scope.Options[1];
        await searched.Task.WaitAsync(TimeSpan.FromSeconds(10));
        queries.Should().ContainSingle().Which.Collections.Should().Be(CollectionSet.Of(7));
        queries.Clear();
        viewModel.HasFilters.Should().BeTrue();

        await viewModel.ClearFiltersCommand.ExecuteAsync(null);

        viewModel.SelectedFileTypeFilter.Should().BeNull();
        viewModel.Scope.Selected.Should().Be(viewModel.Scope.Options[0]);
        queries.Should().ContainSingle().Which.Collections.Should().BeNull();
        viewModel.HasFilters.Should().BeFalse("nothing is left for Clear Filters to lift");
    }

    [Fact]
    public async Task ResetOfTheAdvancedFilters_LeavesTheFiltersOutsideTheTrayAlone()
    {
        // The Reset key stands in the Advanced tray, and used to lift the collection above it too.
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync([new CollectionEntity { Id = 7, Name = "Research" }]);
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.Scope.Choose(CollectionSet.Of(7));
        viewModel.SelectedFileTypeFilter = "pdf";
        viewModel.TopKFilter = 50;

        viewModel.ClearAdvancedFiltersCommand.Execute(null);

        viewModel.Scope.Collections.Should().Be(CollectionSet.Of(7));
        viewModel.SelectedFileTypeFilter.Should().Be("pdf");
        viewModel.TopKFilter.Should().Be(20);
    }

    [Fact]
    public void AdvancedLabel_CountsTheSettingsBehindTheKey()
    {
        var viewModel = CreateViewModel();
        viewModel.AdvancedLabel.Should().Be("Advanced");
        var announced = new List<string?>();
        viewModel.PropertyChanged += (_, e) => announced.Add(e.PropertyName);

        viewModel.SelectedFileTypeFilter = "pdf";
        viewModel.TopKFilter = 50;
        viewModel.CreatedAfterDate = new DateTimeOffset(2026, 3, 2, 0, 0, 0, TimeSpan.Zero);

        viewModel.AdvancedLabel.Should().Be("Advanced (2)", "the file type has its own keys");
        announced.Count(name => name == nameof(SearchViewModel.AdvancedLabel)).Should().Be(2);
    }

    // -- Navigation payload ---------------------------------------------------
    // Search is reachable from the dashboard search box and the command palette, both of
    // which know what the user typed. Arriving without that query means an empty page.

    [Fact]
    public async Task ApplyNavigationParameterAsync_WithAQuery_SeedsAndRunsTheSearch()
    {
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<SearchResult>());

        var viewModel = CreateViewModel();

        await viewModel.ApplyNavigationParameterAsync("quarterly revenue");

        viewModel.QueryText.Should().Be("quarterly revenue");
        _hybridSearch.Verify(
            service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ApplyNavigationParameterAsync_WithNoPayload_LeavesTheQueryUntouched()
    {
        var viewModel = CreateViewModel();
        viewModel.QueryText = "existing";

        await viewModel.ApplyNavigationParameterAsync(null);

        viewModel.QueryText.Should().Be("existing");
        _hybridSearch.Verify(
            service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // Sorting

    [Fact]
    public async Task SearchAsync_NewResultsFollowTheSelectedSortOrder()
    {
        // Only a change of the sort box re-sorted; a new search always showed relevance order.
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Result(1, "zeta.md", 0.9f), Result(2, "alpha.md", 0.5f), Result(3, "mid.md", 0.7f) });
        var viewModel = CreateViewModel();
        viewModel.SelectedSortIndex = 3; // name
        viewModel.QueryText = "plan";

        await viewModel.SearchCommand.ExecuteAsync(null);

        viewModel.Results.Select(r => r.FileName).Should().Equal("alpha.md", "mid.md", "zeta.md");
    }

    // Saved filters

    [Fact]
    public async Task ASavedSearch_ComesBackWithTheFiltersItWasSavedWith()
    {
        // The file type and the collection were left out, though the key promises to keep the filters.
        SearchHistoryEntry? stored = null;
        _searchService.Setup(service => service.SaveSearchHistoryAsync(It.IsAny<SearchHistoryEntry>()))
            .Callback((SearchHistoryEntry entry) => stored = entry.IsSaved ? entry : stored)
            .Returns(Task.CompletedTask);
        _searchService.Setup(service => service.GetSavedFiltersAsync())
            .ReturnsAsync(() => stored is null ? [] : [stored]);
        _searchService.Setup(service => service.GetSearchHistoryAsync(It.IsAny<int>())).ReturnsAsync([]);
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync([new CollectionEntity { Id = 7, Name = "Research" }]);
        var queries = new List<SearchQuery>();
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback((SearchQuery query, CancellationToken _) => queries.Add(query))
            .ReturnsAsync(Array.Empty<SearchResult>());
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.QueryText = "invoice 2231";
        viewModel.SearchMode = SearchMode.Keyword;
        viewModel.SelectedFileTypeFilter = "image";
        viewModel.Scope.Choose(CollectionSet.Of(7));
        viewModel.TopKFilter = 5;
        viewModel.CreatedAfterDate = new DateTimeOffset(new DateTime(2026, 3, 1));

        await viewModel.SaveCurrentFilterCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().Be("Search saved");
        var saved = viewModel.SavedFilters.Should().ContainSingle().Subject;
        saved.FileTypeName.Should().Be("Images");
        saved.CollectionNames.Should().Be("Research");

        await viewModel.ClearFiltersCommand.ExecuteAsync(null);
        viewModel.SearchMode = SearchMode.Semantic;
        queries.Clear();
        await viewModel.ApplySavedFilterCommand.ExecuteAsync(saved);

        var asked = queries.Should().ContainSingle().Subject;
        asked.QueryText.Should().Be("invoice 2231");
        asked.Mode.Should().Be(SearchMode.Keyword);
        asked.FileTypeFilter.Should().Be("image");
        asked.Collections.Should().Be(CollectionSet.Of(7));
        asked.TopK.Should().Be(5);
        viewModel.CreatedAfterDate!.Value.Date.Should().Be(new DateTime(2026, 3, 1));
        viewModel.IsAdvancedFiltersOpen.Should().BeTrue();
    }

    [Fact]
    public async Task ASavedSearchInADeletedCollection_SearchesAllOfThem()
    {
        SearchQuery? asked = null;
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback((SearchQuery query, CancellationToken _) => asked = query)
            .ReturnsAsync(Array.Empty<SearchResult>());
        var viewModel = CreateViewModel();

        await viewModel.ApplySavedFilterCommand.ExecuteAsync(new SavedFilterItem { QueryText = "plan", Collections = CollectionSet.Of(7) });

        asked!.Collections.Should().BeNull();
        viewModel.Scope.Selected.Should().Be(viewModel.Scope.Options[0]);
        viewModel.IsAdvancedFiltersOpen.Should().BeFalse("nothing behind the Advanced key was changed");
    }

    [Fact]
    public async Task ASearchThatCouldNotBeSaved_IsNotReportedAsSaved()
    {
        _searchService.Setup(service => service.SaveSearchHistoryAsync(It.IsAny<SearchHistoryEntry>()))
            .ThrowsAsync(new IOException("locked"));
        var viewModel = CreateViewModel();
        viewModel.QueryText = "plan";

        await viewModel.SaveCurrentFilterCommand.ExecuteAsync(null);

        viewModel.SavedFilters.Should().BeEmpty();
        viewModel.StatusMessage.Should().StartWith("The search was not saved.");
    }

    // Overlapping searches

    [Fact]
    public async Task SearchAsync_ASlowerEarlierSearchCannotOverwriteANewerOne()
    {
        // A history click or filter change while a search was running started a second
        // search; whichever finished last won, so stale results could replace newer ones.
        var slow = new TaskCompletionSource<IReadOnlyList<SearchResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken slowToken = default;
        _hybridSearch
            .Setup(service => service.SearchAsync(It.Is<SearchQuery>(q => q.QueryText == "old"), It.IsAny<CancellationToken>()))
            .Returns((SearchQuery _, CancellationToken token) =>
            {
                slowToken = token;
                started.TrySetResult();
                return slow.Task;
            });
        _hybridSearch
            .Setup(service => service.SearchAsync(It.Is<SearchQuery>(q => q.QueryText == "new"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Result(2, "new.md", 0.8f) });
        var viewModel = CreateViewModel();

        viewModel.QueryText = "old";
        var first = viewModel.SearchCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await viewModel.SelectHistoryItemCommand.ExecuteAsync("new");

        slowToken.IsCancellationRequested.Should().BeTrue();
        slow.SetResult(new[] { Result(1, "old.md", 0.9f) });
        await first;

        viewModel.Results.Select(r => r.FileName).Should().Equal("new.md");
        viewModel.IsSearching.Should().BeFalse();
    }

    [Fact]
    public async Task ClearSearchCommand_StopsARunningSearch()
    {
        // Its results arrived on the page that had just been cleared.
        var slow = new TaskCompletionSource<IReadOnlyList<SearchResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback(() => started.TrySetResult())
            .Returns(slow.Task);
        var viewModel = CreateViewModel();
        viewModel.QueryText = "plan";
        var search = viewModel.SearchCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        viewModel.ClearSearchCommand.Execute(null);
        viewModel.IsSearching.Should().BeFalse();
        slow.SetResult([Result(1, "plan.md", 0.9f)]);
        await search;

        viewModel.Results.Should().BeEmpty();
        viewModel.StatusMessage.Should().BeEmpty();
        viewModel.IsSearching.Should().BeFalse();
    }

    [Fact]
    public async Task SearchAsync_AFailureIsNotShownAsNothingFound()
    {
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("no model"));
        var viewModel = CreateViewModel();
        viewModel.QueryText = "plan";

        await viewModel.SearchCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().Be(ReswLocalization.For().GetString("Search_SearchFailedModel"));
        viewModel.ShowNoResults.Should().BeFalse("\"try different words\" is no help when the search itself failed");
    }

    // Filters

    [Fact]
    public async Task SearchAsync_DateFiltersCoverTheWholeChosenDaysAsUtcBounds()
    {
        SearchQuery? sent = null;
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback((SearchQuery query, CancellationToken _) => sent = query)
            .ReturnsAsync(Array.Empty<SearchResult>());
        var viewModel = CreateViewModel();
        viewModel.QueryText = "report";
        viewModel.CreatedAfterDate = new DateTimeOffset(new DateTime(2026, 3, 2));
        viewModel.CreatedBeforeDate = new DateTimeOffset(new DateTime(2026, 3, 5));

        await viewModel.SearchCommand.ExecuteAsync(null);

        sent!.CreatedAfter.Should().Be(LocalDayRange.StartUtc(new DateTime(2026, 3, 2)));
        sent.CreatedBefore.Should().Be(LocalDayRange.EndUtc(new DateTime(2026, 3, 5)));
    }

    [Fact]
    public async Task SearchAsync_AFileTypeKeyGoesToTheSearch()
    {
        // The page used to pick the documents of a family such as "code" out of the best matches,
        // so it found none when ten other documents matched better.
        SearchQuery? sent = null;
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback((SearchQuery query, CancellationToken _) => sent = query)
            .ReturnsAsync(new[] { Result(1, "Program.cs", 0.9f, "cs") });
        var viewModel = CreateViewModel();
        viewModel.QueryText = "retry loop";

        await viewModel.FilterByFileTypeCommand.ExecuteAsync("code");

        sent!.FileTypeFilter.Should().Be("code");
        viewModel.Results.Select(r => r.FileName).Should().Equal("Program.cs");
    }

    [Fact]
    public async Task SearchAsync_ConnectorItemsMatchTheirChipByStoredType()
    {
        // Calendar and email items carry a display name, not a file name with an extension,
        // so matching the filter against the extension dropped every one of them.
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Result(1, "Quarterly planning sync", 0.9f, "CalendarEvent") });
        var viewModel = CreateViewModel();
        viewModel.QueryText = "planning";

        await viewModel.FilterByFileTypeCommand.ExecuteAsync("CalendarEvent");

        viewModel.Results.Should().ContainSingle().Which.FileType.Should().Be("calendarevent");
    }

    [Fact]
    public async Task Searching_leaves_the_ui_thread_free()
    {
        using var ui = new SingleThreadSynchronizationContext();
        var readOn = new List<int>();
        void Note() => readOn.Add(Environment.CurrentManagedThreadId);
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .Callback(Note)
            .ReturnsAsync([Result(1, "plan.md", 0.9f)]);
        var viewModel = CreateViewModel();
        viewModel.QueryText = "plan";

        await ui.RunAsync(() => viewModel.SearchCommand.ExecuteAsync(null));

        readOn.Should().ContainSingle().Which.Should().NotBe(ui.ThreadId);
        viewModel.Results.Should().ContainSingle();
    }

    [Fact]
    public async Task A_history_that_could_not_be_cleared_stays_on_the_page()
    {
        _searchService.Setup(service => service.GetSearchHistoryAsync(It.IsAny<int>()))
            .ReturnsAsync([new SearchHistoryEntry { Id = 1, QueryText = "salary" }]);
        _searchService.Setup(service => service.ClearSearchHistoryAsync()).ThrowsAsync(new IOException("locked"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        await viewModel.ClearHistoryCommand.ExecuteAsync(null);

        viewModel.SearchHistory.Select(item => item.QueryText).Should().Equal("salary");
        viewModel.StatusMessage.Should().Be("The search history was not cleared. Try again; the log has the reason.");
    }

    [Fact]
    public async Task A_result_names_the_collections_its_document_is_in()
    {
        // The page looked the document up again, without its collections, and showed none.
        _hybridSearch
            .Setup(service => service.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SearchResult { DocumentId = 1, FileName = "plan.md", CollectionNames = ["Research", "2026"] }]);
        var viewModel = CreateViewModel();
        viewModel.QueryText = "plan";

        await viewModel.SearchCommand.ExecuteAsync(null);

        viewModel.Results.Should().ContainSingle().Which.CollectionNames.Should().Equal("Research", "2026");
    }

    private static SearchResult Result(long documentId, string fileName, float score, string fileType = "md") =>
        new()
        {
            DocumentId = documentId,
            ChunkId = documentId * 10,
            FileName = fileName,
            FilePath = Path.Combine(Path.GetTempPath(), fileName),
            FileType = fileType,
            MatchedText = "matched text",
            Score = score
        };

    private SearchViewModel CreateViewModel() =>
        new(
            _searchService.Object,
            _hybridSearch.Object,
            _collectionService.Object,
            _activeProfile.Object,
            _logger.Object,
            ReswLocalization.For(),
            _workflowLaunchService.Object);
}
