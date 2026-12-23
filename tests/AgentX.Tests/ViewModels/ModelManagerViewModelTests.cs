using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Documents;
using AgentX.Core.Services.Audio;
using AgentX.Core.Services.Localization;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

/// <summary>
/// The Model Manager's connection line, download status and error banner were English whatever
/// the UI language. They are read from the resources, and the connection line is worded like the
/// status strip's.
/// </summary>
public sealed class ModelManagerViewModelTests
{
    private readonly Mock<IModelManager> _modelManager = new();
    private readonly Mock<IAiService> _aiService = new();
    private readonly Mock<IAiProvider> _provider = new();
    private readonly Mock<ITranscriptionService> _transcription = new();
    private readonly Mock<IDocumentService> _documents = new();

    public ModelManagerViewModelTests()
    {
        _provider.SetupGet(p => p.DisplayName).Returns("Ollama");
        _aiService.SetupGet(s => s.ActiveProvider).Returns(_provider.Object);
        _aiService.SetupGet(s => s.ActiveModelId).Returns("llama3.2");
        _modelManager.Setup(m => m.GetInstalledModelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AiModel>());
    }

    private ModelManagerViewModel CreateSut(ILocalizationService? localization = null) =>
        new(_modelManager.Object, _aiService.Object, _transcription.Object, _documents.Object,
            localization ?? ReswLocalization.For());

    [Fact]
    public void A_new_page_says_it_is_checking_the_connection()
    {
        CreateSut().ConnectionStatus.Should().Be("Checking");
    }

    [Fact]
    public async Task The_active_model_is_known_with_or_without_its_tag()
    {
        _modelManager.Setup(m => m.GetInstalledModelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new AiModel { Id = "llama3.2:1b" }, new AiModel { Id = "llama3.2:latest" }]);
        var sut = CreateSut();

        await sut.InitializeAsync();
        sut.InstalledModels.Where(m => m.IsActive).Select(m => m.Id).Should().Equal("llama3.2:latest");

        await sut.SetActiveModelCommand.ExecuteAsync("llama3.2:1b");
        sut.InstalledModels.Where(m => m.IsActive).Select(m => m.Id).Should().Equal("llama3.2:1b");
    }

    [Fact]
    public async Task A_figure_the_provider_leaves_out_is_said_in_words()
    {
        _modelManager.Setup(m => m.GetInstalledModelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new AiModel { Id = "bare" },
                new AiModel { Id = "full", ParameterCount = 7000, ContextLength = 128_000, QuantizationLevel = "Q4_K_M", Digest = "0123456789abcdef" },
            ]);
        var sut = CreateSut();

        await sut.InitializeAsync();

        var (bare, full) = (sut.InstalledModels[0], sut.InstalledModels[1]);
        new[] { bare.Parameters, bare.Context, bare.Quantization }.Should().AllBe("Not reported");
        bare.Digest.Should().BeEmpty();
        new[] { full.Parameters, full.Context, full.Quantization, full.Digest }
            .Should().Equal("7B", "128K", "Q4_K_M", "0123456789ab");
    }

    [Theory]
    [InlineData(true, "Connected: Ollama")]
    [InlineData(false, "Ollama not available")]
    public async Task InitializeAsync_names_the_active_provider(bool reachable, string expected)
    {
        _provider.Setup(p => p.CheckConnectionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(reachable);
        var sut = CreateSut();

        await sut.InitializeAsync();

        sut.ConnectionStatus.Should().Be(expected);
        sut.IsConnected.Should().Be(reachable);
    }

    [Fact]
    public async Task The_list_says_how_much_room_the_models_take()
    {
        _modelManager.Setup(m => m.GetInstalledModelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new AiModel { Id = "llama3.2:latest", SizeBytes = 2_020_000_000 },
                new AiModel { Id = "qwen2.5-coder:7b", SizeBytes = 4_680_000_000 },
            ]);
        var sut = CreateSut();

        await sut.InitializeAsync();

        sut.SizeOnDisk.Should().Be("On disk: 6.7 GB", "the total is in the units of the rows it adds up");
    }

    [Fact]
    public async Task A_failed_download_says_what_to_check()
    {
        _modelManager.Setup(m => m.PullModelAsync("llama3", It.IsAny<IProgress<ModelDownloadProgress>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("manifest not found"));
        var sut = CreateSut();
        sut.DownloadModelName = "llama3";

        await sut.PullModelCommand.ExecuteAsync(null);

        sut.Download.Outcome!.IsFailure.Should().BeTrue();
        sut.Download.Outcome.Text.Should()
            .StartWith("llama3 was not downloaded. Check that Ollama is running")
            .And.NotContain("manifest not found", "the reason a program gives goes to the log");
        sut.DownloadModelName.Should().Be("llama3", "the name can be corrected and tried again");
    }

    [Fact]
    public async Task A_download_shows_how_much_has_arrived_in_plain_words()
    {
        var shown = new List<string>();
        var sut = CreateSut();
        _modelManager.Setup(m => m.PullModelAsync("llama3", It.IsAny<IProgress<ModelDownloadProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, IProgress<ModelDownloadProgress>? progress, CancellationToken _) =>
            {
                progress!.Report(new ModelDownloadProgress { Status = "pulling manifest" });
                progress.Report(new ModelDownloadProgress { Status = "pulling 6a0746a1ec1a", CompletedBytes = 1_000_000_000, TotalBytes = 2_000_000_000 });
                progress.Report(new ModelDownloadProgress { Status = "verifying sha256 digest" });
                await Task.Yield();
            });
        sut.Download.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ModelDownload.Status))
                shown.Add(sut.Download.Status);
        };
        sut.DownloadModelName = "llama3";

        using var ui = new SingleThreadSynchronizationContext();
        await ui.RunAsync(() => sut.PullModelCommand.ExecuteAsync(null));

        shown.Should().Equal("Preparing to download llama3", "1.0 GB of 2.0 GB (50%)", "Checking the download");
        sut.Download.Outcome.Should().Be(Outcome.Done("Downloaded: llama3"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_model_is_deleted_only_after_the_user_agrees(bool agrees)
    {
        _modelManager.Setup(m => m.GetInstalledModelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new AiModel { Id = "llama3", SizeBytes = 2_000_000_000 }]);
        var sut = CreateSut();
        await sut.InitializeAsync();
        ConfirmationRequest? asked = null;
        sut.ConfirmDestructiveActionAsync = request =>
        {
            asked = request;
            return Task.FromResult(agrees);
        };

        await sut.DeleteModelCommand.ExecuteAsync("llama3");

        asked!.Title.Should().Be("Delete llama3?");
        asked.Message.Should().StartWith("This frees 2.0 GB on this computer.");
        _modelManager.Verify(m => m.DeleteModelAsync("llama3", It.IsAny<CancellationToken>()), agrees ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task Messages_come_from_the_resources()
    {
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => key);
        localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>()))
            .Returns((string key, object[] args) => $"{key}({string.Join(",", args)})");
        _modelManager.Setup(m => m.DeleteModelAsync("llama3", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("in use"));
        var sut = CreateSut(localization.Object);
        sut.ConfirmDestructiveActionAsync = _ => Task.FromResult(true);

        sut.ConnectionStatus.Should().Be("ModelMgr_CheckingConnection");

        await sut.DeleteModelCommand.ExecuteAsync("llama3");

        sut.ListOutcome.Should().Be(Outcome.Failed("ModelMgr_DeleteFailed(llama3)"));
    }
}
