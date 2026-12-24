using AgentX.Core.AI;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.AI;

public sealed class HardwareDetectorTests
{
    [Theory]
    [InlineData("Intel(R) AI Boost")]
    [InlineData("Intel(R) Neural Processing Unit")]
    [InlineData("NPU Compute Accelerator Device")]
    [InlineData("Snapdragon(R) X Elite - X1E80100 - Qualcomm(R) Hexagon(TM) NPU")]
    public void IsNpuName_accepts_the_names_vendors_give_the_part(string deviceName)
    {
        HardwareDetector.IsNpuName(deviceName).Should().BeTrue();
    }

    [Theory]
    [InlineData("Microsoft Input Configuration Device")]
    [InlineData("USB Input Device")]
    [InlineData("HID-compliant system controller")]
    [InlineData("")]
    public void IsNpuName_refuses_a_device_that_only_contains_the_letters(string deviceName)
    {
        HardwareDetector.IsNpuName(deviceName).Should().BeFalse(
            "every Windows PC has input devices, and \"Input\" contains \"npu\"");
    }

    private const long Gigabyte = 1_073_741_824;

    [Fact]
    public void The_card_with_its_own_memory_wins_over_graphics_that_borrow_RAM()
    {
        // What the Intel driver writes to the registry on a laptop with 64 GB of RAM.
        var chosen = HardwareDetector.ChooseGpu(
        [
            new("Intel(R) Graphics", 39_728_447_488),
            new("NVIDIA RTX PRO 2000 Blackwell Generation Laptop GPU", 8_546_942_976),
        ]);

        chosen.Should().Be(("NVIDIA RTX PRO 2000 Blackwell Generation Laptop GPU", 8_546_942_976));
    }

    [Theory]
    [InlineData("Intel(R) Graphics")]
    [InlineData("Intel(R) UHD Graphics 770")]
    [InlineData("Intel(R) Iris(R) Xe Graphics")]
    [InlineData("Intel(R) Arc(TM) Graphics")]
    [InlineData("AMD Radeon(TM) Graphics")]
    public void Graphics_in_the_processor_have_no_memory_of_their_own(string name)
    {
        HardwareDetector.ChooseGpu([new(name, 16 * Gigabyte)]).Should().Be((name, 0));
    }

    [Theory]
    [InlineData("Intel(R) Arc(TM) A770 Graphics")]
    [InlineData("AMD Radeon RX 7900 XTX")]
    [InlineData("NVIDIA GeForce RTX 4090")]
    public void A_card_keeps_its_memory(string name)
    {
        HardwareDetector.ChooseGpu([new(name, 16 * Gigabyte)]).Should().Be((name, 16 * Gigabyte));
    }

    [Fact]
    public void Real_graphics_are_named_before_a_stand_in_driver()
    {
        HardwareDetector.ChooseGpu(
        [
            new("Microsoft Basic Display Adapter", 0),
            new("Parsec Virtual Display Adapter", 0),
            new("Intel(R) UHD Graphics", 128 * 1_048_576),
        ]).Name.Should().Be("Intel(R) UHD Graphics");
    }

    [Fact]
    public void No_adapter_is_no_name_and_no_memory()
    {
        HardwareDetector.ChooseGpu([]).Should().Be((string.Empty, 0));
    }

    [Fact]
    public void The_RAM_is_read_from_the_system()
    {
        var (total, available) = SystemMemory.Read();

        total.Should().BeGreaterThan(0);
        available.Should().BeInRange(0, total);
    }
}
