using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

public sealed class VoiceCoordinatorNativeLifecycleTests
{
    [Fact]
    public void RecordingStoppedCallback_DoesNotDisposeWaveInFromInsideNativeCallback()
    {
        var source = File.ReadAllText(
            Path.Combine(RepositoryFiles.Source, "AgentX.App", "ViewModels", "Coordinators", "VoiceCoordinator.cs"));
        var callbackStart = source.IndexOf("private void OnRecordingStopped", StringComparison.Ordinal);
        callbackStart.Should().BeGreaterThanOrEqualTo(0);

        var cleanupStart = source.IndexOf("private void CleanupRecording", StringComparison.Ordinal);
        cleanupStart.Should().BeGreaterThan(callbackStart);

        var callbackBody = source[callbackStart..cleanupStart];
        callbackBody.Should().NotContain("_waveIn?.Dispose()");
        callbackBody.Should().NotContain("_waveIn.Dispose()");
    }
}
