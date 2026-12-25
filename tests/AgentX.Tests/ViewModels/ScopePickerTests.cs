using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Workspace;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class ScopePickerTests
{
    private readonly Mock<ICollectionService> _collections = new();
    private readonly Mock<IActiveProfileService> _activeProfile = new();

    public ScopePickerTests() =>
        Store((4, "Contracts"), (7, "Drafts"), (9, "Interviews"));

    [Fact]
    public async Task Without_a_profile_it_starts_on_every_document()
    {
        var picker = await LoadedAsync();

        Names(picker).Should().Equal("All collections", "Contracts", "Drafts", "Interviews");
        picker.Collections.Should().BeNull();
    }

    [Fact]
    public async Task It_starts_on_the_collections_of_the_profile_in_use()
    {
        Use("Harbor", 4, 9);

        var picker = await LoadedAsync();

        Names(picker).Should().Equal("All collections", "Profile: Harbor", "Contracts", "Drafts", "Interviews");
        picker.Selected!.Name.Should().Be("Profile: Harbor");
        picker.Collections.Should().Be(CollectionSet.Of(4, 9));
    }

    [Fact]
    public async Task A_profile_without_collections_adds_no_entry()
    {
        Use("Harbor");

        var picker = await LoadedAsync();

        Names(picker).Should().Equal("All collections", "Contracts", "Drafts", "Interviews");
        picker.Collections.Should().BeNull();
    }

    [Theory]
    [InlineData("All collections")]
    [InlineData("Drafts")]
    public async Task What_the_user_chose_instead_stays_chosen(string name)
    {
        Use("Harbor", 4, 9);
        var picker = await LoadedAsync();
        picker.Selected = picker.Options.Single(option => option.Name == name);

        await picker.LoadAsync();

        picker.Selected!.Name.Should().Be(name);
    }

    [Fact]
    public async Task Using_another_profile_moves_it_there()
    {
        Use("Harbor", 4, 9);
        var picker = await LoadedAsync();
        picker.Selected = picker.Options.Single(option => option.Name == "Drafts");

        Use("Interviews 2026", 9);
        await picker.LoadAsync();

        picker.Selected!.Name.Should().Be("Profile: Interviews 2026");
        Names(picker).Should().NotContain("Profile: Harbor");
    }

    [Fact]
    public async Task It_returns_to_every_document_when_the_profile_is_no_longer_used()
    {
        Use("Harbor", 4, 9);
        var picker = await LoadedAsync();

        _activeProfile.SetupGet(service => service.Current).Returns((ProfileInUse?)null);
        await picker.LoadAsync();

        Names(picker).Should().Equal("All collections", "Contracts", "Drafts", "Interviews");
        picker.Collections.Should().BeNull();
    }

    [Fact]
    public async Task A_collection_the_user_chose_outlives_the_profile()
    {
        Use("Harbor", 4, 9);
        var picker = await LoadedAsync();
        picker.Selected = picker.Options.Single(option => option.Name == "Drafts");

        _activeProfile.SetupGet(service => service.Current).Returns((ProfileInUse?)null);
        await picker.LoadAsync();

        picker.Selected!.Name.Should().Be("Drafts");
    }

    [Fact]
    public async Task Collections_deleted_since_are_left_out_of_the_profile()
    {
        Use("Harbor", 4, 88);
        var picker = await LoadedAsync();
        picker.Collections.Should().Be(CollectionSet.Of(4));

        Store((7, "Drafts"));
        await picker.LoadAsync();

        Names(picker).Should().Equal("All collections", "Drafts");
        picker.Collections.Should().BeNull("none of its collections is left");
    }

    [Fact]
    public async Task A_saved_search_in_several_collections_is_named_after_them()
    {
        var picker = await LoadedAsync();

        picker.Choose(CollectionSet.Of(9, 4));

        picker.Selected!.Name.Should().Be("Contracts, Interviews");
        picker.Collections.Should().Be(CollectionSet.Of(4, 9));
    }

    [Fact]
    public async Task When_the_collections_cannot_be_read_the_choice_stays()
    {
        Use("Harbor", 4, 9);
        var picker = await LoadedAsync();
        _collections.Setup(service => service.GetAllCollectionsAsync()).ThrowsAsync(new InvalidOperationException("locked"));

        await picker.LoadAsync();

        picker.Selected!.Name.Should().Be("Profile: Harbor");
    }

    private async Task<ScopePicker> LoadedAsync()
    {
        var picker = new ScopePicker(_collections.Object, _activeProfile.Object, ReswLocalization.For());
        await picker.LoadAsync();
        return picker;
    }

    private static IEnumerable<string> Names(ScopePicker picker) => picker.Options.Select(option => option.Name);

    private void Store(params (long Id, string Name)[] collections) =>
        _collections.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(collections.Select(entry => new CollectionEntity { Id = entry.Id, Name = entry.Name }).ToList());

    private void Use(string profile, params long[] collections) =>
        _activeProfile.SetupGet(service => service.Current)
            .Returns(new ProfileInUse(profile.Length, profile, null, CollectionSet.Of(collections)));
}
