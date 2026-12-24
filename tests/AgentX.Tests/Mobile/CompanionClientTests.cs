using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Search.Models;
using AgentX.Mobile.Models;
using AgentX.Mobile.Services;
using AgentX.Mobile.ViewModels;
using AgentX.Tests.Services.Api;
using FluentAssertions;
using Moq;
using Moq.Language.Flow;
using Xunit;

namespace AgentX.Tests.Mobile;

/// <summary>
/// The Android companion's client, models and view models against the desktop's real local API, so a
/// change of the routes or their JSON on one side fails here and not on the phone.
/// </summary>
public sealed class CompanionClientTests
{
    private static AgentXApiClient ClientOf(ApiHostHarness desktop, string? token = ApiHostHarness.Token) =>
        new($"http://localhost:{desktop.Port}", token);

    private static void Hold(ApiHostHarness desktop, params DocumentEntity[] documents) =>
        Reading(desktop).ReturnsAsync(documents);

    private static ISetup<IDocumentService, Task<IReadOnlyList<DocumentEntity>>> Reading(ApiHostHarness desktop) =>
        desktop.Documents.Setup(d => d.GetAllDocumentsAsync(
            It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
            It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()));

    [Fact]
    public async Task Documents_ArriveWithTheirStateInTheDesktopsWords()
    {
        await using var desktop = await ApiHostHarness.StartAsync();
        var imported = new DateTime(2026, 5, 4, 12, 0, 0, DateTimeKind.Utc);
        Hold(desktop, new DocumentEntity { Id = 11, FileName = "report.pdf", FileType = ".pdf", FileSizeBytes = 2048, ImportedAt = imported, IndexingStatus = "completed" });
        using var client = ClientOf(desktop);

        var result = await client.GetDocumentsAsync();

        var document = result.Data.Should().ContainSingle().Subject;
        document.FileName.Should().Be("report.pdf");
        document.StatusTone.Should().Be(Tone.Go);
        document.Facts.Should().Be($"Indexed, PDF, {2.0:F1} KB, {imported.ToLocalTime():d}");
    }

    [Fact]
    public async Task Health_ReportsTheVersionAndTheCounts()
    {
        await using var desktop = await ApiHostHarness.StartAsync();
        desktop.Documents.Setup(d => d.GetTotalDocumentCountAsync()).ReturnsAsync(7L);
        desktop.Conversations.Setup(c => c.GetConversationCountAsync()).ReturnsAsync(3);
        using var client = ClientOf(desktop);

        var health = (await client.GetHealthAsync()).Data!;

        health.Version.Should().NotBeEmpty();
        (health.DocumentCount, health.ConversationCount).Should().Be((7, 3));
    }

