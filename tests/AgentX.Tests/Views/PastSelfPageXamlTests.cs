using System.Xml.Linq;
using AgentX.App.ViewModels;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Views;

public sealed class PastSelfPageXamlTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Controls = "using:AgentX.App.Controls";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void PastSelfDraftActions_DoNotAdvertiseUnwiredChatPrefill()
    {
        // "Copy for Chat" did what Copy does, on the page's one accent key. The chat page takes no composer text on arrival, so there is
        // no hand-off to offer until it does.
        var buttons = LoadPastSelfPage().Descendants(Presentation + "Button").ToList();
        var codeBehind = ReadPastSelfPageCodeBehind();

        buttons.Should().NotContain(button => ((string?)button.Attribute("Content") ?? string.Empty).Contains("Chat"));
        codeBehind.Should().NotContain("UseInChatButton_Click");
        LoadPastSelfPage().Descendants(Controls + "CopyButton").Should().ContainSingle()
            .Which.Attribute("Style")!.Value.Should().Be("{StaticResource SecondaryButtonStyle}");
    }

    [Fact]
    public void TodaysView_ShowsOnlyWhenItChanged()
    {
        // It was hard-coded Collapsed, and today's view and when it changed never showed.
        var current = Named(LoadPastSelfPage(), "CurrentStance");

        current.Attribute("Visibility")!.Value.Should().Contain("ViewModel.Answer.HasChanged");
        current.Attribute("Label")!.Value.Should().Contain("ViewModel.Answer.CurrentStanceLabel");
        current.Descendants(Presentation + "TextBlock").Should().ContainSingle()
            .Which.Attribute("Text")!.Value.Should().Contain("ViewModel.Answer.CurrentStance,");
    }

    [Fact]
    public void Topics_AreListedFromTheViewModel_WithWhenEachWasRecorded()
    {
        var list = Named(LoadPastSelfPage(), "TopicList");
        var template = list.Descendants(Presentation + "DataTemplate").Single();

        list.Attribute("ItemsSource")!.Value.Should().Be("{x:Bind ViewModel.Topics, Mode=OneWay}");
        template.Attribute(Xaml + "DataType")!.Value.Should().Be("vm:RecordedTopicItem");
        template.Descendants(Presentation + "TextBlock").Select(text => (string?)text.Attribute("Text"))
            .Should().Equal("{x:Bind Topic}", "{x:Bind Recorded}");
    }

    [Fact]
    public void EveryTimeKey_NamesATimeTheViewModelKnows()
    {
        // The keys name their time in Tag, which the compiler does not check.
        LoadPastSelfPage().Descendants(Presentation + "RadioButton").Select(key => (string?)key.Attribute("Tag"))
            .Should().Equal(Enum.GetNames<PastMoment>());
    }

    private static XElement Named(XDocument page, string name) =>
        page.Descendants().Single(element => (string?)element.Attribute(Xaml + "Name") == name);

    private static XDocument LoadPastSelfPage() => XDocument.Load(ResolvePastSelfFile("PastSelfPage.xaml"));

    private static string ReadPastSelfPageCodeBehind()
    {
        return File.ReadAllText(ResolvePastSelfFile("PastSelfPage.xaml.cs"));
    }

    private static string ResolvePastSelfFile(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "AgentX.App", "Views", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not locate {fileName} from test output directory.");
    }
}
