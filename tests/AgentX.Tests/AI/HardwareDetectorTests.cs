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
}
