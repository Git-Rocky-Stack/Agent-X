using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the model facts the Hardware Advisor shows. It once called <c>llama3.2:latest</c> an 8B
/// model of 4.7 GB (it is the 3B one of 2.0 GB), <c>mistral-large</c> a 23 GB download (it is
/// 73 GB) and offered a tag the library does not have. The facts are read from the view model,
/// with the English descriptions the app ships.
/// </summary>
public sealed class HardwareAdvisorModelFactsTests
{
    private const long Gigabyte = 1_073_741_824;

    /// <summary>The downloads in the Ollama registry's manifests on 2026-12-23, in GB.</summary>
    private static readonly Dictionary<string, double> RegistrySizes = new()
    {
        ["llama3.3:70b"] = 42.5,
        ["qwen2.5:32b"] = 19.9,
        ["qwen2.5:14b"] = 9.0,
        ["phi3:medium"] = 7.9,
        ["deepseek-r1:8b"] = 5.2,
        ["llama3.1:8b"] = 4.9,
        ["mistral:7b"] = 4.4,
        ["phi3:mini"] = 2.2,
        ["llama3.2:3b"] = 2.0,
        ["qwen2.5:0.5b"] = 0.4,
        ["qwen2.5-coder:32b"] = 19.9,
        ["deepseek-coder-v2:16b"] = 8.9,
        ["qwen2.5-coder:7b"] = 4.7,
        ["qwen2.5-coder:1.5b"] = 1.0,
        ["bge-m3"] = 1.2,
        ["mxbai-embed-large"] = 0.7,
        ["nomic-embed-text"] = 0.3,
        ["all-minilm:l6-v2"] = 0.05,
    };

    [Fact]
    public async Task Every_model_has_the_size_of_its_download()
    {
        var groups = await GroupsForAsync(gigabytes: 8);

        var all = groups.SelectMany(group => group.All).ToList();
        all.Select(model => model.Name).Should().BeEquivalentTo(RegistrySizes.Keys);
        all.Should().OnlyContain(model => Math.Abs(model.SizeBytes / 1e9 - RegistrySizes[model.Name]) < 0.06);
    }

    [Fact]
    public async Task Every_group_lists_its_largest_model_first()
    {
        foreach (var group in await GroupsForAsync(gigabytes: 8))
        {
            group.All.Select(model => model.SizeBytes).Should().BeInDescendingOrder(group.Title);
        }
    }

    [Fact]
    public async Task Llama_3_2_is_described_as_the_3B_model()
    {
        var groups = await GroupsForAsync(gigabytes: 4);

        groups[0].Models.Single(model => model.Name == "llama3.2:3b").Description.Should().Contain("(3B)");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(24)]
    [InlineData(48)]
    public async Task What_is_offered_fits(int gigabytes)
    {
        var hardware = new HardwareCapability { GpuVramBytes = gigabytes * Gigabyte };

        foreach (var group in await GroupsForAsync(gigabytes))
        {
            group.Models.Should().NotBeEmpty();
            group.Models.Should().OnlyContain(model => hardware.Holds(model.SizeBytes), group.Title);
        }
    }

    private static async Task<IReadOnlyList<RecommendedModelGroup>> GroupsForAsync(int gigabytes)
    {
        var detector = new Mock<IHardwareDetector>();
        detector.Setup(d => d.RescanAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HardwareCapability
        {
            GpuName = "Test GPU",
            GpuVramBytes = gigabytes * Gigabyte,
            AvailableRamBytes = 48 * Gigabyte,
        });
        var viewModel = new HardwareAdvisorViewModel(
            detector.Object, Mock.Of<IModelManager>(), Mock.Of<IAiService>(), ReswLocalization.For());
        await viewModel.ScanCommand.ExecuteAsync(null);
        return viewModel.Groups;
    }
}
