using System.Xml.Linq;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// How the app takes the Windows App SDK in. A mistake here does not break the build: it shows on
/// the computer of somebody who installs over an older version, or in the size of the download.
/// </summary>
public sealed class WindowsAppSdkPackagingTests
{
    /// <summary>
    /// SDK 2 names the index after the app. The runtime opens resources.pri first, and the installer
    /// does not delete files, so the texts and pages of the version before would be loaded.
    /// </summary>
    [Fact]
    public void The_resource_index_keeps_the_name_that_installed_copies_have()
    {
        Project.Descendants("ProjectPriFileName").Select(property => property.Value)
            .Should().Equal("resources.pri");
    }

    /// <summary>
    /// NuGet drops a package up to the version given here, so the version lies above any real one.
    /// With ExcludeAssets the files would be gone, but the machine learning part would still raise
    /// System.Numerics.Tensors, which the built-in model uses, to a version no test runs with.
    /// </summary>
    [Theory]
    [InlineData("Microsoft.WindowsAppSDK.AI")]
    [InlineData("Microsoft.WindowsAppSDK.ML")]
    [InlineData("Microsoft.WindowsAppSDK.Search")]
    [InlineData("Microsoft.WindowsAppSDK.Widgets")]
    [InlineData("Microsoft.Windows.AI.MachineLearning")]
    public void A_part_the_app_does_not_use_is_left_out(string package)
    {
        Project.Descendants("PrunePackageReference")
            .Where(reference => reference.Attribute("Include")!.Value == package)
            .Select(reference => reference.Attribute("Version")!.Value)
            .Should().Equal("99.0.0");
    }

    private static readonly XDocument Project =
        XDocument.Load(Path.Combine(RepositoryFiles.Root, "src", "AgentX.App", "AgentX.App.csproj"));
}
