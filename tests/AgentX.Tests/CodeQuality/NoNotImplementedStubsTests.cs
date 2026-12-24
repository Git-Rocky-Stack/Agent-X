using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

public sealed class NoNotImplementedStubsTests
{
    [Fact]
    public void SourceFiles_DoNotShipNotImplementedExceptionStubs()
    {
        var sourceRoot = RepositoryFiles.Source;
        var offenders = Directory
            .EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(path => new
            {
                Path = Path.GetRelativePath(sourceRoot, path),
                Text = File.ReadAllText(path),
            })
            .Where(file => file.Text.Contains("NotImplementedException", StringComparison.Ordinal))
            .Select(file => file.Path)
            .ToList();

        offenders.Should().BeEmpty();
    }
}
