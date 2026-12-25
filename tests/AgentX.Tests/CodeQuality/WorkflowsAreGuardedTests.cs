using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// The rules the GitHub workflows keep: a token that can do no more than the job needs, scripts that
/// no name of a tag or branch can change, and a test run for every file the tests read. GitHub does
/// not complain about any of the three.
/// </summary>
public sealed class WorkflowsAreGuardedTests
{
    public static TheoryData<string> Workflows
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var file in Directory.EnumerateFiles(Path.Combine(RepositoryFiles.Root, ".github", "workflows"), "*.yml"))
                data.Add(Path.GetFileName(file));
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void EveryWorkflow_StatesWhatItsTokenMayDo(string workflow)
    {
        // Without the block the token has whatever the repository's settings give every workflow.
        Read(workflow).Should().Contain(line => line.TrimEnd() == "permissions:");
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void NoScript_IsBuiltFromAnExpression(string workflow)
    {
        // GitHub pastes the value into the script before the shell reads it, so a tag named
        // $(command) would run. A value arrives safely in an environment variable.
        RunScripts(Read(workflow)).Where(line => line.Contains("${{", StringComparison.Ordinal))
            .Should().BeEmpty();
    }

    [Theory]
    [InlineData("src/**")]
    [InlineData("tests/AgentX.Tests/**")]
    [InlineData("installer/**")]
    [InlineData("scripts/*.ps1")]
    [InlineData("plugins/sample-plugin/**")]
    [InlineData(".github/workflows/**")]
    [InlineData(".claude/verify-ignore")]
    [InlineData("THIRD-PARTY-NOTICES.txt")]
    [InlineData("Directory.Build.props")]
    public void TheTests_RunWhenAFileTheyReadChanges(string path)
    {
        var text = string.Join('\n', Read("build-test.yml"));
        foreach (var trigger in new[] { "push", "pull_request" })
        {
            Regex.Match(text, $@"\n  {trigger}:\n((?:    .*\n)+)").Groups[1].Value
                .Should().Contain($"- '{path}'\n", "a change there can break a test ({0})", trigger);
        }
    }

    /// <summary>
    /// The job that can sign waits for the maintainer, starts by hand only, cannot write to the
    /// repository, and runs no action that somebody else could change afterwards.
    /// </summary>
    [Fact]
    public void TheJobThatSigns_WaitsForApproval_AndRunsOnlyWhatWasReviewed()
    {
        var text = string.Join('\n', Read("release-installer.yml"));

        Regex.Match(text, @"\non:\n((?:  .*\n)+)").Groups[1].Value.Trim().Should().Be("workflow_dispatch:");

        var jobs = Regex.Split(text[text.IndexOf("\njobs:\n", StringComparison.Ordinal)..], @"\n(?=  \w+:\n)");
        var signing = jobs.Should().ContainSingle(job => job.Contains("id-token: write", StringComparison.Ordinal)).Subject;
        signing.Should().Contain("\n    environment: release\n").And.NotContain("contents: write");

        Regex.Matches(text, @"uses: (\S+)").Select(use => use.Groups[1].Value)
            .Should().NotBeEmpty().And.OnlyContain(use => Regex.IsMatch(use, "@[0-9a-f]{40}$"));
    }

    private static string[] Read(string workflow) =>
        File.ReadAllLines(Path.Combine(RepositoryFiles.Root, ".github", "workflows", workflow));

    /// <summary>The lines of every run step: the one with the key, and those indented deeper below it.</summary>
    private static IEnumerable<string> RunScripts(string[] lines)
    {
        var step = -1;
        foreach (var line in lines)
        {
            var indent = line.Length - line.TrimStart().Length;
            if (step >= 0 && line.Trim().Length > 0 && indent <= step)
                step = -1;
            if (Regex.IsMatch(line, @"^\s*(- )?run:"))
                step = indent;
            if (step >= 0)
                yield return line.Trim();
        }
    }
}
