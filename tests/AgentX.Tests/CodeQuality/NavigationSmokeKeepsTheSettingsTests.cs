using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// scripts/uia-nav-smoke.ps1 runs the app in both shifts by changing the settings of the person who
/// runs it. Their file has to come back even when the script is killed half way, which a copy in
/// memory cannot do, and nothing but this guard would notice that it does not.
/// </summary>
public sealed class NavigationSmokeKeepsTheSettingsTests
{
    private static readonly string Script =
        File.ReadAllText(Path.Combine(RepositoryFiles.Root, "scripts", "uia-nav-smoke.ps1"));

    [Fact]
    public void TheSettingsAreCopiedToAFileBeforeTheyChange()
    {
        var copy = Script.IndexOf("Copy-Item -LiteralPath $settingsPath -Destination $settingsCopy", StringComparison.Ordinal);
        var change = Script.IndexOf("Set-Content -LiteralPath $settingsPath", StringComparison.Ordinal);

        copy.Should().BePositive();
        change.Should().BeGreaterThan(copy);
    }

    [Fact]
    public void TheCopyComesBackWhenTheAppEnded_OrWithTheNextRun()
    {
        Script.Should().Contain("finally { Restore-Settings }");
        Regex.Matches(Script, @"^Restore-Settings\r?$", RegexOptions.Multiline).Should().ContainSingle();
    }

    [Fact]
    public void ItDoesNotStartWhileTheAppRuns()
    {
        // The running copy would write its settings over the changed ones, and over the restored ones.
        Script.IndexOf("Get-Process -Name 'AgentX.App'", StringComparison.Ordinal)
            .Should().BeInRange(0, Script.IndexOf("function Invoke-Shift", StringComparison.Ordinal));
    }
}
