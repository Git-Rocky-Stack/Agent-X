using System.Runtime.CompilerServices;
using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Web;
using AgentX.Core.Services.Web.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class WebImportViewModelTests
{
    private const string First = "https://example.com/first";
    private const string Second = "https://example.com/second";

    private readonly Mock<IWebImportService> _webImport = new();
    private readonly Mock<IWebScraperService> _webScraper = new();
    private readonly Mock<IFeedService> _feeds = new();
    private readonly Mock<ISitemapParser> _sitemaps = new();
    private readonly Mock<ICollectionService> _collections = new();
    private readonly Dictionary<string, WebImportProblem> _problems = [];
    private readonly List<string> _asked = [];

    public WebImportViewModelTests()
    {
        _webScraper.Setup(scraper => scraper.IsValidUrl(It.IsAny<string>())).Returns((string url) => url.StartsWith("http", StringComparison.Ordinal));
        _webImport.Setup(import => import.ImportFromUrlsAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .Returns((IReadOnlyList<string> urls, long? _, CancellationToken ct) => ImportAsync(urls, ct));
        _webImport.Setup(import => import.ImportDiscoveredUrlsAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .Returns((string _, IReadOnlyList<string> urls, long? _, CancellationToken ct) => ImportAsync(urls, ct));
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Every_line_is_an_address_however_the_lines_end(string lineEnd)
    {
        // A WinUI text box ends its lines with a carriage return alone; the page split on line feeds.
        var sut = CreateSut();
        sut.UrlInput = $"{First}{lineEnd}  {Second} {lineEnd}";

        await sut.ImportUrlsCommand.ExecuteAsync(null);

        _asked.Should().Equal(First, Second);
        sut.Pages.Outcome.Should().Be(Outcome.Done("Imported: 2"));
        sut.UrlInput.Should().BeEmpty();
    }

    [Fact]
    public async Task What_was_not_imported_is_listed_with_its_reason_and_stays_in_the_field()
    {
        _problems[Second] = WebImportProblem.NotFound;
        var sut = CreateSut();
        sut.UrlInput = $"{First}\r{Second}";

        await sut.ImportUrlsCommand.ExecuteAsync(null);

        sut.ImportResults.Should().Equal(
            new WebImportResultItem(WebImportRowState.Imported, "Imported", "first.md", First, "Words: 12"),
            new WebImportResultItem(WebImportRowState.Failed, "Failed", Second, "The site has no page at this address. Check the address."));
        sut.Pages.Outcome.Should().Be(Outcome.Partly(
            "Some pages were not imported", "Imported: 1. Not imported: 1. The reasons are under Import Results."));
        sut.UrlInput.Should().Be(Second, "it can be corrected and tried again");
    }

    [Fact]
    public async Task The_only_address_has_its_reason_beside_the_field_and_stays_there()
    {
        _problems["notes"] = WebImportProblem.InvalidAddress;
        var sut = CreateSut();
        sut.UrlInput = "notes";

        await sut.ImportUrlsCommand.ExecuteAsync(null);

        sut.Pages.Outcome!.IsFailure.Should().BeTrue();
        sut.Pages.Outcome.Text.Should().StartWith("This is not a web address.");
        sut.HasResults.Should().BeFalse("a list of one would only repeat it");
        sut.UrlInput.Should().Be("notes");
    }

    [Fact]
    public async Task A_page_already_in_the_vault_names_its_document_and_leaves_the_field()
    {
        _problems[First] = WebImportProblem.AlreadyInVault;
        var sut = CreateSut();
        sut.UrlInput = First;

        await sut.ImportUrlsCommand.ExecuteAsync(null);

        sut.ImportResults.Should().Equal(
            new WebImportResultItem(WebImportRowState.AlreadyThere, "Already there", "old.md", First));
        sut.ImportResults.Single().Status.Should().Be("success", "the page is where the user wants it");
        sut.Pages.Outcome.Should().Be(Outcome.Done("Already in the Knowledge Vault: 1"));
        sut.UrlInput.Should().BeEmpty("trying it again would change nothing");
    }

    [Fact]
    public async Task Pages_that_were_there_before_are_counted_apart_from_new_and_failed_ones()
    {
        _problems[First] = WebImportProblem.AlreadyInVault;
        var sut = CreateSut();
        sut.UrlInput = $"{First}\r{Second}";

        await sut.ImportUrlsCommand.ExecuteAsync(null);
        sut.Pages.Outcome.Should().Be(Outcome.Done("Imported: 1", "Already in the Knowledge Vault: 1"));

        _problems["https://example.com/gone"] = WebImportProblem.NotFound;
        sut.UrlInput = $"{First}\r{Second}\rhttps://example.com/gone";

        await sut.ImportUrlsCommand.ExecuteAsync(null);
        sut.Pages.Outcome.Should().Be(Outcome.Partly(
            "Some pages were not imported",
            "Imported: 1. Already in the Knowledge Vault: 1. Not imported: 1. The reasons are under Import Results."));
    }

    [Fact]
    public async Task Stopping_keeps_what_was_imported_until_then()
    {
        var sut = CreateSut();
        sut.UrlInput = $"{First}\r{Second}";
        sut.ImportResults.CollectionChanged += (_, change) =>
        {
            if (change.NewItems is not null)
            {
                sut.StopCommand.Execute(null);
            }
        };

        await sut.ImportUrlsCommand.ExecuteAsync(null);

        sut.Pages.Outcome.Should().Be(Outcome.Stopped("Stopped. Pages imported before that: 1"));
        sut.ImportResults.Should().ContainSingle();
        sut.UrlInput.Should().Be(Second);
        sut.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task One_thing_runs_at_a_time_and_shows_beside_its_own_key()
    {
        var reading = new TaskCompletionSource<FeedInfo>();
        _feeds.Setup(feeds => feeds.ParseFeedAsync("https://example.com/feed.xml", It.IsAny<CancellationToken>())).Returns(reading.Task);
        var sut = CreateSut();
        sut.UrlInput = First;
        sut.FeedUrl = "https://example.com/feed.xml";

        var import = sut.ImportFeedCommand.ExecuteAsync(null);

        sut.Feed.Outcome.Should().Be(Outcome.Working("Reading the feed"));
        sut.Pages.Outcome.Should().BeNull();
        sut.ImportUrlsCommand.CanExecute(null).Should().BeFalse();

        reading.SetResult(new FeedInfo { Items = [new FeedItem { Url = First }] });
        await import;
        sut.Feed.Outcome.Should().Be(Outcome.Done("Imported: 1"));
        sut.ImportUrlsCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task A_failure_says_what_to_check_and_not_the_programs_reason()
    {
        _feeds.Setup(feeds => feeds.ParseFeedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("No such host is known. (example.com:443)"));
        var sut = CreateSut();
        sut.FeedUrl = "https://example.com/feed.xml";

        await sut.ImportFeedCommand.ExecuteAsync(null);

        sut.Feed.Outcome.Should().Be(Outcome.Failed("The site could not be reached. Check the address and your connection."));
    }

    [Fact]
    public async Task A_long_sitemap_says_how_much_of_it_was_taken()
    {
        _sitemaps.Setup(sitemaps => sitemaps.ParseSitemapAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(1, 120).Select(page => $"https://example.com/{page}").ToList());
        var sut = CreateSut();
        sut.SitemapUrl = " https://example.com/sitemap.xml ";

        await sut.ImportSitemapCommand.ExecuteAsync(null);

        _asked.Should().HaveCount(100);
        sut.Sitemap.Outcome.Should().Be(Outcome.Done("Imported: 100", "Pages in the sitemap: 120. Only the first 100 were taken."));
    }

    [Fact]
    public async Task The_preview_shows_what_the_first_address_holds()
    {
        _webScraper.Setup(scraper => scraper.ExtractContentAsync(First, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WebContent { Success = true, Url = First, Title = "Bearings", Content = "Text", WordCount = 1234 });
        var sut = CreateSut();
        sut.UrlInput = $"{First}\r{Second}";

        await sut.PreviewUrlCommand.ExecuteAsync(null);

        (sut.HasPreview, sut.PreviewTitle, sut.PreviewSite, sut.PreviewAuthor).Should().Be((true, "Bearings", "example.com", ""));
        sut.PreviewWords.Should().Be($"Words: {1234:N0}");
        sut.Pages.Outcome.Should().BeNull("the preview is the result");
    }

    [Fact]
    public async Task A_page_that_cannot_be_read_has_no_preview()
    {
        _webScraper.Setup(scraper => scraper.ExtractContentAsync(First, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WebContent { Url = First, Problem = WebImportProblem.AccessRefused, ErrorMessage = "Network error: 403" });
        var sut = CreateSut();
        sut.UrlInput = First;

        await sut.PreviewUrlCommand.ExecuteAsync(null);

        sut.HasPreview.Should().BeFalse();
        sut.Pages.Outcome.Should().Be(Outcome.Failed("The site did not allow access. The page may need a sign-in."));
    }

    private WebImportViewModel CreateSut() => new(
        _webImport.Object, _webScraper.Object, _feeds.Object, _sitemaps.Object, _collections.Object, ReswLocalization.For());

    private async IAsyncEnumerable<WebImportResult> ImportAsync(
        IReadOnlyList<string> urls, [EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var url in urls)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            _asked.Add(url);
            yield return _problems.TryGetValue(url, out var problem)
                ? new WebImportResult
                {
                    Url = url,
                    Problem = problem,
                    ExistingFileName = problem == WebImportProblem.AlreadyInVault ? "old.md" : null,
                }
                : new WebImportResult
                {
                    Url = url,
                    Document = new DocumentEntity { FileName = $"{url.Split('/')[^1]}.md", WordCount = 12 },
                };
        }
    }
}
