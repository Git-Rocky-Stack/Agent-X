using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Services.Settings;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

/// <summary>
/// First-run setup: what each step reads, what the summary promises, and that finishing saves exactly
/// that. Walking through it again must not cost the user a setting they did not touch.
/// </summary>
public sealed class OnboardingViewModelTests : IDisposable
{
    private readonly AppSettings _settings = new();
    private readonly Mock<ISettingsService> _settingsService = new();
    private readonly Mock<IHardwareDetector> _hardware = new();
    private readonly Mock<IBuiltInModelBootstrap> _bootstrap = new();
    private readonly Mock<IOnboardingService> _onboarding = new();
    private readonly Mock<IAiService> _ai = new();
    private readonly Mock<IAiProvider> _ollama = new();
    private readonly List<Uri> _asked = [];
    private readonly string _modelFile = Path.GetTempFileName();

    public OnboardingViewModelTests()
    {
        File.WriteAllBytes(_modelFile, new byte[2048]);
        _settingsService.Setup(s => s.GetSettingsAsync()).ReturnsAsync(_settings);
        _hardware.Setup(h => h.DetectAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HardwareCapability { GpuName = "Intel Graphics", AvailableRamBytes = 12_000_000_000 });
        _bootstrap.Setup(b => b.ModelDisplayName).Returns("Test Model");
        _bootstrap.Setup(b => b.ModelPath).Returns(_modelFile);
        _bootstrap.Setup(b => b.ExpectedSizeBytes).Returns(3L * 1024 * 1024 * 1024);
    }

    public void Dispose() => File.Delete(_modelFile);

    [Fact]
    public async Task It_starts_from_the_saved_settings()
    {
        _settings.OllamaEndpoint = "http://server:11434";
        _settings.OpenAiApiKey = "openai-key";
        _settings.AnthropicApiKey = "anthropic-key";

        var viewModel = await StartedAsync();

        viewModel.OllamaEndpoint.Should().Be("http://server:11434");
        viewModel.OpenAiApiKey.Should().Be("openai-key");
        viewModel.AnthropicApiKey.Should().Be("anthropic-key");
        viewModel.StepCountText.Should().Be("1 of 5");
        viewModel.ForwardText.Should().Be("Next");
    }

    [Fact]
    public async Task Walking_through_without_a_change_keeps_every_setting()
    {
        _settings.OllamaEndpoint = "http://server:11434";
        _settings.DefaultModel = "qwen2.5:7b";
        _settings.EmbeddingModel = "bge-m3";
        _settings.OpenAiApiKey = "openai-key";
        _settings.ActiveProviderId = "openai";
        _bootstrap.Setup(b => b.IsInstalled()).Returns(true);
        var viewModel = await StartedAsync();

        await GoToSummaryAsync(viewModel);
        await viewModel.FinishCommand.ExecuteAsync(null);

        _settings.OllamaEndpoint.Should().Be("http://server:11434");
        _settings.DefaultModel.Should().Be("qwen2.5:7b");
        _settings.EmbeddingModel.Should().Be("bge-m3");
        _settings.OpenAiApiKey.Should().Be("openai-key");
        _settings.ActiveProviderId.Should().Be("openai", "it can answer, so an installed built-in model does not displace it");
    }

    [Fact]
    public async Task An_edited_key_survives_going_back_and_forth()
    {
        _settings.OpenAiApiKey = "old-key";
        var viewModel = await StartedAsync();
        await NextAsync(viewModel, 3);
        viewModel.OpenAiApiKey = "new-key";

        viewModel.PreviousStepCommand.Execute(null);
        viewModel.PreviousStepCommand.Execute(null);
        await NextAsync(viewModel, 2);

        viewModel.OpenAiApiKey.Should().Be("new-key");
    }

