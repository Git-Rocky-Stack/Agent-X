using AgentX.App.ViewModels;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.ViewModels;

public class CommandPaletteViewModelTests
{
    [Fact]
    public void Before_anything_is_typed_the_entries_stand_under_their_headings_in_the_order_given()
    {
        var sut = new CommandPaletteViewModel(
        [
            Entry("Dashboard", "Intelligence"),
            Entry("Search", "Knowledge"),
            Entry("Settings", "System"),
            Entry("AI Chat", "Intelligence"),
        ]);

        sut.Groups.Select(group => group.Name).Should().Equal("Intelligence", "Knowledge", "System");
        sut.Groups[0].Select(entry => entry.Name).Should().Equal("Dashboard", "AI Chat");
        sut.HasNoMatch.Should().BeFalse();
    }

    [Fact]
    public void Letters_may_be_left_out_and_the_rest_is_not_shown()
    {
        var sut = new CommandPaletteViewModel(
            [Entry("Knowledge Vault", "Knowledge"), Entry("Web Import", "Knowledge"), Entry("Settings", "System")])
        {
            Query = "knv",
        };

        sut.Groups.Should().ContainSingle().Which.Should().ContainSingle().Which.Name.Should().Be("Knowledge Vault");
    }

    [Fact]
    public void The_best_match_is_the_first_row_whatever_its_heading()
    {
        var sut = new CommandPaletteViewModel(
        [
            Entry("Semantic things", "Intelligence"),
            Entry("Settings", "System"),
        ])
        {
            Query = "set",
        };

        sut.Groups[0][0].Name.Should().Be("Settings", "Enter opens the first row");
    }

    [Fact]
    public void A_name_nothing_has_is_said_and_taken_back_when_the_field_is_cleared()
    {
        var sut = new CommandPaletteViewModel([Entry("Settings", "System")]) { Query = "zzz" };
        sut.HasNoMatch.Should().BeTrue();

        sut.Query = "  ";

        sut.HasNoMatch.Should().BeFalse();
        sut.Groups.Should().ContainSingle();
    }

    [Fact]
    public void A_row_is_read_out_by_its_name() => Entry("Settings", "System").ToString().Should().Be("Settings");

    private static PaletteEntry Entry(string name, string group) => new(name, group, null, () => Task.CompletedTask);
}
