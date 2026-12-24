using System.Text.Json;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.AI.Routing;
using AgentX.Core.Services.Indexing;
using AgentX.Core.Services.Security;
using AgentX.Core.Services.Settings;
using AgentX.Core.Validation;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class SettingsViewModelTests
{
    private readonly Mock<ISettingsService> _settings = new();
    private readonly Mock<IApiHostLifecycleService> _localApi = new();
    private readonly Mock<IEncryptionStateFile> _encryption = new();
    private readonly Mock<IAppRestart> _restart = new();
    private AppSettings _stored = new() { LocalApiToken = "first-token", OnboardingCompleted = true };

    public SettingsViewModelTests()
    {
        // Stored and read as a file would be: a change shows only after a save
        _settings.Setup(s => s.GetSettingsAsync()).ReturnsAsync(() => Copy(_stored));
        _settings.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>()))
            .Callback((AppSettings settings) => _stored = Copy(settings))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task Save_is_live_only_while_something_differs_from_what_is_saved()
    {
        var sut = CreateSut();
        sut.SaveSettingsCommand.CanExecute(null).Should().BeFalse("nothing was read yet");

        await sut.InitializeAsync();
        sut.SaveSettingsCommand.CanExecute(null).Should().BeFalse("the page shows what is saved");

        var before = sut.MaxTokens;
        sut.MaxTokens = before + 1;
        sut.SaveSettingsCommand.CanExecute(null).Should().BeTrue();

        sut.MaxTokens = before;
        sut.SaveSettingsCommand.CanExecute(null).Should().BeFalse("it was changed back");
    }

    [Fact]
    public async Task The_key_hears_of_a_change_in_the_built_in_model_section()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        var told = 0;
        sut.SaveSettingsCommand.CanExecuteChanged += (_, _) => told++;

        sut.BuiltInModel.IsGpuLayersAutomatic = false;

        told.Should().BeGreaterThan(0);
        sut.SaveSettingsCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Saving_stores_the_page_and_keeps_what_it_does_not_show()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.EnableScreenAwareness = true;
        sut.ChunkSize = 700;

        await sut.SaveSettingsCommand.ExecuteAsync(null);

        _stored.EnableScreenAwareness.Should().BeTrue();
        _stored.ChunkSize.Should().Be(700);
        _stored.OnboardingCompleted.Should().BeTrue();
        _stored.LocalApiToken.Should().Be("first-token");
        sut.SaveOutcome.Should().Be(Outcome.Done("Settings saved"));
        sut.SaveSettingsCommand.CanExecute(null).Should().BeFalse("there is nothing left to save");
    }

    [Fact]
    public async Task A_change_after_saving_ends_what_the_save_said()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.ChunkSize = 700;
        await sut.SaveSettingsCommand.ExecuteAsync(null);

        sut.ChunkSize = 800;

        sut.SaveOutcome.Should().BeNull();
        sut.SaveSettingsCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task A_refused_value_is_named_and_can_be_saved_again()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        _settings.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>()))
            .ThrowsAsync(new SettingsValidationException([new ValidationError(nameof(AppSettings.ChunkOverlap), "internal words")]));
        sut.ChunkOverlap = 5000;

        await sut.SaveSettingsCommand.ExecuteAsync(null);

        sut.SaveOutcome!.IsFailure.Should().BeTrue();
        sut.SaveOutcome.Text.Should().Be(ReswLocalization.For().GetString("Settings_OverlapTooLarge"));
        sut.SaveSettingsCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task A_new_token_is_stored_at_once_and_nothing_else_with_it()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.LocalApiEnabled = false;

        await sut.RegenerateApiTokenCommand.ExecuteAsync(null);

        _stored.LocalApiToken.Should().NotBe("first-token").And.Be(sut.LocalApiToken);
        _stored.LocalApiEnabled.Should().BeTrue("the switch waits for Save, like the rest of the page");
        sut.SaveSettingsCommand.CanExecute(null).Should().BeTrue();
        _localApi.Verify(api => api.ApplySettingsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task An_unencrypted_database_is_said_by_the_switch_alone()
    {
        var sut = CreateSut();

        await sut.LoadEncryptionStatusAsync();

        sut.EncryptionEnabled.Should().BeFalse();
        sut.EncryptionStatus.Should().BeEmpty();
    }

    [Fact]
    public async Task A_new_api_token_that_could_not_be_saved_is_not_shown()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        _settings.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>())).ThrowsAsync(new IOException("read-only"));

        await sut.RegenerateApiTokenCommand.ExecuteAsync(null);

        sut.LocalApiToken.Should().Be("first-token", "it is still the one that opens the API");
        sut.SaveOutcome.Should().Be(Outcome.Failed(ReswLocalization.Values("en-US")["Settings_SaveFailed"]));
    }

    [Theory]
    [InlineData("en-US", "Cost Optimized", "Quality Optimized", "Balanced")]
    [InlineData("de", "Kostenoptimiert", "Qualit\u00e4tsoptimiert", "Ausgewogen")]
    public void The_routing_profiles_are_named_in_the_users_language(string locale, string cost, string quality, string balanced)
    {
        CreateSut(locale).RoutingProfileOptions.Should().Equal(cost, quality, balanced);
    }

    // -- Restart --------------------------------------------------------------

    [Fact]
    public async Task A_saved_language_offers_the_restart_it_needs()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        sut.IsRestartNeeded.Should().BeFalse("the app runs in the saved language");

        sut.LanguageIndex = 2;
        await sut.RestartCommand.ExecuteAsync(null);

        _stored.LanguageOverride.Should().NotBeNullOrEmpty();
        sut.IsRestartNeeded.Should().BeTrue();
        _restart.Verify(restart => restart.RestartAsync(), Times.Once);
    }

    [Fact]
    public async Task A_language_that_was_not_saved_needs_no_restart()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        _settings.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>())).ThrowsAsync(new IOException("read-only"));

        sut.LanguageIndex = 2;

        sut.SaveOutcome.Should().NotBeNull();
        sut.IsRestartNeeded.Should().BeFalse();
    }

    [Fact]
    public async Task A_restart_waits_until_the_changes_are_saved()
    {
        var sut = CreateSut();
        await sut.InitializeAsync();
        var asked = 0;
        sut.RestartCommand.CanExecuteChanged += (_, _) => asked++;

        sut.MaxTokens++;
        sut.RestartCommand.CanExecute(null).Should().BeFalse("the restart would drop the change");
        asked.Should().BePositive();

        sut.MaxTokens--;
        sut.RestartCommand.CanExecute(null).Should().BeTrue();
    }

    private SettingsViewModel CreateSut(string locale = "en-US") => new(
        _settings.Object,
        Mock.Of<IAiService>(),
        Mock.Of<ICostTracker>(),
        Mock.Of<IThemeService>(),
        _encryption.Object,
        _localApi.Object,
        Mock.Of<IFileWatcherService>(),
        ReswLocalization.For(locale, _settings.Object),
        Mock.Of<IModelRouterService>(),
        Mock.Of<IDatabaseEncryptionManager>(),
        _restart.Object);

    private static AppSettings Copy(AppSettings settings) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
}
