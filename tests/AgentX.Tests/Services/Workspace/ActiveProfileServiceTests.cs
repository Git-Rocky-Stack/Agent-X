using AgentX.Core.AI;
using AgentX.Core.Data;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Workspace;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.Services.Workspace;

public sealed class ActiveProfileServiceTests : IDisposable
{
    private readonly TestDbContextFactory _factory = new();
    private readonly AgentXDbContext _db;
    private readonly WorkspaceProfileService _profiles;
    private readonly Mock<IAiService> _ai = new();
    private readonly ActiveProfileService _sut;
    private int _changes;

    public ActiveProfileServiceTests()
    {
        _db = _factory.CreateContext();
        _profiles = new WorkspaceProfileService(_db);
        _sut = new ActiveProfileService(_profiles, _ai.Object);
        _sut.Changed += (_, _) => _changes++;
    }

    public void Dispose()
    {
        _db.Dispose();
        _factory.Dispose();
    }

    private async Task<long> StoreAsync(string name, string? model = null, string? collectionIds = null)
    {
        var id = (await _profiles.CreateProfileAsync(name)).Id;
        await EditAsync(id, model, collectionIds);
        return id;
    }

    private async Task EditAsync(long id, string? model, string? collectionIds)
    {
        var profile = (await _profiles.GetProfileAsync(id))!;
        profile.ActiveModelId = model;
        profile.ActiveCollectionIds = collectionIds;
        await _profiles.UpdateProfileAsync(profile);
    }

    [Fact]
    public async Task Using_a_profile_asks_for_its_model_and_names_its_collections()
    {
        var id = await StoreAsync("Research", "mistral:latest", "12, 4,4,nonsense");

        await _sut.UseAsync(id);

        _sut.Current.Should().Be(new ProfileInUse(id, "Research", "mistral:latest", CollectionSet.Of(4, 12)));
        _ai.Verify(ai => ai.UseProfileModelAsync("mistral:latest", It.IsAny<CancellationToken>()), Times.Once);
        _changes.Should().Be(1);
    }

    [Fact]
    public async Task Stopping_gives_the_model_back_to_Settings()
    {
        await _sut.UseAsync(await StoreAsync("Research", "mistral:latest"));

        await _sut.StopAsync();
        await _sut.StopAsync();

        _sut.Current.Should().BeNull();
        _ai.Verify(ai => ai.UseProfileModelAsync(null, It.IsAny<CancellationToken>()), Times.Once);
        _changes.Should().Be(2, "stopping twice changes nothing the second time");
    }

    [Fact]
    public async Task A_profile_without_a_model_takes_back_the_model_of_the_one_before()
    {
        await _sut.UseAsync(await StoreAsync("Research", "mistral:latest"));

        await _sut.UseAsync(await StoreAsync("Reading"));

        _sut.Current!.Name.Should().Be("Reading");
        _ai.Verify(ai => ai.UseProfileModelAsync(null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_profile_that_is_gone_cannot_be_used()
    {
        await _sut.Invoking(sut => sut.UseAsync(99)).Should().ThrowAsync<InvalidOperationException>();

        _sut.Current.Should().BeNull();
        _changes.Should().Be(0);
    }

    [Fact]
    public async Task The_start_uses_the_profile_that_is_marked_for_it()
    {
        await StoreAsync("Reading");
        var marked = await StoreAsync("Research", "mistral:latest");

        await _sut.UseDefaultAsync();
        _sut.Current.Should().BeNull("no profile is marked");

        await _profiles.SetDefaultProfileAsync(marked);
        await _sut.UseDefaultAsync();
        _sut.Current!.Id.Should().Be(marked);
    }

    [Fact]
    public async Task A_saved_change_holds_at_once_for_the_profile_in_use()
    {
        var id = await StoreAsync("Research", "mistral:latest", "4");
        await _sut.UseAsync(id);
        _ai.Invocations.Clear();

        await EditAsync(id, "mistral:latest", "4,7");
        await _sut.RefreshAsync();

        _sut.Current!.Collections.Should().Be(CollectionSet.Of(4, 7));
        _ai.Verify(ai => ai.UseProfileModelAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "the model did not change, and the user may have picked another one since");

        await EditAsync(id, "gemma3", "4,7");
        await _sut.RefreshAsync();
        _ai.Verify(ai => ai.UseProfileModelAsync("gemma3", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deleting_the_profile_in_use_stops_it()
    {
        var id = await StoreAsync("Research", "mistral:latest");
        await _sut.UseAsync(id);

        await _profiles.DeleteProfileAsync(id);
        await _sut.RefreshAsync();

        _sut.Current.Should().BeNull();
        _ai.Verify(ai => ai.UseProfileModelAsync(null, It.IsAny<CancellationToken>()), Times.Once);
    }
}
