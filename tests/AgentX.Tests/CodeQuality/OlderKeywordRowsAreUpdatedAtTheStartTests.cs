using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Nothing but the start of the app updates the keyword rows of Japanese and Chinese documents that
/// an older version indexed. Without the call their words are never found, and no error says so.
/// </summary>
public sealed class OlderKeywordRowsAreUpdatedAtTheStartTests
{
    [Fact]
    public void The_start_updates_them_after_the_index_is_ready_and_does_not_wait()
    {
        var start = File.ReadAllText(Path.Combine(RepositoryFiles.Source, "AgentX.App", "App.xaml.cs"));

        start.Should().MatchRegex(
            @"InitializeFtsAsync\(\)[\s\S]*_ = Task\.Run\(async \(\) =>\s*\{\s*try\s*\{\s*await GetService<IKeywordSearchService>\(\)\.UpdateOlderRowsAsync\(\);");
    }
}
