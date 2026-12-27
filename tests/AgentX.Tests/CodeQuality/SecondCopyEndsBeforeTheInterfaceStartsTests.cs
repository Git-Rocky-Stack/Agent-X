using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// A second copy of the app shows the window of the first and ends. When it ends from inside
/// Application.Start, Windows App SDK 2 reports a crash (0xE0464645 in CoreMessaging.dll) on Windows
/// older than 11 24H2, so it has to be decided before that.
/// </summary>
public sealed class SecondCopyEndsBeforeTheInterfaceStartsTests
{
    [Fact]
    public void The_app_has_a_start_of_its_own()
    {
        Read("AgentX.App.csproj").Should().Contain("$(DefineConstants);DISABLE_XAML_GENERATED_MAIN");
    }

    [Fact]
    public void It_asks_for_the_other_copy_before_the_interface_starts()
    {
        var start = Read("Program.cs");
        var asks = start.IndexOf(".TryStart(", StringComparison.Ordinal);
        var starts = start.IndexOf("XamlGeneratedProgram.XamlGeneratedMain()", StringComparison.Ordinal);

        asks.Should().BePositive();
        starts.Should().BeGreaterThan(asks);
    }

    [Fact]
    public void Nothing_ends_the_process_while_the_interface_runs()
    {
        Directory.EnumerateFiles(App, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Regex.IsMatch(file, @"[\\/](obj|bin)[\\/]"))
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"\bEnvironment\.(Exit|FailFast)\("))
            .Select(file => Path.GetRelativePath(App, file))
            .Should().BeEmpty("Application.Current.Exit() ends the app in order");
    }

    private static readonly string App = Path.Combine(RepositoryFiles.Root, "src", "AgentX.App");

    private static string Read(string file)
    {
        var path = Path.Combine(App, file);
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }
}
