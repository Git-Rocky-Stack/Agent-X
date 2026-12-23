using System.Xml.Linq;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Views;

/// <summary>
/// The Dashboard's connection card had a status dot painted a fixed grey (OfflineBrush) whatever
/// the connection did, which DESIGN.md's data-bound rule bans. It is now an LED that follows the
/// provider's state like the model lamp on the instrument strip: green while the provider answers,
/// amber otherwise. Never red: nothing here awaits an acknowledgment.
/// </summary>
public sealed class DashboardPageXamlTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void ConnectionLamp_FollowsTheConnection_GreenOrAmber()
    {
        var row = ConnectionStatusRow();
        var lamps = row.Descendants().Where(element => element.Name.LocalName == "Led").ToList();

        lamps.Select(lamp => (string?)lamp.Attribute("State")).Should().BeEquivalentTo("Go", "Hold");
        lamps.Single(lamp => (string?)lamp.Attribute("State") == "Go")
            .Attribute("Visibility")!.Value
            .Should().Be("{x:Bind ViewModel.IsProviderConnected, Mode=OneWay, Converter={StaticResource BoolToVis}}");
        lamps.Single(lamp => (string?)lamp.Attribute("State") == "Hold")
            .Attribute("Visibility")!.Value
            .Should().Be("{x:Bind ViewModel.IsProviderConnected, Mode=OneWay, Converter={StaticResource InverseBoolToVis}}");
    }

    [Fact]
    public void QuickSearch_PromisesNoShortcut_AndFallsBackToTheEnglishResource()
    {
        // The placeholder read "Search your knowledge vault...  (Ctrl+K)" and a key badge in the
        // search well repeated it, but Ctrl+K opens the Command Palette, not this search box.
        var page = XDocument.Load(ResolveAppFile("Views", "DashboardPage.xaml"));
        var searchBox = page.Descendants(Presentation + "TextBox")
            .Single(box => (string?)box.Attribute(Xaml + "Uid") == "Dash_SearchBox");

        searchBox.Attribute("PlaceholderText")!.Value.Should().Be(
            ReswLocalization.For("en-US").GetString("Dash_SearchBox.PlaceholderText"),
            "the XAML fallback is the en-US text");
        page.Descendants().Attributes().Select(attribute => attribute.Value)
            .Should().NotContain(value => value.Contains("Ctrl+K", StringComparison.Ordinal));

        foreach (var locale in new[] { "en-US", "de", "es", "fr", "ja", "zh-CN" })
        {
            ReswLocalization.For(locale).GetString("Dash_SearchBox.PlaceholderText")
                .Should().NotContain("+K", "the {0} placeholder must not promise a shortcut", locale);
        }
    }

    private static XElement ConnectionStatusRow()
    {
        var page = XDocument.Load(ResolveAppFile("Views", "DashboardPage.xaml"));
        var status = page.Descendants(Presentation + "TextBlock")
            .Single(text => (string?)text.Attribute("Text") == "{x:Bind ViewModel.ConnectionStatus, Mode=OneWay}");
        return status.Parent!;
    }

    private static string ResolveAppFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(new[] { directory.FullName, "src", "AgentX.App" }.Concat(parts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not locate src/AgentX.App/{string.Join('/', parts)}.");
    }
}
