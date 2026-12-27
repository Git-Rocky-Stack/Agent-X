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
    public void The_interface_starts_only_when_no_other_copy_runs()
    {
        Read("Program.cs").Should().MatchRegex(
            @"if \(Instance\.TryStart\([^{};]*\)\)\s*\{\s*XamlGeneratedProgram\.XamlGeneratedMain\(\);\s*\}\s*\}",
            "TryStart is true for the first copy, and nothing follows for the second");
    }

    /// <summary>Without it the clipboard, drag and drop and the file pickers fail, and the build does not say so.</summary>
    [Fact]
    public void The_start_runs_on_the_thread_the_interface_needs()
    {
        Read("Program.cs").Should().MatchRegex(@"\[STAThread\]\s*private static void Main\(\)");
    }

    [Theory]
    [InlineData("AgentX.App")]
    [InlineData("AgentX.Core")]
    public void Nothing_ends_the_process_while_the_interface_runs(string project)
    {
        var folder = Path.Combine(RepositoryFiles.Source, project);
        var files = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Regex.IsMatch(Path.GetRelativePath(folder, file), @"(^|[\\/])(obj|bin)[\\/]"))
            .ToList();

        files.Should().NotBeEmpty();
        files.Where(file => Regex.IsMatch(File.ReadAllText(file), @"\bEnvironment\s*\.\s*(Exit|FailFast)\s*\("))
            .Select(file => Path.GetRelativePath(folder, file))
            .Should().BeEmpty("Application.Current.Exit() ends the app in order");
    }

    private static readonly string App = Path.Combine(RepositoryFiles.Root, "src", "AgentX.App");

    private static string Read(string file)
    {
        var path = Path.Combine(App, file);
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }
}
