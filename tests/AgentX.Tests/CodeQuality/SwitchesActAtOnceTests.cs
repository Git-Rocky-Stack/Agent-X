using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// A bat switch does what it says the moment it is moved (DESIGN.md). A choice on a form that waits
/// for Save is a key, so nobody has to guess, or read, whether a setting already counts.
/// </summary>
public sealed class SwitchesActAtOnceTests
{
    /// <summary>The settings that take effect at once. None of them is part of what a Save key saves.</summary>
    private static readonly string[] ActAtOnce = ["DetailToggle", "EncryptionToggle", "Sync_AutoToggle"];

    [Fact]
    public void Only_a_setting_that_takes_effect_at_once_is_a_bat_switch()
    {
        var app = Path.Combine(ReswLocalization.SourceRoot(), "AgentX.App");
        var switches = new[] { "Views", "Controls" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(app, folder), "*.xaml", SearchOption.AllDirectories))
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), "<ToggleSwitch\\b[^>]*>").Select(match => match.Value))
            .Select(tag => Regex.Match(tag, "x:Name=\"(?<name>\\w+)\"") is { Success: true } named
                ? named.Groups["name"].Value
                : Regex.Match(tag, "x:Uid=\"(?<uid>\\w+)\"").Groups["uid"].Value);

        switches.Should().BeEquivalentTo(ActAtOnce, "a choice that waits for Save is a CheckBox key");
    }
}
