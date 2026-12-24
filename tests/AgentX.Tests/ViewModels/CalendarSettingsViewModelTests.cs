using System.Collections.Concurrent;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.OAuth;
using AgentX.Core.Services.Plugins.Calendar;
using AgentX.Core.Services.Plugins.Calendar.Models;
using AgentX.Core.Services.Settings;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Serilog.Core;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class CalendarSettingsViewModelTests
{
    /// <summary>Localization that returns each key, so a test can tell which string was shown.</summary>
    private static ILocalizationService Keys()
    {
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => key);
        localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>())).Returns((string key, object[] _) => key);
        return localization.Object;
    }

    [Fact]
    public async Task SaveSettingsCommand_UpdatesAppSettingsPluginSettingsAndConnectorLifecycle()
    {
        var appSettings = new AppSettings();
        appSettings.CalendarConnector.ConflictResolution = "LocalWins";
        var settings = new Mock<ISettingsService>();
        var calendar = new Mock<ICalendarService>();
        var lifecycle = new Mock<IBuiltinConnectorLifecycleService>();

        settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(appSettings);
        calendar.Setup(c => c.GetSyncSettingsAsync()).ReturnsAsync(new CalendarSyncSettings
        {
            EnabledCalendars = { ["primary"] = true },
            ConflictResolution = "Merge",
        });

        var vm = new CalendarSettingsViewModel(
            settings.Object,
            Mock.Of<IOAuthService>(),
            calendar.Object,
            lifecycle.Object,
            Logger.None, Keys())
        {
            IsSyncEnabled = true,
            SyncIntervalMinutes = 30,
            DaysPastToSync = 14,
            DaysFutureToSync = 45,
            IncludeAttendeeDetails = false,
            IncludeDescriptions = false,
        };

        await vm.SaveSettingsCommand.ExecuteAsync(null);

        appSettings.CalendarConnector.EnableCalendarSync.Should().BeTrue();
        appSettings.CalendarConnector.SyncIntervalMinutes.Should().Be(30);
        appSettings.CalendarConnector.DaysPastToSync.Should().Be(14);
        appSettings.CalendarConnector.DaysFutureToSync.Should().Be(45);
        appSettings.CalendarConnector.IncludeAttendeeDetails.Should().BeFalse();
        appSettings.CalendarConnector.IncludeDescriptions.Should().BeFalse();

        // Nothing reads the conflict resolution, so the page neither offers nor rewrites it.
        appSettings.CalendarConnector.ConflictResolution.Should().Be("LocalWins");

        settings.Verify(s => s.SaveSettingsAsync(appSettings), Times.Once);
        calendar.Verify(c => c.UpdateSyncSettingsAsync(It.Is<CalendarSyncSettings>(sync =>
            sync.EnabledCalendars["primary"] &&
            sync.SyncIntervalMinutes == 30 &&
            sync.DaysPastToSync == 14 &&
            sync.DaysFutureToSync == 45 &&
            sync.ConflictResolution == "Merge" &&
            !sync.IncludeAttendeeDetails &&
            !sync.IncludeDescriptions)), Times.Once);
        lifecycle.Verify(l => l.RefreshAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SyncNowCommand_SavesSettingsAndRunsCalendarSync()
    {
        var settings = new Mock<ISettingsService>();
        var calendar = new Mock<ICalendarService>();
        var lifecycle = new Mock<IBuiltinConnectorLifecycleService>();

        settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(new AppSettings());
        calendar.Setup(c => c.GetSyncSettingsAsync()).ReturnsAsync(new CalendarSyncSettings());
        calendar.Setup(c => c.ListAvailableCalendarsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CalendarInfo> { new() { Id = "primary", Name = "Primary" } });
        calendar.Setup(c => c.SyncEventsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncResult
            {
                ItemsAdded = 2,
                ItemsUpdated = 1,
                ItemsSkipped = 3,
                ItemsFailed = 0,
                StartedAt = DateTime.UtcNow.AddSeconds(-1),
                CompletedAt = DateTime.UtcNow,
            });

        var vm = new CalendarSettingsViewModel(
            settings.Object,
            Mock.Of<IOAuthService>(),
            calendar.Object,
            lifecycle.Object,
            Logger.None, ReswLocalization.For())
        {
            IsSyncEnabled = true,
        };

        await vm.SyncNowCommand.ExecuteAsync(null);

        calendar.Verify(c => c.UpdateSyncSettingsAsync(It.Is<CalendarSyncSettings>(sync =>
            sync.EnabledCalendars["primary"])), Times.Once);
        calendar.Verify(c => c.SyncEventsAsync(It.IsAny<CancellationToken>()), Times.Once);
        vm.LastSyncTime.Should().NotBe(ReswLocalization.For().GetString("Connector_NotSyncedYet"));
        vm.SyncStatusText.Should().Contain("Added: 2.");
        vm.SyncStatusText.Should().Contain("Updated: 1.");
    }

    [Fact]
    public async Task Save_is_live_only_while_something_differs_from_what_is_saved()
    {
        var stored = new AppSettings();
        stored.CalendarConnector.DaysPastToSync = 14;
        var vm = CreateOver(stored, out _);
        vm.SaveSettingsCommand.CanExecute(null).Should().BeFalse("nothing was read yet");

        await vm.InitializeAsync();
        vm.SaveSettingsCommand.CanExecute(null).Should().BeFalse();

        vm.DaysPastToSync = 15;
        vm.SaveSettingsCommand.CanExecute(null).Should().BeTrue();

        await vm.SaveSettingsCommand.ExecuteAsync(null);
        vm.SaveOutcome.Should().Be(Outcome.Done("Settings saved"));
        vm.SaveSettingsCommand.CanExecute(null).Should().BeFalse();

        vm.IncludeDescriptions = !vm.IncludeDescriptions;
        vm.SaveOutcome.Should().BeNull("there is something to save again");
        vm.SaveSettingsCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task A_save_that_fails_says_so_without_the_programs_reason_and_can_be_tried_again()
    {
        var vm = CreateOver(new AppSettings(), out var settings);
        await vm.InitializeAsync();
        settings.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>())).ThrowsAsync(new IOException("disk 0x80070070"));
        vm.DaysPastToSync = 3;

        await vm.SaveSettingsCommand.ExecuteAsync(null);

        vm.SaveOutcome.Should().Be(Outcome.Failed(ReswLocalization.For().GetString("Connector_SaveFailed")));
        vm.SaveSettingsCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task A_sync_by_hand_does_not_switch_the_schedule_on()
    {
        var stored = new AppSettings();
        var vm = CreateOver(stored, out _);
        await vm.InitializeAsync();

        await vm.SyncNowCommand.ExecuteAsync(null);

        vm.IsSyncEnabled.Should().BeFalse();
        stored.CalendarConnector.EnableCalendarSync.Should().BeFalse();
    }

    [Fact]
    public async Task A_sign_in_that_never_arrives_is_not_reported_as_a_fault()
    {
        var oauth = new Mock<IOAuthService>();
        oauth.Setup(o => o.AuthorizeAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var vm = CreateOver(new AppSettings(), out _, oauth.Object);

        await vm.ConnectGoogleCommand.ExecuteAsync(null);

        vm.AccountOutcome.Should().Be(Outcome.Stopped(ReswLocalization.For().GetString("Connector_NoSignIn")));
    }

    private static CalendarSettingsViewModel CreateOver(
        AppSettings stored, out Mock<ISettingsService> settings, IOAuthService? oauth = null)
    {
        settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(stored);
        var calendar = new Mock<ICalendarService>();
        calendar.Setup(c => c.GetSyncSettingsAsync()).ReturnsAsync(() => new CalendarSyncSettings
        {
            EnabledCalendars = { ["primary"] = true },
        });
        calendar.Setup(c => c.SyncEventsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncResult { CompletedAt = DateTime.UtcNow });
        return new CalendarSettingsViewModel(
            settings.Object, oauth ?? Mock.Of<IOAuthService>(), calendar.Object,
            Mock.Of<IBuiltinConnectorLifecycleService>(), Logger.None, ReswLocalization.For());
    }

    [Fact]
    public async Task A_scheduled_sync_is_shown_when_the_page_opens()
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(new AppSettings());
        var service = new Mock<ICalendarService>();
        service.Setup(s => s.LastSyncResult).Returns(new SyncResult { ItemsAdded = 7, CompletedAt = DateTime.UtcNow });
        var vm = new CalendarSettingsViewModel(
            settings.Object, Mock.Of<IOAuthService>(), service.Object,
            Mock.Of<IBuiltinConnectorLifecycleService>(), Logger.None, ReswLocalization.For());

        await vm.InitializeAsync();

        vm.LastSyncTime.Should().NotBe(ReswLocalization.For().GetString("Connector_NotSyncedYet"));
        vm.SyncStatusText.Should().Contain("Added: 7.");
    }

    [Theory]
    [InlineData("google", "OAuthApp_GoogleNotSetUp")]
    [InlineData("microsoft", "OAuthApp_MicrosoftNotSetUp")]
    public async Task ConnectCommand_WithoutOAuthClientCredentials_PointsToTheCredentialsForm(string provider, string message)
    {
        // A default install registers no OAuth providers; the raw error told the operator to
        // "Call RegisterProvider()", and the guidance after it to edit settings.json and restart.
        var oauth = new Mock<IOAuthService>();
        oauth
            .Setup(o => o.AuthorizeAsync(provider, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OAuthProviderNotConfiguredException(
                provider, "No OAuth provider configuration registered. Call RegisterProvider() first."));
        var vm = new CalendarSettingsViewModel(
            Mock.Of<ISettingsService>(),
            oauth.Object,
            Mock.Of<ICalendarService>(),
            Mock.Of<IBuiltinConnectorLifecycleService>(),
            Logger.None, Keys());

        await (provider == "google" ? vm.ConnectGoogleCommand : vm.ConnectMicrosoftCommand).ExecuteAsync(null);

        vm.AccountOutcome.Should().Be(Outcome.Failed(message));
    }

    // -- UI-thread affinity and connection status -------------------------------

    private static Task<T> Later<T>(T value) => Task.Delay(5).ContinueWith(_ => value, TaskScheduler.Default);

    [Fact]
    public async Task Commands_WriteBoundPropertiesOnlyOnTheUiThread()
    {
        // Every service call completes on the thread pool. A command body that awaited with
        // ConfigureAwait(false) would go on writing bound properties from there, which WinUI's
        // x:Bind rejects (the page is left with a spinner that never stops).
        var settings = new Mock<ISettingsService>();
        var oauth = new Mock<IOAuthService>();
        var calendar = new Mock<ICalendarService>();

        settings.Setup(s => s.GetSettingsAsync()).Returns(() => Later(new AppSettings()));
        oauth.Setup(o => o.GetCredentialAsync(It.IsAny<string>()))
            .Returns(() => Later<OAuthCredential?>(new OAuthCredential { AccessToken = "a", RefreshToken = "r" }));
        calendar.Setup(c => c.GetSyncSettingsAsync())
            .Returns(() => Later(new CalendarSyncSettings { EnabledCalendars = { ["primary"] = true } }));
        calendar.Setup(c => c.SyncEventsAsync(It.IsAny<CancellationToken>()))
            .Returns(() => Later(new SyncResult { ItemsAdded = 1, CompletedAt = DateTime.UtcNow }));

        var vm = new CalendarSettingsViewModel(
            settings.Object, oauth.Object, calendar.Object,
            Mock.Of<IBuiltinConnectorLifecycleService>(), Logger.None, ReswLocalization.For());

        using var ui = new SingleThreadSynchronizationContext();
        var offThreadWrites = new ConcurrentQueue<string>();
        vm.PropertyChanged += (_, e) =>
        {
            if (Environment.CurrentManagedThreadId != ui.ThreadId)
                offThreadWrites.Enqueue(e.PropertyName ?? "?");
        };

        await ui.RunAsync(() => vm.InitializeAsync());
        await ui.RunAsync(() => vm.SyncNowCommand.ExecuteAsync(null));

        offThreadWrites.Should().BeEmpty();
        vm.IsGoogleConnected.Should().BeTrue();
        vm.SyncStatusText.Should().Contain("Added: 1.");
        vm.IsSyncing.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, null, "idle", "Credentials missing")]
    [InlineData(true, null, "idle", "Not connected")]
    [InlineData(true, "", "warning", "Reconnect required")]
    [InlineData(true, "refresh", "connected", "Connected")]
    public async Task An_account_says_what_it_waits_for(bool isSetUp, string? refreshToken, string status, string text)
    {
        var oauth = new Mock<IOAuthService>();
        oauth.Setup(o => o.GetCredentialAsync("google")).ReturnsAsync(refreshToken is null
            ? null
            : new OAuthCredential { AccessToken = "a", RefreshToken = refreshToken });
        var vm = CreateOver(isSetUp ? WithGoogleApp() : new AppSettings(), out _, oauth.Object);

        await vm.InitializeAsync();

        (vm.GoogleStatus, vm.GoogleStatusText).Should().Be((status, text));
        vm.ConnectGoogleCommand.CanExecute(null).Should().Be(isSetUp);
        vm.SyncNowCommand.CanExecute(null).Should().Be(status == "connected", "there is nothing to read without an account");
    }

    [Fact]
    public async Task A_sign_in_that_cannot_be_read_asks_for_a_reconnect_and_leaves_the_page_usable()
    {
        var oauth = new Mock<IOAuthService>();
        oauth.Setup(o => o.GetCredentialAsync("google")).ThrowsAsync(new InvalidOperationException("cannot decrypt"));
        var vm = CreateOver(WithGoogleApp(), out _, oauth.Object);

        await vm.InitializeAsync();

        vm.GoogleStatus.Should().Be("warning");
        vm.ConnectGoogleCommand.CanExecute(null).Should().BeTrue();
        vm.SyncOutcome.Should().BeNull("the settings themselves were loaded");
    }

    [Fact]
    public async Task Connect_comes_alive_as_soon_as_the_credentials_are_saved()
    {
        var vm = CreateOver(new AppSettings(), out _);
        await vm.InitializeAsync();
        vm.ConnectMicrosoftCommand.CanExecute(null).Should().BeFalse();

        vm.Credentials.MicrosoftClientId = "11111111-2222-3333-4444-555555555555";
        await vm.Credentials.SaveCommand.ExecuteAsync(null);

        vm.ConnectMicrosoftCommand.CanExecute(null).Should().BeTrue();
        vm.MicrosoftStatusText.Should().Be("Not connected");
        vm.GoogleStatusText.Should().Be("Credentials missing");
    }

    [Fact]
    public async Task Waiting_for_the_browser_can_be_stopped()
    {
        var oauth = new Mock<IOAuthService>();
        oauth.Setup(o => o.AuthorizeAsync("google", It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, string? _, string? _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new OAuthCredential();
            });
        var vm = CreateOver(WithGoogleApp(), out _, oauth.Object);
        await vm.InitializeAsync();

        var connecting = vm.ConnectGoogleCommand.ExecuteAsync(null);
        vm.GoogleStatusText.Should().Be("Waiting for the sign-in in your browser");
        vm.ConnectGoogleCancelCommand.Execute(null);
        await connecting;

        vm.GoogleStatusText.Should().Be("Not connected");
        vm.AccountOutcome.Should().BeNull("the user stopped it and knows");
        vm.IsLoading.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disconnecting_asks_first(bool confirmed)
    {
        OAuthCredential? stored = new() { AccessToken = "a", RefreshToken = "r" };
        var oauth = new Mock<IOAuthService>();
        oauth.Setup(o => o.GetCredentialAsync("google")).ReturnsAsync(() => stored);
        oauth.Setup(o => o.RevokeAsync("google")).Callback(() => stored = null).Returns(Task.CompletedTask);
        var vm = CreateOver(WithGoogleApp(), out _, oauth.Object);
        ConfirmationRequest? asked = null;
        vm.ConfirmDestructiveActionAsync = request =>
        {
            asked = request;
            return Task.FromResult(confirmed);
        };
        await vm.InitializeAsync();

        await vm.DisconnectGoogleCommand.ExecuteAsync(null);

        asked!.Title.Should().Be("Disconnect Google Calendar?");
        vm.IsGoogleConnected.Should().Be(!confirmed);
        vm.HasAccount.Should().Be(!confirmed);
    }

    [Fact]
    public async Task A_choice_that_is_not_saved_yet_is_still_there_when_the_page_is_opened_again()
    {
        var vm = CreateOver(new AppSettings(), out _);
        await vm.InitializeAsync();
        vm.DaysPastToSync = 7;

        await vm.InitializeAsync();

        vm.DaysPastToSync.Should().Be(7);
        vm.SaveSettingsCommand.CanExecute(null).Should().BeTrue();
    }

    private static AppSettings WithGoogleApp()
    {
        var settings = new AppSettings();
        settings.OAuth.Google.ClientId = "123.apps.googleusercontent.com";
        settings.OAuth.Google.ClientSecret = "secret";
        return settings;
    }

    [Fact]
    public void ConflictResolution_IsNoLongerOffered_BecauseCalendarSyncOnlyImports()
    {
        // The page offered Remote wins, Local wins and Merge and saved the choice, but calendar
        // sync is a read-only import that never reads it. The control and its view model state
        // are gone; the stored settings keep the property so existing files still load.
        typeof(CalendarSettingsViewModel).GetProperties()
            .Select(property => property.Name)
            .Should().NotContain(name => name.StartsWith("ConflictResolution", StringComparison.Ordinal));

        var page = File.ReadAllText(Path.Combine(ResolveSourceRoot(), "AgentX.App", "Views", "CalendarSettingsPage.xaml"));
        page.Should().NotContain("ConflictResolution").And.NotContain("CalSet_Conflict");
    }

    [Fact]
    public async Task ConnectMicrosoftCommand_AsksForOfflineAccess()
    {
        var oauth = new Mock<IOAuthService>();
        var vm = new CalendarSettingsViewModel(
            Mock.Of<ISettingsService>(), oauth.Object, Mock.Of<ICalendarService>(),
            Mock.Of<IBuiltinConnectorLifecycleService>(), Logger.None, Keys());

        await vm.ConnectMicrosoftCommand.ExecuteAsync(null);

        oauth.Verify(o => o.AuthorizeAsync(
            "microsoft",
            It.Is<string?>(scopes => scopes != null && scopes.Split(' ', StringSplitOptions.None).Contains("offline_access")),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    private static string ResolveSourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src");
            if (Directory.Exists(Path.Combine(candidate, "AgentX.App")) &&
                Directory.Exists(Path.Combine(candidate, "AgentX.Core")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the Agent-X source root from the test output directory.");
    }
}
