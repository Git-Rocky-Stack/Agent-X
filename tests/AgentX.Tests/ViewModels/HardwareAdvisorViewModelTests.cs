using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

/// <summary>
/// What the Hardware Advisor page says about the computer, which models it offers and what an
/// install does. Re-scan used to return the first reading again, and an install showed nothing
/// until gigabytes had arrived.
/// </summary>
public sealed class HardwareAdvisorViewModelTests
{
    private const long Gigabyte = 1_073_741_824;

    private readonly Mock<IHardwareDetector> _detector = new();
    private readonly Mock<IModelManager> _modelManager = new();
    private readonly Mock<IAiService> _aiService = new();

    public HardwareAdvisorViewModelTests()
    {
        UseProvider("ollama");
        HaveInstalled();
        Detect(Laptop);
    }

    private static readonly HardwareCapability Laptop = new()
    {
        GpuName = "NVIDIA RTX PRO 2000",
        GpuVramBytes = 8 * Gigabyte,
        CpuName = "Intel(R) Core(TM) Ultra 7",
        CpuCores = 16,
        HasNpu = true,
        NpuName = "Intel(R) AI Boost",
        TotalRamBytes = 64 * Gigabyte,
        AvailableRamBytes = 48 * Gigabyte,
    };

    [Fact]
    public async Task A_graphics_card_decides_what_fits()
    {
        var viewModel = await ScanAsync();

        var readings = viewModel.Readings!;
        readings.GpuName.Should().Be("NVIDIA RTX PRO 2000");
        readings.GpuSharesRam.Should().BeFalse();
        readings.ModelMemory.Should().Be(readings.VideoMemory);
        readings.ModelMemoryPlace.Should().Be("On the graphics card");
        readings.ModelSize.Should().Be("Up to 8B");
        readings.RamInUsePercent.Should().BeApproximately(25, 0.01);
        readings.NeuralProcessor.Should().Be("Neural processor: Intel(R) AI Boost. The models here do not use it.");
        ChatNames(viewModel).Should().Equal("deepseek-r1:8b", "llama3.1:8b", "mistral:7b", "phi3:mini");
    }

    [Fact]
    public async Task Without_a_card_the_page_says_that_the_processor_does_the_work()
    {
        Detect(Laptop with { GpuName = "Intel(R) Graphics", GpuVramBytes = 0, HasNpu = false, NpuName = "" });

        var readings = (await ScanAsync()).Readings!;

        readings.VideoMemory.Should().Be("None");
        readings.GpuName.Should().Be("Intel(R) Graphics");
        readings.GpuSharesRam.Should().BeTrue();
        readings.Advice.Should().StartWith("No graphics card with memory of its own was found");
        readings.NeuralProcessor.Should().BeEmpty("nothing here would use one");
    }

    [Fact]
    public async Task What_Windows_does_not_report_is_said_to_be_missing()
    {
        Detect(new HardwareCapability { GpuName = "Microsoft Basic Display Adapter" });

        var viewModel = await ScanAsync();

        var readings = viewModel.Readings!;
        readings.GpuName.Should().Be("GPU not detected");
        readings.GpuSharesRam.Should().BeFalse("nothing is known about it");
        readings.CpuName.Should().Be("CPU not detected");
        readings.CpuCores.Should().Be("Not detected");
        readings.TotalRam.Should().Be("Not detected");
        ChatNames(viewModel).Should().Equal(["qwen2.5:0.5b"], "the smallest one is the best guess");
    }

    [Fact]
    public async Task A_second_scan_shows_what_changed()
    {
        var viewModel = await ScanAsync();
        Detect(Laptop with { GpuName = "NVIDIA GeForce RTX 4090", GpuVramBytes = 24 * Gigabyte });

        await viewModel.ScanCommand.ExecuteAsync(null);

        viewModel.Readings!.GpuName.Should().Be("NVIDIA GeForce RTX 4090");
        ChatNames(viewModel).Should().StartWith("qwen2.5:32b");
    }

    [Fact]
    public async Task A_failed_scan_says_so_and_keeps_the_last_readings()
    {
        var viewModel = await ScanAsync();
        _detector.Setup(detector => detector.RescanAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("WMI is unavailable."));

        await viewModel.ScanCommand.ExecuteAsync(null);

        viewModel.Outcome!.IsFailure.Should().BeTrue();
        viewModel.Outcome.Text.Should().NotContain("WMI", "the reason a program gives goes to the log");
        viewModel.HasReadings.Should().BeTrue();
        viewModel.IsScanning.Should().BeFalse();
    }

