using System.Text.RegularExpressions;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// View models are built by PageViewModelFactory.Create and by nothing else. The root provider
/// behind App.GetService records every transient IDisposable it creates until shutdown, so a page
/// that asked it for one would leak its view model each time the Frame evicts and rebuilds the page.
/// </summary>
public sealed class ViewModelsComeFromTheFactoryTests
{
    private static readonly Regex FromTheContainer = new(
        @"GetService<[\w.]*ViewModel>\(|GetRequiredService<[\w.]*ViewModel>\(|GetService\(\s*typeof\(\s*[\w.]*ViewModel\s*\)" +
        @"|Add(Transient|Scoped|Singleton)<[\w.]*(ViewModel|Page)>\(",
        RegexOptions.Compiled);

    [Fact]
    public void NoViewModelComesFromTheContainer()
    {
        var appRoot = Path.Combine(RepositoryFiles.Source, "AgentX.App");
        var sources = Directory
            .EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path =>
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToList();
        sources.Should().NotBeEmpty();

        var offenders = sources
            .SelectMany(path => File.ReadAllLines(path)
                .Select((line, index) => (path, line, number: index + 1)))
            .Where(entry => FromTheContainer.IsMatch(entry.line))
            .Select(entry => $"{Path.GetRelativePath(appRoot, entry.path)}:{entry.number}: {entry.line.Trim()}")
            .ToList();

        offenders.Should().BeEmpty(
            "PageViewModelFactory.Create<T>() builds a view model, and it needs no registration. " +
            "The Frame builds the pages. Offenders:\n  " + string.Join("\n  ", offenders));
    }
}
