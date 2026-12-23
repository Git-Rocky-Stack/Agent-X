using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.OAuth;
using AgentX.Core.Services.Plugins;
using AgentX.Core.Services.Plugins.Calendar.Models;
using AgentX.Core.Services.Plugins.Email;
using AgentX.Core.Services.Plugins.Email.Models;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services.Email;

/// <summary>
/// Integration tests for the Email sync pipeline:
/// EmailSyncService -> EmailTriageProcessor -> IInboxService.UpsertExternalAsync
/// and EmailPlugin lifecycle.
/// </summary>
public sealed class EmailIntegrationTests : IDisposable
{
    private readonly Mock<IInboxService> _inboxService;
    private readonly Mock<IOAuthService> _oauthService;
    private readonly Mock<IEmailProvider> _gmailProvider;
    private readonly Mock<IEmailProvider> _outlookProvider;
    private readonly EmailTriageProcessor _processor;
    private readonly EmailSyncService _syncService;
    private readonly string _tempDir;
    private readonly ILogger _logger;

    public EmailIntegrationTests()
    {
        _inboxService = new Mock<IInboxService>(MockBehavior.Strict);
        _oauthService = new Mock<IOAuthService>(MockBehavior.Loose);
        _gmailProvider = new Mock<IEmailProvider>(MockBehavior.Strict);
        _outlookProvider = new Mock<IEmailProvider>(MockBehavior.Strict);
        _logger = new LoggerConfiguration().CreateLogger();

        _processor = new EmailTriageProcessor(_logger);
        _tempDir = Path.Combine(Path.GetTempPath(), $"agentx-email-int-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        _syncService = new EmailSyncService(
            _inboxService.Object, _processor, _logger, _tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
        catch { /* best effort */ }
    }

    // -- Helpers ------------------------------------------------------------------

    private static EmailMessage CreateMessage(
        string id = "msg-1",
        string subject = "Sprint Review",
        string folderId = "INBOX",
        string sourceProvider = "google",
        bool isStarred = true,
        bool hasAttachments = true)
    {
        return new EmailMessage
        {
            Id = id,
            Subject = subject,
            BodyPreview = "Please review the sprint deliverables.",
            BodyText = "Please review the sprint deliverables before EOD.",
            From = new EmailContact { DisplayName = "Alice", EmailAddress = "alice@example.com" },
            To = [new() { DisplayName = "Bob", EmailAddress = "bob@example.com" }],
            Cc = [new() { DisplayName = "Charlie", EmailAddress = "charlie@example.com" }],
            ReceivedAt = DateTime.UtcNow.AddHours(-2),
            IsRead = false,
            IsStarred = isStarred,
            HasAttachments = hasAttachments,
            FolderId = folderId,
            FolderName = folderId,
            ThreadId = "thread-1",
            SourceProvider = sourceProvider,
            AttachmentNames = hasAttachments ? ["report.pdf"] : [],
            WebLink = $"https://mail.google.com/mail/u/0/#inbox/{id}",
        };
    }

    private static EmailSyncSettings DefaultSettings(params string[] enabledFolderIds)
    {
        var settings = new EmailSyncSettings();
        foreach (var id in enabledFolderIds)
            settings.EnabledFolders[id] = true;
        return settings;
    }

    private static ExternalTriageResult Created(InboxItemEntity item) =>
        new(item, ExternalTriageOutcome.Created);

    private InboxItemEntity CreateInboxItem(long id = 1, DateTime? addedAt = null, DateTime? processedAt = null)
    {
        return new InboxItemEntity
        {
            Id = id,
            FilePath = $@"C:\Temp\AgentX\ExternalItems\com.agentx.email\email-{id}.txt",
            Status = "accepted",
            AddedAt = addedAt ?? DateTime.UtcNow,
            ProcessedAt = processedAt ?? DateTime.UtcNow,
            SourcePluginId = "com.agentx.email",
            SourceCategory = nameof(EmailCategory.ActionRequired),
            ExternalId = $"google:INBOX:msg-{id}",
        };
    }

    private void SetupGmailProvider(params EmailMessage[] messages)
    {
        _gmailProvider.SetupGet(p => p.ProviderId).Returns("google");
        _gmailProvider
            .Setup(p => p.ListFoldersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailFolderInfo>
            {
                new() { Id = "INBOX", Name = "Inbox", TotalCount = 42, UnreadCount = 10, SourceProvider = "google" },
            });
        _gmailProvider
            .Setup(p => p.GetMessagesAsync("INBOX", It.IsAny<int>(),
                It.IsAny<string?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((messages.ToList() as IReadOnlyList<EmailMessage>, (string?)"gmail-delta-1"));
    }

    private void SetupOutlookProvider(params EmailMessage[] messages)
    {
        _outlookProvider.SetupGet(p => p.ProviderId).Returns("microsoft");
        _outlookProvider
            .Setup(p => p.ListFoldersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailFolderInfo>
            {
                new() { Id = "AAMkAGI2AAA=", Name = "Inbox", TotalCount = 100, UnreadCount = 20, SourceProvider = "microsoft" },
            });
        _outlookProvider
            .Setup(p => p.GetMessagesAsync("AAMkAGI2AAA=", It.IsAny<int>(),
                It.IsAny<string?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((messages.ToList() as IReadOnlyList<EmailMessage>, (string?)"ms-delta-1"));
    }

    // -- EmailSyncService integration tests ------------------------------------

    [Fact]
    public async Task SyncAsync_SingleProvider_ProcessesAllEmailsThroughInbox()
    {
        var msg1 = CreateMessage("msg-1", "Sprint Review");
        var msg2 = CreateMessage("msg-2", "Action Item");
        SetupGmailProvider(msg1, msg2);

        _inboxService
            .Setup(i => i.UpsertExternalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(Created(CreateInboxItem()));

        var settings = DefaultSettings("INBOX");

        var result = await _syncService.SyncAsync([_gmailProvider.Object], settings);

        result.Should().NotBeNull();
        result.ItemsFailed.Should().Be(0);
        result.IsSuccess.Should().BeTrue();

        // Both fixtures carry "Please review the sprint deliverables before EOD",
        // so the triage category the sync service forwards is ActionRequired.
        _inboxService.Verify(i => i.UpsertExternalAsync(
            It.IsAny<string>(), "EmailMessage", "email-connector",
            It.IsAny<string?>(), "com.agentx.email", nameof(EmailCategory.ActionRequired),
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task SyncAsync_MultiProvider_AggregatesResults()
    {
        var gmailMsg = CreateMessage("g-1", "Gmail Thread", "INBOX", "google");
        var outlookMsg = CreateMessage("o-1", "Outlook Thread", "AAMkAGI2AAA=", "microsoft");
        SetupGmailProvider(gmailMsg);
        SetupOutlookProvider(outlookMsg);

        _inboxService
            .Setup(i => i.UpsertExternalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(Created(CreateInboxItem()));

        var settings = DefaultSettings("INBOX", "AAMkAGI2AAA=");

        var result = await _syncService.SyncAsync(
            [_gmailProvider.Object, _outlookProvider.Object], settings);

        result.ItemsFailed.Should().Be(0);
        _inboxService.Verify(i => i.UpsertExternalAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task SyncAsync_NoEnabledFolders_SkipsProvider()
    {
        SetupGmailProvider(CreateMessage());
        var settings = new EmailSyncSettings();
        settings.EnabledFolders.Clear(); // no enabled folders

        var result = await _syncService.SyncAsync([_gmailProvider.Object], settings);

        result.ItemsAdded.Should().Be(0);
        result.ItemsFailed.Should().Be(0);
        _inboxService.Verify(i => i.UpsertExternalAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()),
            Times.Never);
    }

    [Fact]
    public async Task SyncAsync_DeltaTokens_PersistedAcrossSyncs()
    {
        SetupGmailProvider(CreateMessage());
        _inboxService
            .Setup(i => i.UpsertExternalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(Created(CreateInboxItem()));

        var settings = DefaultSettings("INBOX");
        await _syncService.SyncAsync([_gmailProvider.Object], settings);

        var deltaPath = Path.Combine(_tempDir, "email-delta-tokens.json");
        File.Exists(deltaPath).Should().BeTrue();

        var content = await File.ReadAllTextAsync(deltaPath);
        content.Should().Contain("google:INBOX");
        content.Should().Contain("gmail-delta-1");
    }

    [Fact]
    public async Task SyncAsync_ProviderError_ContinuesToNextProvider()
    {
        _gmailProvider.SetupGet(p => p.ProviderId).Returns("google");
        _gmailProvider
            .Setup(p => p.ListFoldersAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("API error"));

        SetupOutlookProvider(CreateMessage("o-1", "Outlook Email", "AAMkAGI2AAA=", "microsoft"));

        _inboxService
            .Setup(i => i.UpsertExternalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(Created(CreateInboxItem()));

        var settings = DefaultSettings("INBOX", "AAMkAGI2AAA=");

        var result = await _syncService.SyncAsync(
            [_gmailProvider.Object, _outlookProvider.Object], settings);

        result.ItemsFailed.Should().Be(1); // Gmail provider failure
        _inboxService.Verify(i => i.UpsertExternalAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()),
            Times.Once); // Outlook event
    }

    [Fact]
    public async Task SyncAsync_CancellationRequested_StopsProcessing()
    {
        SetupGmailProvider(CreateMessage());
        _inboxService
            .Setup(i => i.UpsertExternalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(Created(CreateInboxItem()));

        var settings = DefaultSettings("INBOX");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            _syncService.SyncAsync([_gmailProvider.Object], settings, cts.Token));
    }

    [Fact]
    public async Task SyncAsync_EmailProcessingError_ContinuesToNextEmail()
    {
        var msg1 = CreateMessage("msg-1", "First Email");
        var msg2 = CreateMessage("msg-2", "Second Email");
        SetupGmailProvider(msg1, msg2);

        var callCount = 0;
        _inboxService
            .Setup(i => i.UpsertExternalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(() =>
            {
                callCount++;
                if (callCount == 1) throw new InvalidOperationException("DB error");
                return Created(CreateInboxItem(2));
            });

        var settings = DefaultSettings("INBOX");

        var result = await _syncService.SyncAsync([_gmailProvider.Object], settings);

        result.ItemsFailed.Should().Be(1);
        _inboxService.Verify(i => i.UpsertExternalAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()),
            Times.Exactly(2));
    }

    // -- The stored position never passes a mail that was not kept --------------------

    private string DeltaTokenPath => Path.Combine(_tempDir, "email-delta-tokens.json");

    private void InboxAnswers(Func<ExternalTriageResult> answer) =>
        _inboxService
            .Setup(i => i.UpsertExternalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(answer);

    [Fact]
    public async Task A_mail_that_failed_keeps_the_previous_position()
    {
        await File.WriteAllTextAsync(DeltaTokenPath, """{ "google:INBOX": "before" }""");
        SetupGmailProvider(CreateMessage("msg-1"), CreateMessage("msg-2"));
        var calls = 0;
        InboxAnswers(() => ++calls == 1
            ? throw new InvalidOperationException("DB error")
            : Created(CreateInboxItem(2)));

        var result = await _syncService.SyncAsync([_gmailProvider.Object], DefaultSettings("INBOX"));

        result.ItemsFailed.Should().Be(1);
        (await File.ReadAllTextAsync(DeltaTokenPath)).Should().Contain("before",
            "moving on would leave the failed mail unread for good");
    }

    [Fact]
    public async Task A_position_the_provider_dropped_is_forgotten()
    {
        await File.WriteAllTextAsync(DeltaTokenPath, """{ "google:INBOX": "stale" }""");
        SetupGmailProvider();
        _gmailProvider
            .Setup(p => p.GetMessagesAsync("INBOX", It.IsAny<int>(),
                It.IsAny<string?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((IReadOnlyList<EmailMessage>)[], (string?)null));

        await _syncService.SyncAsync([_gmailProvider.Object], DefaultSettings("INBOX"));

        (await File.ReadAllTextAsync(DeltaTokenPath)).Should().NotContain("stale");
    }

    [Fact]
    public async Task A_folder_that_times_out_is_a_failure_and_the_next_folder_is_still_read()
    {
        _gmailProvider.SetupGet(p => p.ProviderId).Returns("google");
        _gmailProvider
            .Setup(p => p.ListFoldersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailFolderInfo>
            {
                new() { Id = "SLOW", Name = "Slow", SourceProvider = "google" },
                new() { Id = "INBOX", Name = "Inbox", SourceProvider = "google" },
            });
        _gmailProvider
            .Setup(p => p.GetMessagesAsync("SLOW", It.IsAny<int>(),
                It.IsAny<string?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("The request timed out."));
        _gmailProvider
            .Setup(p => p.GetMessagesAsync("INBOX", It.IsAny<int>(),
                It.IsAny<string?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((IReadOnlyList<EmailMessage>)[CreateMessage()], (string?)"after"));
        InboxAnswers(() => Created(CreateInboxItem()));

        var result = await _syncService.SyncAsync([_gmailProvider.Object], DefaultSettings("SLOW", "INBOX"));

        result.ItemsFailed.Should().Be(1);
        result.ItemsAdded.Should().Be(1);
    }

    // -- EmailTriageProcessor pipeline tests ------------------------------------

    [Fact]
    public void Processor_ProducesCorrectExternalId_ForGmail()
    {
        var msg = CreateMessage("abc123", "Meeting", "INBOX", "google");
        var (fileName, fileType, sourceType, sourceUrl, sourcePluginId, sourceCategory,
             externalId, contentPreview, contentText) = _processor.ConvertToInboxParameters(msg);

        externalId.Should().Be("google:INBOX:abc123");
        sourcePluginId.Should().Be("com.agentx.email");
        sourceCategory.Should().Be(nameof(EmailCategory.ActionRequired));
        sourceType.Should().Be("email-connector");
        fileType.Should().Be("EmailMessage");
    }

    [Fact]
    public void Processor_ProducesCorrectExternalId_ForOutlook()
    {
        var msg = CreateMessage("xyz789", "Meeting", "folder-A", "microsoft");
        var (_, _, _, _, _, _, externalId, _, _) = _processor.ConvertToInboxParameters(msg);

        externalId.Should().Be("microsoft:folder-A:xyz789");
    }

    [Fact]
    public void Processor_ContentIncludesFromAndTo()
    {
        var msg = CreateMessage();
        var content = _processor.ExtractSearchableContent(msg);

        content.Should().Contain("From: Alice <alice@example.com>");
        content.Should().Contain("To: Bob <bob@example.com>");
        content.Should().Contain("Cc: Charlie <charlie@example.com>");
    }

    [Fact]
    public void Processor_ContentIncludesFlags()
    {
        var msg = CreateMessage(isStarred: true, hasAttachments: true);
        var content = _processor.ExtractSearchableContent(msg);

        content.Should().Contain("Starred");
        content.Should().Contain("HasAttachments");
    }

    // -- EmailPlugin integration tests ------------------------------------------

    [Fact]
    public async Task EmailPlugin_WithInboxService_ActivatesWithoutError()
    {
        var plugin = new EmailPlugin();
        var mockInbox = new Mock<IInboxService>(MockBehavior.Loose);

        var services = new ServiceCollection();
        services.AddSingleton(_oauthService.Object);
        services.AddSingleton(mockInbox.Object);

        var context = new Mock<IPluginContext>();
        context.SetupGet(c => c.Services).Returns(services.BuildServiceProvider());
        context.SetupGet(c => c.PluginDataPath).Returns(_tempDir);
        context.SetupGet(c => c.Logger).Returns(_logger);

        _oauthService.Setup(o => o.GetCredentialAsync("google")).ReturnsAsync((OAuthCredential?)null);
        _oauthService.Setup(o => o.GetCredentialAsync("microsoft")).ReturnsAsync((OAuthCredential?)null);

        await plugin.InitializeAsync(context.Object);
        await plugin.ActivateAsync();

        await plugin.DeactivateAsync();
        plugin.Dispose();
    }

    [Fact]
    public async Task EmailPlugin_WithoutAnInbox_StartsAndSyncsNothing()
    {
        var plugin = new EmailPlugin();
        var services = new ServiceCollection();
        services.AddSingleton(_oauthService.Object);
        // No IInboxService

        var context = new Mock<IPluginContext>();
        context.SetupGet(c => c.Services).Returns(services.BuildServiceProvider());
        context.SetupGet(c => c.PluginDataPath).Returns(_tempDir);
        context.SetupGet(c => c.Logger).Returns(_logger);

        _oauthService.Setup(o => o.GetCredentialAsync("google")).ReturnsAsync((OAuthCredential?)null);
        _oauthService.Setup(o => o.GetCredentialAsync("microsoft")).ReturnsAsync((OAuthCredential?)null);

        await plugin.InitializeAsync(context.Object);
        await plugin.ActivateAsync();
        (await plugin.TriggerSyncAsync()).ItemsFailed.Should().Be(0);

        await plugin.DeactivateAsync();
        plugin.Dispose();
    }

    // -- Settings reach the providers; lifecycle runs no sync -----------------------

    [Fact]
    public async Task SyncAsync_PassesSyncDaysBackToTheProvider()
    {
        DateTime? capturedAfter = null;
        _gmailProvider.SetupGet(p => p.ProviderId).Returns("google");
        _gmailProvider
            .Setup(p => p.ListFoldersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailFolderInfo> { new() { Id = "INBOX", Name = "Inbox" } });
        _gmailProvider
            .Setup(p => p.GetMessagesAsync("INBOX", It.IsAny<int>(), It.IsAny<string?>(),
                It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Callback<string, int, string?, DateTime?, CancellationToken>((_, _, _, after, _) => capturedAfter = after)
            .ReturnsAsync((new List<EmailMessage>() as IReadOnlyList<EmailMessage>, (string?)"h1"));

        var settings = DefaultSettings("INBOX");
        settings.SyncDaysBack = 7;

        await _syncService.SyncAsync([_gmailProvider.Object], settings);

        capturedAfter.Should().NotBeNull();
        capturedAfter!.Value.Should().BeCloseTo(DateTime.UtcNow.AddDays(-7), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task SyncAsync_DefaultSettings_SyncTheOutlookInbox()
    {
        // The default selection is {"INBOX": true}; Outlook used to report only opaque ids,
        // so every Outlook folder was skipped and sync reported 0/0/0 as a success.
        _outlookProvider.SetupGet(p => p.ProviderId).Returns("microsoft");
        _outlookProvider
            .Setup(p => p.ListFoldersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailFolderInfo>
            {
                new() { Id = IEmailProvider.InboxFolderId, Name = "Inbox", SourceProvider = "microsoft" },
                new() { Id = "AAMkArchive=", Name = "Archive", SourceProvider = "microsoft" },
            });
        _outlookProvider
            .Setup(p => p.GetMessagesAsync(IEmailProvider.InboxFolderId, It.IsAny<int>(), It.IsAny<string?>(),
                It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<EmailMessage> { CreateMessage("o-1", folderId: "INBOX", sourceProvider: "microsoft") }
                as IReadOnlyList<EmailMessage>, (string?)"delta"));
        _inboxService
            .Setup(i => i.UpsertExternalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ReturnsAsync(Created(CreateInboxItem()));

        var result = await _syncService.SyncAsync([_outlookProvider.Object], new EmailSyncSettings());

        result.ItemsAdded.Should().Be(1);
    }

    private async Task<(EmailPlugin Plugin, Mock<IOAuthService> OAuth, ServiceProvider Services)> CreatePluginWithGmailAsync()
    {
        var oauth = new Mock<IOAuthService>(MockBehavior.Loose);
        oauth.Setup(o => o.GetCredentialAsync("google"))
            .ReturnsAsync(new OAuthCredential { ProviderId = "google", AccessToken = "a", RefreshToken = "r" });
        oauth.Setup(o => o.GetCredentialAsync("microsoft")).ReturnsAsync((OAuthCredential?)null);

        var collection = new ServiceCollection();
        collection.AddSingleton(oauth.Object);
        collection.AddSingleton(new Mock<IInboxService>(MockBehavior.Loose).Object);
        var services = collection.BuildServiceProvider();

        var context = new Mock<IPluginContext>();
        context.SetupGet(c => c.Services).Returns(services);
        context.SetupGet(c => c.PluginDataPath).Returns(_tempDir);
        context.SetupGet(c => c.Logger).Returns(_logger);

        var plugin = new EmailPlugin();
        await plugin.InitializeAsync(context.Object);
        return (plugin, oauth, services);
    }

    [Fact]
    public async Task EmailPlugin_Deactivate_DoesNotRunASync()
    {
        // Deactivation runs on disable, on every connector settings save and at shutdown; its
        // "flush" used to run a full mail sync each time.
        var (plugin, oauth, services) = await CreatePluginWithGmailAsync();
        using var serviceScope = services;
        await plugin.ActivateAsync();
        plugin.Providers.Should().ContainSingle();

        await plugin.DeactivateAsync();

        oauth.Verify(o => o.GetAccessTokenAsync(It.IsAny<string>()), Times.Never);
        plugin.Dispose();
    }

    [Fact]
    public async Task EmailPlugin_Deactivate_WaitsABoundedTimeForARunningSync()
    {
        var (plugin, oauth, services) = await CreatePluginWithGmailAsync();
        using var serviceScope = services;
        var tokenRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        oauth.Setup(o => o.GetAccessTokenAsync("google")).Returns(() =>
        {
            tokenRequested.TrySetResult();
            return release.Task;
        });

        await plugin.ActivateAsync();
        plugin.DeactivationWaitTimeout = TimeSpan.FromMilliseconds(200);

        var sync = plugin.TriggerSyncAsync();
        await tokenRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The sync is stuck in a call that ignores cancellation; deactivation must still return.
        await plugin.DeactivateAsync().WaitAsync(TimeSpan.FromSeconds(10));

        // Once the stuck call fails, the sync ends and reports the failure.
        release.SetException(new InvalidOperationException("token unavailable"));
        var result = await sync.WaitAsync(TimeSpan.FromSeconds(10));
        result.ItemsFailed.Should().Be(1);
        plugin.Dispose();

    }
}

