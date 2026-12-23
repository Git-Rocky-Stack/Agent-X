using System.Globalization;
using AgentX.Core.AI.Models;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.AI;

/// <summary>
/// What the hardware is good for. The recommendation used to follow the free RAM alone, so a
/// laptop with an 8 GB card and 50 GB of free RAM was told to run 70B models.
/// </summary>
public sealed class HardwareCapabilityTests
{
    private const long Gigabyte = 1_073_741_824;

    [Theory]
    [InlineData(4, "3B")]
    [InlineData(8, "8B")]
    [InlineData(12, "14B")]
    [InlineData(16, "14B")]
    [InlineData(24, "32B")]
    [InlineData(48, "70B")]
    public void The_largest_model_follows_the_graphics_cards_memory(int gigabytes, string expected)
    {
        var hardware = new HardwareCapability
        {
            GpuName = "NVIDIA RTX",
            GpuVramBytes = gigabytes * Gigabyte,
            AvailableRamBytes = 60 * Gigabyte,
        };

        hardware.RecommendedMaxModelParameters.Should().Be(expected);
    }

    [Theory]
    [InlineData(3, "3B")]
    [InlineData(7, "8B")]
    [InlineData(60, "8B")]
    public void Without_a_card_the_free_RAM_counts_only_as_far_as_a_processor_keeps_up(int freeGigabytes, string expected)
    {
        var hardware = new HardwareCapability
        {
            GpuName = "Intel(R) Graphics",
            TotalRamBytes = 64 * Gigabyte,
            AvailableRamBytes = freeGigabytes * Gigabyte,
        };

        hardware.RecommendedMaxModelParameters.Should().Be(expected);
        hardware.Holds(9_000_000_000).Should().BeFalse("a 14B model takes minutes for an answer on a processor");
    }

    [Fact]
    public void A_model_as_large_as_the_memory_does_not_fit()
    {
        var hardware = new HardwareCapability { GpuVramBytes = 8 * Gigabyte };

        hardware.Holds(8 * Gigabyte).Should().BeFalse("the conversation needs room beside the model");
        hardware.Holds(5_000_000_000).Should().BeTrue();
    }

    [Fact]
    public void Memory_reads_as_Windows_words_it()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var hardware = new HardwareCapability
            {
                GpuVramBytes = 8_546_942_976,
                TotalRamBytes = 68_178_419_712,
                AvailableRamBytes = 24 * Gigabyte + Gigabyte / 2,
            };

            hardware.GpuVramFormatted.Should().Be("8.0 GB");
            hardware.TotalRamFormatted.Should().Be("63 GB");
            hardware.AvailableRamFormatted.Should().Be("24.5 GB");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("Microsoft Basic Display Adapter", false)]
    [InlineData("Intel(R) Graphics", true)]
    public void A_stand_in_driver_is_no_known_graphics_adapter(string name, bool expected)
    {
        new HardwareCapability { GpuName = name }.IsGpuKnown.Should().Be(expected);
    }
}
