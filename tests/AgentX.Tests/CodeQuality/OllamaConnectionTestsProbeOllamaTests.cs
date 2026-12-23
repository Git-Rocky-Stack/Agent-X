using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Guards the "Test Connection" button for Ollama in Settings: a malformed address gets a clear
/// message. The view model lives in the WinUI project, which this test project cannot compile, so the
/// rule is checked on its source. OnboardingViewModelTests covers the same button in onboarding.
/// </summary>
public sealed class OllamaConnectionTestsProbeOllamaTests
{
    [Fact]
    public void Settings_connection_test_validates_the_endpoint_first()
    {
        var body = ExtractMethod(ReadViewModel("SettingsViewModel.cs"), "private async Task TestOllamaConnectionAsync()");

        body.Should().Contain("TryParseHttpEndpoint(OllamaEndpoint");
        body.Should().NotContain("new Uri(", "a malformed endpoint gets a clear message instead of a bogus URI");
    }

    private static string ReadViewModel(string fileName) =>
        File.ReadAllText(Path.Combine(ReswLocalization.SourceRoot(), "AgentX.App", "ViewModels", fileName));

    /// <summary>Returns the method starting at <paramref name="signature"/>, up to its closing brace.</summary>
    private static string ExtractMethod(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, $"the source declares {signature}");

        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}' && --depth == 0)
            {
                return source[start..(i + 1)];
            }
        }

        throw new InvalidOperationException($"Unbalanced braces after {signature}.");
    }
}