    [Fact]
    public async Task WithoutAToken_NothingIsSentAndThePhoneIsNotAtFault()
    {
        await using var desktop = await ApiHostHarness.StartAsync();
        using var client = ClientOf(desktop, token: null);
        var page = new DocumentsViewModel(client);

        await page.LoadIfNeededAsync();

        page.Notice!.Tone.Should().Be(Tone.Off);
        page.NeedsConnection.Should().BeTrue();
        page.IsEmpty.Should().BeFalse("a list that was not read is not an empty vault");
        desktop.Documents.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task ARefusedToken_IsAFaultThatNamesTheToken()
    {
        await using var desktop = await ApiHostHarness.StartAsync();
        using var client = ClientOf(desktop, "an old token");

        var result = await client.GetDocumentsAsync();

        result.Status.Should().Be(ApiStatus.Unauthorized);
        result.ErrorMessage.Should().Contain("does not accept the token");
    }

    [Fact]
    public async Task NoAnswer_IsSaidWithoutTheTechnicalReason()
    {
        using var client = new AgentXApiClient($"http://localhost:{ApiHostHarness.GetFreeTcpPort()}", ApiHostHarness.Token);

        var result = await client.GetDocumentsAsync();

        result.Status.Should().Be(ApiStatus.Unreachable);
        result.ErrorMessage.Should().StartWith("Agent-X did not answer.").And.NotContainAny("Exception", "http", "(", "refused");
    }

    [Fact]
    public async Task AFaultOfTheDesktop_DoesNotShowItsErrorText()
    {
        await using var desktop = await ApiHostHarness.StartAsync();
        Reading(desktop).ThrowsAsync(new InvalidOperationException("SQLite Error 5: 'database is locked'."));
        using var client = ClientOf(desktop);

        var result = await client.GetDocumentsAsync();

        result.Status.Should().Be(ApiStatus.Error);
        result.ErrorMessage.Should().NotContainAny("SQLite", "HTTP", "500");
    }

    [Theory]
    [InlineData("not an address")]
    [InlineData("ftp://localhost:9846")]
    [InlineData("http://192.168.1.10:9846")]
    public void AnAddressThatIsRefused_SaysWhyInPlainWords(string address)
    {
        using var client = new AgentXApiClient();

        var refusal = client.Invoking(c => c.SetBaseUrl(address)).Should().Throw<ApiAddressException>().Which;

        refusal.Message.Should().NotContainAny("Parameter", "loopback", "URL");
        client.BaseUrl.Should().Be(AgentXApiClient.DefaultBaseUrl);
    }

    [Fact]
    public async Task AList_IsReadAgainOnlyAfterTheConnectionChanged()
    {
        await using var desktop = await ApiHostHarness.StartAsync();
        Hold(desktop, new DocumentEntity { Id = 1, FileName = "a.md", FileType = ".md", IndexingStatus = "pending" });
        using var client = ClientOf(desktop);
        var page = new DocumentsViewModel(client);

        await page.LoadIfNeededAsync();
        await page.LoadIfNeededAsync();
        desktop.Documents.Invocations.Should().ContainSingle("the list on screen is still that of this connection");

        client.SetToken("an old token");
        await page.LoadIfNeededAsync();

        page.Notice!.Tone.Should().Be(Tone.Fault);
        page.Items.Should().ContainSingle("what was read stays until something newer is there");
    }

    [Fact]
    public async Task AnEmptyVault_SaysSo()
    {
        await using var desktop = await ApiHostHarness.StartAsync();
        Hold(desktop);
        using var client = ClientOf(desktop);
        var page = new DocumentsViewModel(client);

        await page.LoadIfNeededAsync();

        page.IsEmpty.Should().BeTrue();
        page.Notice.Should().BeNull();
    }

    [Fact]
    public async Task ASearch_ShowsItsPassages_AndTheNextOneWithoutAnyReplacesThem()
    {
        await using var desktop = await ApiHostHarness.StartAsync();
        IReadOnlyList<SearchResult> found = [new SearchResult { DocumentId = 1, FileName = "a.md", MatchedText = "Wear\r\n\r\nstays  low.", Score = 1.2f }];
        desktop.Search
            .Setup(s => s.SearchAsync(It.IsAny<SearchQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SearchQuery query, CancellationToken _) => query.QueryText == "wear" ? found : []);
        using var client = ClientOf(desktop);
        var page = new SearchViewModel(client) { Query = " wear " };

        await page.SearchCommand.ExecuteAsync(null);

        var passage = page.Results.Should().ContainSingle().Subject;
        passage.Passage.Should().Be("Wear stays low.");
        passage.Relevance.Should().Be("Relevance: 100%", "a rank-based score can pass 1");
        page.Notice.Should().Be(Notice.Done("Passages: 1"));

        page.Query = "zebra";
        await page.SearchCommand.ExecuteAsync(null);

        page.Results.Should().BeEmpty();
        page.Notice!.Tone.Should().Be(Tone.Off);
    }

    [Theory]
    [InlineData("openai/gpt-4o", "gpt-4o, Messages: 6, 5h ago")]
    [InlineData("", "Messages: 6, 5h ago")]
    public void AConversation_StatesItsFactsInOneLine(string modelId, string expected)
    {
        var chat = new ConversationDto { ModelId = modelId, MessageCount = 6, UpdatedAt = DateTime.UtcNow.AddHours(-5).AddMinutes(-1) };

        chat.Facts.Should().Be(expected);
    }
}
