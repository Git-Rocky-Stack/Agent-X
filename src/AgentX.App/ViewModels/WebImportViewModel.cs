using System.Collections.ObjectModel;
using AgentX.App.Helpers;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Web;
using AgentX.Core.Services.Web.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The Web Import page: pages by address, the items a feed lists, and the pages of a sitemap, all
/// saved to the Knowledge Vault. One thing runs at a time.
/// </summary>
public partial class WebImportViewModel : ObservableObject
{
    /// <summary>How many pages of one sitemap are imported; the page says so.</summary>
    private const int MaxSitemapPages = 100;

    /// <summary>More than the preview's lines can hold; the display trims the rest.</summary>
    private const int PreviewLength = 2000;

    private readonly IWebImportService _webImport;
    private readonly IWebScraperService _webScraper;
    private readonly IFeedService _feeds;
    private readonly ISitemapParser _sitemaps;
    private readonly ILocalizationService _localization;

    private CancellationTokenSource? _stop;

    /// <summary>True while anything on the page runs.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewUrlCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportUrlsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportFeedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportSitemapCommand))]
    private bool _isBusy;

    /// <summary>The addresses, one per line. After an import, those that were not imported stay.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewUrlCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportUrlsCommand))]
    private string _urlInput = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportFeedCommand))]
    private string _feedUrl = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportSitemapCommand))]
    private string _sitemapUrl = string.Empty;

    [ObservableProperty] private bool _hasPreview;
    [ObservableProperty] private string _previewTitle = string.Empty;
    [ObservableProperty] private string _previewSite = string.Empty;
    [ObservableProperty] private string _previewAuthor = string.Empty;
    [ObservableProperty] private string _previewWords = string.Empty;
    [ObservableProperty] private string _previewContent = string.Empty;

    /// <summary>True once the last import has a page to list.</summary>
    [ObservableProperty] private bool _hasResults;

    /// <summary>The collection that everything imported here goes into.</summary>
    public CollectionPicker TargetCollection { get; }

    public WebImportRun Pages { get; } = new();

    public WebImportRun Feed { get; } = new();

    public WebImportRun Sitemap { get; } = new();

    /// <summary>One row per page of the last import, listed as soon as the page is done.</summary>
    public ObservableCollection<WebImportResultItem> ImportResults { get; } = [];

    public WebImportViewModel(
        IWebImportService webImport,
        IWebScraperService webScraper,
        IFeedService feeds,
        ISitemapParser sitemaps,
        ICollectionService collections,
        ILocalizationService localization)
    {
        _webImport = webImport;
        _webScraper = webScraper;
        _feeds = feeds;
        _sitemaps = sitemaps;
        _localization = localization;
        TargetCollection = new CollectionPicker(collections, localization.GetString("WebImport_NoCollection"));
    }

    public Task InitializeAsync() => TargetCollection.LoadAsync();

    // ---- Pages by address ----

    private bool CanReadPages => !IsBusy && !string.IsNullOrWhiteSpace(UrlInput);

    [RelayCommand(CanExecute = nameof(CanReadPages))]
    private Task PreviewUrlAsync() => RunAsync(Pages, _localization.GetString("WebImport_ReadingPage"), async ct =>
    {
        HasPreview = false;
        var page = await _webScraper.ExtractContentAsync(AddressesIn(UrlInput)[0], ct);
        if (!page.Success)
        {
            return Outcome.Failed(Describe(page.Problem ?? WebImportProblem.Other));
        }

        PreviewTitle = page.Title;
        PreviewSite = string.IsNullOrWhiteSpace(page.SiteName) ? new Uri(page.Url).Host : page.SiteName;
        PreviewAuthor = string.IsNullOrWhiteSpace(page.Author)
            ? string.Empty
            : _localization.GetString("WebImport_AuthorNamed", page.Author);
        PreviewWords = CountWords(page.WordCount);
        PreviewContent = page.Content.Length > PreviewLength ? page.Content[..PreviewLength] : page.Content;
        HasPreview = true;
        return null;
    });

    [RelayCommand(CanExecute = nameof(CanReadPages))]
    private Task ImportUrlsAsync()
    {
        HasPreview = false;
        var urls = AddressesIn(UrlInput);
        return RunAsync(Pages, _localization.GetString("WebImport_Importing"), async ct =>
        {
            var settled = new HashSet<string>();
            try
            {
                var outcome = await ImportAsync(Pages, urls.Count, _webImport.ImportFromUrlsAsync(urls, TargetCollection.SelectedId, ct), settled);
                if (urls.Count > 1 || !outcome.IsFailure)
                {
                    return outcome;
                }

                // The one address is still in the field, so its reason stands beside it and not in a list.
                var reason = ImportResults[0].Detail;
                ImportResults.Clear();
                HasResults = false;
                return Outcome.Failed(reason);
            }
            finally
            {
                UrlInput = string.Join(Environment.NewLine, urls.Where(url => !settled.Contains(url)));
            }
        });
    }

    /// <summary>A text box ends its lines with a carriage return, pasted text often with a line feed.</summary>
    private static IReadOnlyList<string> AddressesIn(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // ---- A feed ----

    private bool CanReadFeed => !IsBusy && !string.IsNullOrWhiteSpace(FeedUrl);

    /// <summary>Imports what the feed lists right now, once; no subscription is stored.</summary>
    [RelayCommand(CanExecute = nameof(CanReadFeed))]
    private Task ImportFeedAsync()
    {
        var address = FeedUrl.Trim();
        return RunAsync(Feed, _localization.GetString("WebImport_ReadingFeed"), async ct =>
        {
            if (!_webScraper.IsValidUrl(address))
            {
                return Outcome.Failed(Describe(WebImportProblem.InvalidAddress));
            }

            var feed = await _feeds.ParseFeedAsync(address, ct);
            var urls = feed.Items.Select(item => item.Url).OfType<string>().Where(url => url.Length > 0).ToList();
            return urls.Count == 0
                ? Outcome.Failed(_localization.GetString("WebImport_FeedEmpty"))
                : await ImportListedAsync(Feed, address, urls, ct);
        });
    }

    // ---- A sitemap ----

    private bool CanReadSitemap => !IsBusy && !string.IsNullOrWhiteSpace(SitemapUrl);

    [RelayCommand(CanExecute = nameof(CanReadSitemap))]
    private Task ImportSitemapAsync()
    {
        var address = SitemapUrl.Trim();
        return RunAsync(Sitemap, _localization.GetString("WebImport_ReadingSitemap"), async ct =>
        {
            if (!_webScraper.IsValidUrl(address))
            {
                return Outcome.Failed(Describe(WebImportProblem.InvalidAddress));
            }

            var listed = await _sitemaps.ParseSitemapAsync(address, ct);
            if (listed.Count == 0)
            {
                return Outcome.Failed(_localization.GetString("WebImport_SitemapEmpty"));
            }

            var outcome = await ImportListedAsync(Sitemap, address, listed.Take(MaxSitemapPages).ToList(), ct);
            return listed.Count <= MaxSitemapPages || outcome.IsFailure
                ? outcome
                : outcome with
                {
                    Detail = $"{outcome.Detail} {_localization.GetString("WebImport_SitemapLimit", Figures.Grouped(listed.Count), MaxSitemapPages)}".Trim(),
                };
        });
    }

    // ---- Running ----

    [RelayCommand]
    private void Stop() => _stop?.Cancel();

    /// <summary>Runs the work of one key and shows beside that key how it ended.</summary>
    private async Task RunAsync(WebImportRun run, string whatItDoes, Func<CancellationToken, Task<Outcome?>> work)
    {
        using var stop = new CancellationTokenSource();
        _stop = stop;
        IsBusy = true;
        run.IsRunning = true;
        run.Outcome = Outcome.Working(whatItDoes);

        Outcome? ended;
        try
        {
            ended = await work(stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            ended = run.IsCounting
                ? Outcome.Stopped(_localization.GetString("WebImport_Stopped", ImportResults.Count(row => row.State == WebImportRowState.Imported)))
                : null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The web import failed");
            ended = Outcome.Failed(Describe(WebImportException.ProblemOf(ex)));
        }

        _stop = null;
        run.IsCounting = false;
        run.IsRunning = false;
        run.Outcome = ended;
        IsBusy = false;
    }

    /// <summary>Addresses a site lists are remote content, held to that site's own network zone.</summary>
    private Task<Outcome> ImportListedAsync(WebImportRun run, string source, IReadOnlyList<string> urls, CancellationToken ct)
    {
        run.Outcome = Outcome.Working(_localization.GetString("WebImport_Importing"));
        return ImportAsync(run, urls.Count, _webImport.ImportDiscoveredUrlsAsync(source, urls, TargetCollection.SelectedId, ct));
    }

    /// <param name="settled">Receives the addresses that need no second try: imported, or already in the vault.</param>
    private async Task<Outcome> ImportAsync(
        WebImportRun run, int total, IAsyncEnumerable<WebImportResult> results, ISet<string>? settled = null)
    {
        ImportResults.Clear();
        HasResults = false;
        run.Total = total;
        run.IsCounting = true;
        ShowProgress(run, 0);

        await foreach (var result in results)
        {
            ImportResults.Add(Describe(result));
            HasResults = true;
            ShowProgress(run, ImportResults.Count);
            if (result.Success || result.Problem == WebImportProblem.AlreadyInVault)
            {
                settled?.Add(result.Url);
            }
        }

        return Conclude(
            ImportResults.Count(row => row.State == WebImportRowState.Imported),
            ImportResults.Count(row => row.State == WebImportRowState.AlreadyThere),
            total);
    }

    /// <summary>A page that was in the vault before is where the user wants it, so it is no failure.</summary>
    private Outcome Conclude(int imported, int alreadyThere, int total)
    {
        var missing = total - imported - alreadyThere;
        if (missing == 0)
        {
            var there = _localization.GetString("WebImport_AlreadyThereCount", alreadyThere);
            return imported == 0
                ? Outcome.Done(there)
                : Outcome.Done(_localization.GetString("WebImport_AllImported", imported), alreadyThere == 0 ? string.Empty : there);
        }

        if (missing == total)
        {
            return Outcome.Failed(_localization.GetString("WebImport_NoneImported"));
        }

        return Outcome.Partly(
            _localization.GetString("WebImport_SomeImported"),
            alreadyThere == 0
                ? _localization.GetString("WebImport_SomeImportedCount", imported, missing)
                : _localization.GetString("WebImport_SomeImportedThereCount", imported, alreadyThere, missing));
    }

    private void ShowProgress(WebImportRun run, int done)
    {
        run.Done = done;
        run.ProgressText = _localization.GetString("WebImport_Progress", done, run.Total);
    }

    // ---- Results ----

    [RelayCommand]
    private void ClearResults()
    {
        ImportResults.Clear();
        HasResults = false;
        Pages.Outcome = null;
        Feed.Outcome = null;
        Sitemap.Outcome = null;
    }

    private WebImportResultItem Describe(WebImportResult result) => result switch
    {
        { Document: { } document } => new WebImportResultItem(
            WebImportRowState.Imported, _localization.GetString("WebImport_RowImported"),
            document.FileName, result.Url, CountWords(document.WordCount)),
        { Problem: WebImportProblem.AlreadyInVault } => new WebImportResultItem(
            WebImportRowState.AlreadyThere, _localization.GetString("WebImport_RowAlreadyThere"),
            result.ExistingFileName ?? result.Url,
            result.ExistingFileName is null ? Describe(WebImportProblem.AlreadyInVault) : result.Url),
        _ => new WebImportResultItem(
            WebImportRowState.Failed, _localization.GetString("WebImport_RowFailed"),
            result.Url, Describe(result.Problem ?? WebImportProblem.Other)),
    };

    private string CountWords(long words) => _localization.GetString("WebImport_WordCount", Figures.Grouped(words));

    /// <summary>What happened and, where something can be done about it, what.</summary>
    private string Describe(WebImportProblem problem) => problem switch
    {
        WebImportProblem.InvalidAddress => _localization.GetString("WebImport_InvalidAddress"),
        WebImportProblem.NotFound => _localization.GetString("WebImport_NotFound"),
        WebImportProblem.AccessRefused => _localization.GetString("WebImport_AccessRefused"),
        WebImportProblem.SiteError => _localization.GetString("WebImport_SiteError"),
        WebImportProblem.Unreachable => _localization.GetString("WebImport_Unreachable"),
        WebImportProblem.TooSlow => _localization.GetString("WebImport_TooSlow"),
        WebImportProblem.TooLarge => _localization.GetString("WebImport_TooLarge"),
        WebImportProblem.PrivateAddress => _localization.GetString("WebImport_PrivateAddress"),
        WebImportProblem.NothingToRead => _localization.GetString("WebImport_NothingToRead"),
        WebImportProblem.NoTranscript => _localization.GetString("WebImport_NoTranscript"),
        WebImportProblem.UnexpectedFormat => _localization.GetString("WebImport_UnexpectedFormat"),
        WebImportProblem.AlreadyInVault => _localization.GetString("WebImport_AlreadyInVault"),
        WebImportProblem.CollectionMissing => _localization.GetString("WebImport_CollectionMissing"),
        _ => _localization.GetString("WebImport_NotImported"),
    };
}

public enum WebImportRowState
{
    Imported,
    AlreadyThere,
    Failed,
}

/// <summary>A page of the last import: its document and address, or its address and why it was not imported.</summary>
public sealed record WebImportResultItem(WebImportRowState State, string StateText, string Name, string Detail, string Words = "")
{
    /// <summary>For the row's lamp: the page is in the vault, or it is not.</summary>
    public string Status => State == WebImportRowState.Failed ? "failed" : "success";
}
