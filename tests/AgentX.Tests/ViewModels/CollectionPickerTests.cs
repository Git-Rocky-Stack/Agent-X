using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class CollectionPickerTests
{
    private readonly Mock<ICollectionService> _collections = new();

    [Fact]
    public async Task Load_NamesACollectionAfterTheOneItIsIn()
    {
        Store(Collection(1, "Site B"), Collection(2, "Inspection", 1), Collection(3, "Site A"), Collection(4, "Inspection", 3));
        var picker = CreatePicker();

        await picker.LoadAsync();

        picker.Options.Select(option => option.ToString())
            .Should().Equal("All", "Site A", "Site A: Inspection", "Site B", "Site B: Inspection");
        picker.Options.Select(option => option.Value).Should().Equal(null, 3, 4, 1, 2);
    }

    [Fact]
    public async Task TheFirstEntry_IsChosenUntilAnotherIs_AndTakesAChoiceBack()
    {
        Store(Collection(1, "Site A"));
        var picker = CreatePicker();
        picker.Selected.Should().Be(picker.Options[0]);
        await picker.LoadAsync();

        picker.Selected = picker.Options[1];
        picker.SelectedId.Should().Be(1);

        picker.Selected = picker.Options[0];
        picker.SelectedId.Should().BeNull();
    }

    [Fact]
    public async Task Load_KeepsTheChoiceWhileItsCollectionExists()
    {
        Store(Collection(1, "Site A"), Collection(2, "Site B"));
        var picker = CreatePicker();
        await picker.LoadAsync();
        picker.Selected = picker.Options[2];

        Store(Collection(2, "Site B, north"), Collection(3, "Site C"));
        await picker.LoadAsync();
        picker.Selected!.Name.Should().Be("Site B, north");

        Store(Collection(3, "Site C"));
        await picker.LoadAsync();
        picker.SelectedId.Should().BeNull("the chosen collection is gone");
        picker.Selected.Should().Be(picker.Options[0]);
    }

    [Fact]
    public async Task Load_LeavesTheListAloneWhenItCannotBeRead()
    {
        Store(Collection(1, "Site A"));
        var picker = CreatePicker();
        await picker.LoadAsync();
        picker.Selected = picker.Options[1];
        _collections.Setup(service => service.GetAllCollectionsAsync()).ThrowsAsync(new InvalidOperationException("locked"));

        await picker.LoadAsync();

        picker.Options.Should().HaveCount(2);
        picker.SelectedId.Should().Be(1);
    }

    [Fact]
    public void Named_EndsWhenCollectionsAreInEachOther()
    {
        CollectionPicker.Named([Collection(1, "A", 2), Collection(2, "B", 1)])
            .Select(entry => entry.Name).Should().Equal("A: B", "B: A");
    }

    private CollectionPicker CreatePicker() => new(_collections.Object, "All");

    private void Store(params CollectionEntity[] collections) =>
        _collections.Setup(service => service.GetAllCollectionsAsync()).ReturnsAsync(collections);

    private static CollectionEntity Collection(long id, string name, long? parentId = null) =>
        new() { Id = id, Name = name, ParentCollectionId = parentId };
}