    [Fact]
    public async Task A_model_counts_as_installed_with_or_without_its_tag()
    {
        HaveInstalled("nomic-embed-text:latest", "llama3.1:8b");

        var viewModel = await ScanAsync();

        viewModel.Groups.SelectMany(group => group.All).Where(model => model.IsInstalled)
            .Select(model => model.Name).Should().BeEquivalentTo("nomic-embed-text", "llama3.1:8b");
    }

    [Theory]
    [InlineData("local")]
    [InlineData("openai")]
    public async Task Another_provider_than_Ollama_cannot_install_them(string providerId)
    {
        UseProvider(providerId);

        var viewModel = await ScanAsync();

        viewModel.NeedsOllama.Should().BeTrue();
        viewModel.Groups.SelectMany(group => group.Models)
            .Should().NotContain(model => model.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task An_install_shows_its_progress_in_its_row_and_ends_as_installed()
    {
        var viewModel = await ScanAsync();
        var model = viewModel.Groups[0].Models[1];
        var shown = new List<string>();
        model.Download.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ModelDownload.Status)) shown.Add(model.Download.Status);
        };
        _modelManager.Setup(m => m.PullModelAsync(
                "llama3.1:8b", It.IsAny<IProgress<ModelDownloadProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, IProgress<ModelDownloadProgress>? progress, CancellationToken _) =>
            {
                progress!.Report(new ModelDownloadProgress { CompletedBytes = 1_230_000_000, TotalBytes = 4_920_000_000 });
                await Task.Yield();
            });

        using var ui = new SingleThreadSynchronizationContext();
        await ui.RunAsync(() => model.InstallCommand.ExecuteAsync(null));

        shown.Should().Equal("Preparing to download llama3.1:8b", "1.2 GB of 4.9 GB (25%)");
        model.IsInstalled.Should().BeTrue();
        model.Download.Outcome.Should().BeNull("the lamp in its row says it");
        model.Download.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task An_install_can_be_cancelled()
    {
        var viewModel = await ScanAsync();
        var model = viewModel.Groups[0].Models[0];
        _modelManager.Setup(m => m.PullModelAsync(
                model.Name, It.IsAny<IProgress<ModelDownloadProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((string _, IProgress<ModelDownloadProgress>? _, CancellationToken ct) => Task.Delay(Timeout.Infinite, ct));

        var install = model.InstallCommand.ExecuteAsync(null);
        model.Download.IsRunning.Should().BeTrue();
        await viewModel.ScanCommand.ExecuteAsync(null);
        viewModel.Groups[0].Models.Should().Contain(model, "a new scan leaves a running download in the list");
        model.Download.CancelCommand.Execute(null);
        await install;

        model.IsInstalled.Should().BeFalse();
        model.Download.Outcome!.Text.Should().Be("Download cancelled");
    }

    [Fact]
    public async Task A_failed_install_says_what_to_check()
    {
        var viewModel = await ScanAsync();
        var model = viewModel.Groups[0].Models[0];
        _modelManager.Setup(m => m.PullModelAsync(
                model.Name, It.IsAny<IProgress<ModelDownloadProgress>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("connection refused"));

        await model.InstallCommand.ExecuteAsync(null);

        model.IsInstalled.Should().BeFalse();
        model.Download.Outcome!.IsFailure.Should().BeTrue();
        model.Download.Outcome.Text.Should().Contain("if you use Ollama, that it is running").And.NotContain("refused");
    }

    private void UseProvider(string id)
    {
        var provider = new Mock<IAiProvider>();
        provider.SetupGet(p => p.ProviderId).Returns(id);
        _aiService.SetupGet(service => service.ActiveProvider).Returns(provider.Object);
    }

    private void HaveInstalled(params string[] ids) =>
        _modelManager.Setup(manager => manager.GetInstalledModelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ids.Select(id => new AiModel { Id = id, Name = id }).ToList());

    private void Detect(HardwareCapability hardware) =>
        _detector.Setup(detector => detector.RescanAsync(It.IsAny<CancellationToken>())).ReturnsAsync(hardware);

    private async Task<HardwareAdvisorViewModel> ScanAsync()
    {
        var viewModel = new HardwareAdvisorViewModel(
            _detector.Object, _modelManager.Object, _aiService.Object, ReswLocalization.For());
        await viewModel.ScanCommand.ExecuteAsync(null);
        return viewModel;
    }

    private static IEnumerable<string> ChatNames(HardwareAdvisorViewModel viewModel) =>
        viewModel.Groups[0].Models.Select(model => model.Name);
}
