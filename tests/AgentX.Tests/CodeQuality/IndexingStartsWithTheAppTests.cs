using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Nothing but the start of the app starts the indexing. Before 2.3.0 the call was missing: every
/// import stayed pending, search and Ask Your Files found nothing, and every test passed.
/// </summary>
public sealed class IndexingStartsWithTheAppTests
{
    [Fact]
    public void The_start_starts_it_after_the_AI_service_and_before_the_watch_folders()
    {
        var start = File.ReadAllText(Path.Combine(RepositoryFiles.Source, "AgentX.App", "App.xaml.cs"));

        start.Should().MatchRegex(
            @"\{\s*var aiService = GetService<IAiService>\(\);\s*await aiService\.InitializeAsync\(\);" +
            @"[\s\S]*\{\s*var indexing = GetService<IIndexingService>\(\);\s*await Task\.Run\(\(\) => indexing\.InitializeAsync\(\)\);" +
            @"[\s\S]*\{\s*var watcher = GetService<IFileWatcherService>\(\);\s*await Task\.Run\(\(\) => watcher\.InitializeAsync\(\)\);");
    }
}