    [Fact]
    public async Task The_built_in_model_is_offered_for_download_only_while_it_is_missing()
    {
        var viewModel = await StartedAsync();

        await NextAsync(viewModel);

        viewModel.LocalModelStatusText.Should().Be("Not installed");
        viewModel.LocalModelSize.Should().Be("3.00 GB", "what the download will take");
        viewModel.CanDownloadLocalModel.Should().BeTrue();
        viewModel.RunsOn.Should().Be("Processor");

        _bootstrap.Setup(b => b.IsInstalled()).Returns(true);
        await viewModel.DownloadLocalModelCommand.ExecuteAsync(null);

        viewModel.LocalModelStatusText.Should().Be("Installed");
        viewModel.LocalModelSize.Should().Be("2.0 KB", "what the file takes");
        viewModel.CanDownloadLocalModel.Should().BeFalse();
        _settings.ActiveProviderId.Should().Be("local");
        _ai.Verify(a => a.InitializeAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_failed_download_says_what_to_check_and_offers_it_again()
    {
        _bootstrap.Setup(b => b.EnsureInstalledAsync(It.IsAny<IProgress<ModelDownloadProgress>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("(SSL) 0x80072f7d"));
        var viewModel = await StartedAsync();
        await NextAsync(viewModel);

        await viewModel.DownloadLocalModelCommand.ExecuteAsync(null);

        viewModel.LocalModelStatus.Should().Be("failed");
        viewModel.LocalModelStatusText.Should().Contain("Check the internet connection").And.NotContain("0x80072f7d");
        viewModel.CanDownloadLocalModel.Should().BeTrue();
        _settingsService.Verify(s => s.SaveSettingsAsync(It.IsAny<AppSettings>()), Times.Never);
    }

    [Fact]
    public async Task A_cancelled_download_is_no_fault()
    {
        _bootstrap.Setup(b => b.EnsureInstalledAsync(It.IsAny<IProgress<ModelDownloadProgress>>(), It.IsAny<CancellationToken>()))
            .Returns((IProgress<ModelDownloadProgress> _, CancellationToken ct) => Task.Delay(Timeout.Infinite, ct));
        var viewModel = await StartedAsync();
        await NextAsync(viewModel);

        var download = viewModel.DownloadLocalModelCommand.ExecuteAsync(null);
        viewModel.IsDownloadingLocalModel.Should().BeTrue();
        viewModel.DownloadLocalModelCancelCommand.Execute(null);
        await download;

        viewModel.IsDownloadingLocalModel.Should().BeFalse();
        viewModel.LocalModelStatusText.Should().Be("Not installed");
        viewModel.CanDownloadLocalModel.Should().BeTrue();
    }

    [Fact]
    public async Task A_download_that_ends_on_the_summary_updates_it()
    {
        var installed = new TaskCompletionSource();
        _bootstrap.Setup(b => b.EnsureInstalledAsync(It.IsAny<IProgress<ModelDownloadProgress>>(), It.IsAny<CancellationToken>()))
            .Returns(installed.Task);
        var viewModel = await StartedAsync();
        await NextAsync(viewModel);
        var download = viewModel.DownloadLocalModelCommand.ExecuteAsync(null);
        await NextAsync(viewModel, 3);

        viewModel.SummaryLocalModel.Should().Be("Downloading");
        viewModel.NoModelText.Should().Contain("still downloading");

        _bootstrap.Setup(b => b.IsInstalled()).Returns(true);
        installed.SetResult();
        await download;

        viewModel.SummaryLocalModel.Should().Be("Installed");
        viewModel.SummaryProvider.Should().Be("Built-in model");
        viewModel.NoModelText.Should().BeEmpty();
    }

    [Fact]
    public async Task Ollama_is_looked_for_at_the_saved_address_and_its_models_are_offered()
    {
        _settings.OllamaEndpoint = "http://server:11434";
        _settings.DefaultModel = "qwen2.5";
        OllamaHas("llama3.2:latest", "qwen2.5:latest", "all-minilm:latest");
        var viewModel = await StartedAsync();

        await NextAsync(viewModel, 2);

        _asked.Should().Equal(new Uri("http://server:11434"));
        viewModel.ConnectionStatus.Should().Be("connected");
        viewModel.AvailableModels.Select(m => m.ModelId).Should().Equal("llama3.2:latest", "qwen2.5:latest", "all-minilm:latest");
        viewModel.SelectedChatModel.Should().Be("qwen2.5:latest", "the saved model names it without its tag");
        viewModel.SelectedEmbeddingModel.Should().Be("all-minilm:latest");
        viewModel.SuitableModels.Should().Contain("8B");
        _settingsService.Verify(s => s.SaveSettingsAsync(It.IsAny<AppSettings>()), Times.Never, "nothing is saved until the end");
    }

    [Fact]
    public async Task Without_the_saved_models_the_first_that_suit_are_chosen()
    {
        OllamaHas("nomic-embed-text:latest", "gemma2:2b", "mistral:7b");
        var viewModel = await StartedAsync();

        await NextAsync(viewModel, 2);

        viewModel.SelectedChatModel.Should().Be("mistral:7b");
        viewModel.SelectedEmbeddingModel.Should().Be("nomic-embed-text:latest");
    }

    [Fact]
    public async Task An_index_of_the_built_in_model_is_not_moved_to_Ollama()
    {
        // "all-minilm", the setting of a fresh install, means the built-in model once it is there.
        _bootstrap.Setup(b => b.IsInstalled()).Returns(true);
        OllamaHas("llama3.2:latest", "all-minilm:latest");
        var viewModel = await StartedAsync();

        await GoToSummaryAsync(viewModel);
        viewModel.EmbeddingModels.Select(model => model.DisplayName)
            .Should().Equal("Built-in model", "llama3.2:latest", "all-minilm:latest");
        viewModel.SummaryEmbeddingModel.Should().Be("Built-in model");

        await viewModel.FinishCommand.ExecuteAsync(null);
        _settings.EmbeddingModel.Should().Be("all-minilm");
    }

    [Fact]
    public async Task Ollamas_model_can_still_be_picked_for_the_index()
    {
        _bootstrap.Setup(b => b.IsInstalled()).Returns(true);
        OllamaHas("llama3.2:latest", "all-minilm:latest");
        var viewModel = await StartedAsync();
        await NextAsync(viewModel, 2);

        viewModel.SelectedEmbeddingModel = "all-minilm:latest";
        await viewModel.TestConnectionCommand.ExecuteAsync(null);
        await NextAsync(viewModel, 2);
        viewModel.SummaryEmbeddingModel.Should().Be("all-minilm:latest");

        await viewModel.FinishCommand.ExecuteAsync(null);
        _settings.EmbeddingModel.Should().Be("all-minilm:latest");
    }

    [Fact]
    public async Task A_built_in_model_that_arrives_after_Ollama_answered_takes_the_index()
    {
        OllamaHas("llama3.2:latest", "all-minilm:latest");
        var viewModel = await StartedAsync();
        await NextAsync(viewModel, 2);
        viewModel.SelectedEmbeddingModel.Should().Be("all-minilm:latest");

        _bootstrap.Setup(b => b.IsInstalled()).Returns(true);
        await viewModel.DownloadLocalModelCommand.ExecuteAsync(null);
        await NextAsync(viewModel, 2);

        viewModel.SummaryEmbeddingModel.Should().Be("Built-in model");
    }

    [Fact]
    public async Task Finding_no_Ollama_is_reported_only_when_the_user_asks()
    {
        var viewModel = await StartedAsync();
        await NextAsync(viewModel, 2);
        viewModel.ConnectionStatusText.Should().BeEmpty("Ollama is optional");

        await viewModel.TestConnectionCommand.ExecuteAsync(null);

        viewModel.ConnectionStatus.Should().Be("offline");
        viewModel.ConnectionStatusText.Should().StartWith("Ollama did not answer");
    }

    [Fact]
    public async Task An_Ollama_without_models_says_so()
    {
        OllamaHas();
        var viewModel = await StartedAsync();

        await NextAsync(viewModel, 2);

        viewModel.HasNoModels.Should().BeTrue();
        viewModel.HasModels.Should().BeFalse();
    }

    [Fact]
    public async Task Another_address_drops_the_result_of_the_last_one()
    {
        OllamaHas("llama3.2:latest");
        var viewModel = await StartedAsync();
        await NextAsync(viewModel, 2);

        viewModel.OllamaEndpoint = "http://other:11434";

        viewModel.IsOllamaConnected.Should().BeFalse();
        viewModel.ConnectionStatusText.Should().BeEmpty();
        viewModel.HasModels.Should().BeFalse();
    }

    [Fact]
    public async Task An_answer_for_an_address_that_was_changed_meanwhile_is_ignored()
    {
        var answer = new TaskCompletionSource<bool>();
        OllamaHas("llama3.2:latest");
        _ollama.Setup(o => o.CheckConnectionAsync(It.IsAny<CancellationToken>())).Returns(answer.Task);
        var viewModel = await StartedAsync();

        var step = NextAsync(viewModel, 2);
        viewModel.OllamaEndpoint = "http://other:11434";
        answer.SetResult(true);
        await step;

        viewModel.IsOllamaConnected.Should().BeFalse();
        viewModel.HasModels.Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("ftp://localhost")]
    public async Task An_address_that_cannot_be_saved_holds_the_step(string address)
    {
        var viewModel = await StartedAsync();
        await NextAsync(viewModel, 2);
        _asked.Clear();
        viewModel.OllamaEndpoint = address;

        await NextAsync(viewModel);

        viewModel.CurrentStep.Should().Be(2);
        viewModel.ConnectionStatus.Should().Be("failed");
        viewModel.ConnectionStatusText.Should().StartWith("Enter the Ollama address");
        _asked.Should().BeEmpty();
    }

    [Fact]
    public async Task An_Ollama_that_answers_on_the_summary_updates_it()
    {
        var answer = new TaskCompletionSource<bool>();
        OllamaHas("llama3.2:latest");
        _ollama.Setup(o => o.CheckConnectionAsync(It.IsAny<CancellationToken>())).Returns(answer.Task);
        var viewModel = await StartedAsync();
        await NextAsync(viewModel);
        var looking = viewModel.NextStepCommand.ExecuteAsync(null);
        await NextAsync(viewModel, 2);
        viewModel.SummaryOllama.Should().Be("Not connected");

        answer.SetResult(true);
        await looking;

        viewModel.SummaryOllama.Should().Be("http://localhost:11434");
        viewModel.SummaryProvider.Should().Be("Ollama");
    }

    [Fact]
    public async Task With_nothing_that_can_answer_the_summary_says_what_is_missing()
    {
        var viewModel = await StartedAsync();

        await GoToSummaryAsync(viewModel);

        viewModel.SummaryProvider.Should().Be("None");
        viewModel.NoModelText.Should().StartWith("No model is ready");
        viewModel.ForwardText.Should().Be("Finish Setup");
        viewModel.ForwardCommand.Should().BeSameAs(viewModel.FinishCommand);
    }

    [Theory]
    [InlineData(true, true, "key", "", "local")]
    [InlineData(false, true, "key", "", "ollama")]
    [InlineData(false, false, "key", "key", "openai")]
    [InlineData(false, false, " ", "key", "anthropic")]
    [InlineData(false, false, "", "", "local")]
    public async Task Finishing_sets_the_first_provider_that_can_answer(
        bool builtIn, bool ollama, string openAi, string anthropic, string expected)
    {
        _bootstrap.Setup(b => b.IsInstalled()).Returns(builtIn);
        if (ollama) OllamaHas("llama3.2:latest");
        var viewModel = await StartedAsync();
        viewModel.OpenAiApiKey = openAi;
        viewModel.AnthropicApiKey = anthropic;
        await GoToSummaryAsync(viewModel);

        await viewModel.FinishCommand.ExecuteAsync(null);

        _settings.ActiveProviderId.Should().Be(expected);
        _settings.OpenAiApiKey.Should().Be(string.IsNullOrWhiteSpace(openAi) ? null : openAi);
        _settingsService.Verify(s => s.SaveSettingsAsync(_settings), Times.Once);
        _onboarding.Verify(o => o.CompleteOnboardingAsync(), Times.Once);
    }

    [Fact]
    public async Task Choices_that_cannot_be_saved_keep_the_wizard_open()
    {
        _settingsService.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>())).ThrowsAsync(new IOException("disk full"));
        var viewModel = await StartedAsync();
        await GoToSummaryAsync(viewModel);

        await viewModel.FinishCommand.ExecuteAsync(null);

        viewModel.SaveOutcome!.Text.Should().Contain("free space").And.NotContain("disk full");
        _onboarding.Verify(o => o.CompleteOnboardingAsync(), Times.Never);
    }

    [Fact]
    public async Task A_provider_that_cannot_be_loaded_does_not_hold_the_user_in_setup()
    {
        _ai.Setup(a => a.InitializeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException());
        var viewModel = await StartedAsync();
        await GoToSummaryAsync(viewModel);

        await viewModel.FinishCommand.ExecuteAsync(null);

        _onboarding.Verify(o => o.CompleteOnboardingAsync(), Times.Once);
    }

    private void OllamaHas(params string[] models)
    {
        _ollama.Setup(o => o.CheckConnectionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _ollama.Setup(o => o.ListModelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(models.Select(name => new AiModel { Id = name, Name = name }).ToList());
    }

    private async Task<OnboardingViewModel> StartedAsync()
    {
        var viewModel = new OnboardingViewModel(
            _ai.Object, _settingsService.Object, _hardware.Object, _bootstrap.Object, _onboarding.Object,
            ReswLocalization.For(),
            address =>
            {
                _asked.Add(address);
                return _ollama.Object;
            });
        await viewModel.InitializeAsync();
        return viewModel;
    }

    private static async Task NextAsync(OnboardingViewModel viewModel, int steps = 1)
    {
        for (var i = 0; i < steps; i++) await viewModel.NextStepCommand.ExecuteAsync(null);
    }

    private static Task GoToSummaryAsync(OnboardingViewModel viewModel) => NextAsync(viewModel, OnboardingViewModel.StepCount - 1);
}
