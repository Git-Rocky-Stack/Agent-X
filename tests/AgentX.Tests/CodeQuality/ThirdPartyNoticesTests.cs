using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// THIRD-PARTY-NOTICES.txt names each package with its version. A package that is added or updated
/// without it would be shipped without its notice, and nothing else would show that.
/// </summary>
public sealed class ThirdPartyNoticesTests
{
    [Theory]
    [InlineData("AgentX.App")]
    [InlineData("AgentX.Core")]
    [InlineData("AgentX.Mobile")]
    public void Every_package_a_project_asks_for_is_in_the_notices(string project)
    {
        var path = Path.Combine(RepositoryFiles.Root, "src", project, project + ".csproj");
        var packages = XDocument.Load(path).Descendants("PackageReference")
            .Select(package => $"{package.Attribute("Include")!.Value} {package.Attribute("Version")!.Value}")
            .ToList();

        packages.Should().NotBeEmpty();
        packages.Where(package => !IsNamed(package)).Should().BeEmpty("each one needs its line in THIRD-PARTY-NOTICES.txt");
    }

    /// <summary>The packages that the ones above bring along, as the build resolved them.</summary>
    [Fact]
    public void Every_package_the_core_ships_is_in_the_notices()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AgentX.Tests.deps.json")));
        var root = file.RootElement;
        var target = root.GetProperty("targets").GetProperty(root.GetProperty("runtimeTarget").GetProperty("name").GetString()!);
        var libraries = target.EnumerateObject().ToDictionary(library => library.Name.Split('/')[0], StringComparer.OrdinalIgnoreCase);

        var shipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var open = new Stack<string>(["AgentX.Core"]);
        while (open.TryPop(out var name))
        {
            if (!libraries.TryGetValue(name, out var library) || !shipped.Add(library.Name)) continue;
            if (!library.Value.TryGetProperty("dependencies", out var dependencies)) continue;
            foreach (var dependency in dependencies.EnumerateObject()) open.Push(dependency.Name);
        }

        shipped.RemoveWhere(library => library.StartsWith("AgentX.", StringComparison.Ordinal));
        shipped.Should().HaveCountGreaterThan(20);
        shipped.Select(library => library.Replace('/', ' ')).Where(package => !IsNamed(package))
            .Should().BeEmpty("each one needs its line in THIRD-PARTY-NOTICES.txt");
    }

    /// <summary>The license of Llama 3.2 asks for these two lines wherever the model is passed on.</summary>
    [Fact]
    public void The_notices_carry_the_lines_Llama_asks_for()
    {
        Regex.Replace(Notices, @"\s+", " ").Should()
            .Contain("Built with Llama")
            .And.Contain("Llama 3.2 is licensed under the Llama 3.2 Community License, Copyright \u00A9 Meta Platforms, Inc. All Rights Reserved.");
    }

    private static readonly string Notices = File.ReadAllText(Path.Combine(RepositoryFiles.Root, "THIRD-PARTY-NOTICES.txt"));

    private static bool IsNamed(string package) =>
        Regex.IsMatch(Notices, $@"^ +{Regex.Escape(package)}(?: |$)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
}
