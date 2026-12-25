using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Workspace;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class WorkspaceProfileViewModelTests
{
    private readonly Mock<IWorkspaceProfileService> _profileService = new();
    private readonly Mock<IActiveProfileService> _activeProfile = new();
    private readonly Mock<ICollectionService> _collectionService = new();
    private readonly Mock<IModelManager> _modelManager = new();
    private readonly Mock<IAiService> _aiService = new();

    public WorkspaceProfileViewModelTests()
    {
        StoreCollections();
        Install("llama3.1:8b", "mistral:latest", "nomic-embed-text:latest");
    }

    [Fact]
    public async Task Initialize_ListsTheProfilesAndOpensNone()
    {
        Store(Profile(1, "Research", isDefault: true), Profile(2, "Writing"));
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.Profiles.Select(profile => profile.Name).Should().Equal("Research", "Writing");
        viewModel.SelectedProfile.Should().BeNull();
        viewModel.EditName.Should().BeEmpty();
        viewModel.IsLoading.Should().BeFalse();
        viewModel.ListError.Should().BeEmpty();
        viewModel.SaveProfileCommand.CanExecute(null).Should().BeFalse("no profile is open");
    }

    [Fact]
    public async Task Initialize_WhenTheProfilesCannotBeRead_SaysSoBesideTheList()
    {
        // The message was written to the plate of the open profile, which is hidden then.
        _profileService.Setup(service => service.GetAllProfilesAsync())
            .ThrowsAsync(new InvalidOperationException("disk full"));
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.ListError.Should().StartWith("The profiles could not be loaded.").And.NotContain("disk full");
    }

    [Fact]
    public async Task Initialize_Again_KeepsTheOpenProfileAndUnsavedChanges()
    {
        Store(Profile(1, "Research"), Profile(2, "Writing"));
        var viewModel = await OpenAsync(2);

        await viewModel.InitializeAsync();
        viewModel.SelectedProfile!.Id.Should().Be(2);

        viewModel.EditNotes = "half a sentence";
        await viewModel.InitializeAsync();
        viewModel.EditNotes.Should().Be("half a sentence");
    }

    [Fact]
    public async Task Create_AddsTheProfileOpensItAndEmptiesTheFields()
    {
        _profileService.Setup(service => service.CreateProfileAsync("Strategy Sprint", "Daily research context"))
            .ReturnsAsync(Profile(10, "Strategy Sprint", description: "Daily research context"));
        var viewModel = CreateViewModel();
        viewModel.CreateProfileCommand.CanExecute(null).Should().BeFalse("a profile needs a name");
        viewModel.NewProfileName = "  Strategy Sprint  ";
        viewModel.NewProfileDescription = "  Daily research context  ";

        await viewModel.CreateProfileCommand.ExecuteAsync(null);

        viewModel.SelectedProfile.Should().BeSameAs(viewModel.Profiles.Should().ContainSingle().Subject);
        viewModel.EditName.Should().Be("Strategy Sprint");
        viewModel.NewProfileName.Should().BeEmpty();
        viewModel.NewProfileDescription.Should().BeEmpty();
        viewModel.CreateProfileCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Save_StoresTheFieldsTheCheckedCollectionsAndTheDefaultMark()
    {
        StoreCollections(Collection(4, "Contracts"), Collection(7, "Drafts"), Collection(9, "Interviews"));
        var stored = Profile(2, "Writing", model: "llama3.1:8b", collectionIds: "4,7", notes: "short");
        Store(Profile(1, "Research", isDefault: true), stored);
        var viewModel = await OpenAsync(2);
        viewModel.Collections.Where(collection => collection.IsChosen).Select(collection => collection.Name)
            .Should().Equal("Contracts", "Drafts");

        viewModel.EditName = "  Writing Focus  ";
        viewModel.EditDescription = "  Updated description  ";
        Pick(viewModel, "mistral:latest");
        viewModel.EditNotes = "   ";
        viewModel.EditIsDefault = true;
        viewModel.Collections.Single(collection => collection.Name == "Contracts").IsChosen = false;
        viewModel.Collections.Single(collection => collection.Name == "Interviews").IsChosen = true;
        await viewModel.SaveProfileCommand.ExecuteAsync(null);

        _profileService.Verify(service => service.UpdateProfileAsync(It.Is<WorkspaceProfileEntity>(profile =>
            profile.Id == 2
            && profile.Name == "Writing Focus"
            && profile.Description == "Updated description"
            && profile.ActiveModelId == "mistral:latest"
            && profile.ActiveCollectionIds == "7,9"
            && profile.CustomSettings == null)), Times.Once);
        _profileService.Verify(service => service.SetDefaultProfileAsync(2), Times.Once);
        viewModel.Profiles.Select(profile => profile.IsDefault).Should().Equal(false, true);
        viewModel.SelectedProfile!.Name.Should().Be("Writing Focus");
        viewModel.IsSaved.Should().BeTrue();

        viewModel.EditNotes = "one more thing";
        viewModel.IsSaved.Should().BeFalse("what is on screen is no longer what is stored");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_KeepsCollectionsThatAreNotInTheList(bool listFails)
    {
        // Saving while the collections could not be read must not empty the profile.
        if (listFails)
        {
            _collectionService.Setup(service => service.GetAllCollectionsAsync())
                .ThrowsAsync(new InvalidOperationException("disk full"));
        }

        Store(Profile(2, "Writing", collectionIds: "4,7"));
        var viewModel = await OpenAsync(2);
        viewModel.CollectionsNote.Should().StartWith(
            listFails ? "The collections could not be loaded" : "There are no collections yet");

        viewModel.EditNotes = "a change to save";
        await viewModel.SaveProfileCommand.ExecuteAsync(null);

        _profileService.Verify(service => service.UpdateProfileAsync(
            It.Is<WorkspaceProfileEntity>(profile => profile.ActiveCollectionIds == "4,7")), Times.Once);
    }

    [Fact]
    public async Task Collections_AreNamedAfterTheOnesTheyAreIn()
    {
        StoreCollections(Collection(1, "Reactor Program"), Collection(2, "Inspection", parentId: 1), Collection(3, "Archive"));
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.Collections.Select(collection => collection.Name)
            .Should().Equal("Archive", "Reactor Program", "Reactor Program: Inspection");
    }

    [Fact]
    public async Task Save_WithTheDefaultSwitchTurnedOff_ClearsTheMark()
    {
        Store(Profile(1, "Research", isDefault: true));
        var viewModel = await OpenAsync(1);
        viewModel.EditIsDefault = false;

        await viewModel.SaveProfileCommand.ExecuteAsync(null);

        _profileService.Verify(service => service.ClearDefaultProfileAsync(1), Times.Once);
        _profileService.Verify(service => service.SetDefaultProfileAsync(It.IsAny<long>()), Times.Never);
        viewModel.SelectedProfile!.IsDefault.Should().BeFalse();
    }

    [Fact]
    public async Task Save_IsOfferedOnlyWhileSomethingChanged()
    {
        StoreCollections(Collection(4, "Contracts"), Collection(7, "Archive"));
        Store(Profile(1, "Research", collectionIds: "7, 4"));
        var viewModel = await OpenAsync(1);
        viewModel.SaveProfileCommand.CanExecute(null).Should().BeFalse("opening a profile changes nothing");

        viewModel.EditNotes = "one more thing";
        viewModel.SaveProfileCommand.CanExecute(null).Should().BeTrue();

        viewModel.EditNotes = string.Empty;
        viewModel.SaveProfileCommand.CanExecute(null).Should().BeFalse("the change was taken back");

        viewModel.Collections[0].IsChosen = false;
        viewModel.SaveProfileCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Opening_another_profile_keeps_what_was_not_saved()
    {
        StoreCollections(Collection(4, "Contracts"));
        Store(Profile(1, "Research"), Profile(2, "Writing"));
        var viewModel = await OpenAsync(1);
        viewModel.EditNotes = "half a sentence";
        viewModel.Collections.Single().IsChosen = true;

        viewModel.SelectedProfile = viewModel.Profiles[1];
        viewModel.EditNotes.Should().BeEmpty();
        viewModel.Collections.Single().IsChosen.Should().BeFalse();
        viewModel.Profiles.Select(profile => profile.HasUnsavedEdits).Should().Equal(true, false);

        viewModel.SelectedProfile = viewModel.Profiles[0];
        viewModel.EditNotes.Should().Be("half a sentence");
        viewModel.Collections.Single().IsChosen.Should().BeTrue();
        viewModel.SaveProfileCommand.CanExecute(null).Should().BeTrue();

        await viewModel.SaveProfileCommand.ExecuteAsync(null);
        viewModel.Profiles.Should().NotContain(profile => profile.HasUnsavedEdits);
        viewModel.IsSaved.Should().BeTrue();
    }

    [Fact]
    public async Task Save_WaitsForAName()
    {
        Store(Profile(1, "Research"));
        var viewModel = await OpenAsync(1);

        viewModel.EditName = "  ";

        viewModel.SaveProfileCommand.CanExecute(null).Should().BeFalse("a profile without a name cannot be found again");
    }

    [Fact]
    public async Task Save_WhenItFails_SaysSoAndKeepsTheChanges()
    {
        Store(Profile(1, "Research"));
        _profileService.Setup(service => service.UpdateProfileAsync(It.IsAny<WorkspaceProfileEntity>()))
            .ThrowsAsync(new InvalidOperationException("disk full"));
        var viewModel = await OpenAsync(1);
        viewModel.EditNotes = "keep this";

        await viewModel.SaveProfileCommand.ExecuteAsync(null);

        viewModel.ErrorMessage.Should().StartWith("The profile was not saved.").And.NotContain("disk full");
        viewModel.IsSaved.Should().BeFalse();
        viewModel.EditNotes.Should().Be("keep this");
        viewModel.SelectedProfile!.Stored.Notes.Should().BeNull();
        viewModel.SaveProfileCommand.CanExecute(null).Should().BeTrue("saving can be tried again");
    }

    [Fact]
    public async Task Save_SavesTheSameProfileRepeatedlyWithTheRealService()
    {
        using var factory = new TestDbContextFactory();
        using var db = factory.CreateContext();
        var service = new WorkspaceProfileService(db);
        await service.CreateProfileAsync("Research");
        await service.CreateProfileAsync("Writing");
        var viewModel = CreateViewModel(service);
        await viewModel.InitializeAsync();
        viewModel.SelectedProfile = viewModel.Profiles.Single(profile => profile.Name == "Research");

        Pick(viewModel, "llama3.1:8b");
        viewModel.EditIsDefault = true;
        await viewModel.SaveProfileCommand.ExecuteAsync(null);
        viewModel.ErrorMessage.Should().BeEmpty();

        // The second save of the same profile failed with an EF tracking error before.
        Pick(viewModel, "mistral:latest");
        viewModel.EditIsDefault = false;
        await viewModel.SaveProfileCommand.ExecuteAsync(null);
        viewModel.ErrorMessage.Should().BeEmpty();

        using var verify = factory.CreateContext();
        var stored = await verify.WorkspaceProfiles.AsNoTracking().SingleAsync(profile => profile.Name == "Research");
        stored.ActiveModelId.Should().Be("mistral:latest");
        (await verify.WorkspaceProfiles.AsNoTracking().CountAsync(profile => profile.IsDefault)).Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delete_AsksFirst(bool confirmed)
    {
        Store(Profile(5, "Temporary"));
        var viewModel = await OpenAsync(5);
        ConfirmationRequest? asked = null;
        viewModel.ConfirmDestructiveActionAsync = request =>
        {
            asked = request;
            return Task.FromResult(confirmed);
        };

        await viewModel.DeleteProfileCommand.ExecuteAsync(null);

        asked!.Message.Should().Contain("Temporary");
        _profileService.Verify(service => service.DeleteProfileAsync(5), confirmed ? Times.Once() : Times.Never());
        viewModel.Profiles.Should().HaveCount(confirmed ? 0 : 1);
        (viewModel.SelectedProfile is null).Should().Be(confirmed);
    }

    [Fact]
    public async Task Delete_WithoutAnyoneToAsk_DeletesNothing()
    {
        Store(Profile(5, "Temporary"));
        var viewModel = await OpenAsync(5);

        await viewModel.DeleteProfileCommand.ExecuteAsync(null);

        _profileService.Verify(service => service.DeleteProfileAsync(It.IsAny<long>()), Times.Never);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de")]
    public async Task Duplicate_OpensTheCopyNamedInTheUsersLanguage(string locale)
    {
        var localization = ReswLocalization.For(locale);
        var copyName = localization.GetString("Workspace_CopyName", "Research");
        Store(Profile(7, "Research"));
        _profileService.Setup(service => service.DuplicateProfileAsync(7, copyName)).ReturnsAsync(Profile(8, copyName));
        var viewModel = CreateViewModel(localization: localization);
        await viewModel.InitializeAsync();
        viewModel.SelectedProfile = viewModel.Profiles.Single();

        await viewModel.DuplicateProfileCommand.ExecuteAsync(null);

        viewModel.Profiles.Should().HaveCount(2);
        viewModel.SelectedProfile!.Id.Should().Be(8);
        viewModel.EditName.Should().Be(copyName);
    }

    // -- The model --------------------------------------------------------------------------

    [Fact]
    public async Task Models_AreTheInstalledOnesThatCanAnswer()
    {
        Store(Profile(1, "Research"));
        var viewModel = await OpenAsync(1);

        viewModel.Model.Options.Select(option => option.Name)
            .Should().Equal("Model from Settings", "llama3.1:8b", "mistral:latest");
        viewModel.Model.Selected!.Name.Should().Be("Model from Settings");
        viewModel.ModelNote.Should().BeEmpty();
        viewModel.Profiles[0].HasUnsavedEdits.Should().BeFalse("reading the models changes nothing");
    }

    [Fact]
    public async Task AModelStoredWithoutItsTag_IsTheInstalledOneAndStaysAsItIs()
    {
        // Profiles used to be typed, and Ollama accepts "mistral" for "mistral:latest".
        Store(Profile(1, "Research", model: "mistral"));
        var viewModel = await OpenAsync(1);

        viewModel.Model.Selected!.Value.Should().Be("mistral:latest");
        viewModel.ModelNote.Should().BeEmpty();
        viewModel.Profiles[0].HasUnsavedEdits.Should().BeFalse();
    }

    [Fact]
    public async Task AModelTheProviderDoesNotHave_StaysChosenAndIsSaidToBeMissing()
    {
        _aiService.SetupGet(service => service.ActiveProvider)
            .Returns(Mock.Of<IAiProvider>(provider => provider.ProviderId == "ollama" && provider.DisplayName == "Ollama"));
        Store(Profile(1, "Research", model: "qwen3:14b"));
        var viewModel = await OpenAsync(1);

        viewModel.Model.Selected!.Value.Should().Be("qwen3:14b");
        viewModel.ModelNote.Should().Be("Ollama does not have this model, so the one from Settings answers.");

        Pick(viewModel, "mistral:latest");
        viewModel.ModelNote.Should().BeEmpty();
        viewModel.SaveProfileCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task WhenTheModelsCannotBeListed_TheProfileKeepsItsOwn()
    {
        _modelManager.Setup(manager => manager.GetInstalledModelsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("refused"));
        Store(Profile(1, "Research", model: "mistral:latest"));
        var viewModel = await OpenAsync(1);

        viewModel.Model.Selected!.Value.Should().Be("mistral:latest");
        viewModel.Profiles[0].HasUnsavedEdits.Should().BeFalse();

        viewModel.SelectedProfile = null;
        await viewModel.InitializeAsync();
        viewModel.ModelNote.Should().StartWith("The models could not be listed.").And.NotContain("refused");
    }

    // -- Using a profile --------------------------------------------------------------------

    [Fact]
    public async Task Use_PutsTheOpenProfileIntoUseAndSaysWhatFollows()
    {
        StoreCollections(Collection(4, "Contracts"), Collection(7, "Drafts"));
        Store(Profile(1, "Research"), Profile(2, "Writing", model: "mistral:latest", collectionIds: "4,7"));
        LetProfilesBeUsed();
        var viewModel = await OpenAsync(2);
        viewModel.Profiles.Should().NotContain(profile => profile.IsInUse);

        await viewModel.UseProfileCommand.ExecuteAsync(null);

        viewModel.Profiles.Select(profile => profile.IsInUse).Should().Equal(false, true);
        viewModel.ModelInUse.Should().Be("Answers come from mistral:latest.");
        viewModel.ScopeInUse.Should().Be("Ask Your Files and Semantic Search start with: Contracts, Drafts");
        viewModel.UseProfileCommand.CanExecute(null).Should().BeFalse("it is in use already");
        _profileService.Verify(service => service.UpdateProfileAsync(It.IsAny<WorkspaceProfileEntity>()), Times.Never);

        await viewModel.StopProfileCommand.ExecuteAsync(null);

        viewModel.Profiles.Should().NotContain(profile => profile.IsInUse);
        viewModel.UseProfileCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Use_AProfileWithoutCollections_SaysThatEveryDocumentIsSearched()
    {
        Store(Profile(1, "Research"));
        LetProfilesBeUsed();
        var viewModel = await OpenAsync(1);

        await viewModel.UseProfileCommand.ExecuteAsync(null);

        viewModel.ScopeInUse.Should().Be("Ask Your Files and Semantic Search look in every document.");
    }

    [Fact]
    public async Task Use_SavesWhatWasChangedFirst()
    {
        Store(Profile(1, "Research"));
        LetProfilesBeUsed();
        var viewModel = await OpenAsync(1);
        Pick(viewModel, "mistral:latest");

        await viewModel.UseProfileCommand.ExecuteAsync(null);

        _profileService.Verify(service => service.UpdateProfileAsync(
            It.Is<WorkspaceProfileEntity>(profile => profile.ActiveModelId == "mistral:latest")), Times.Once);
        viewModel.IsSaved.Should().BeTrue();
        viewModel.Profiles[0].IsInUse.Should().BeTrue();
    }

    [Fact]
    public async Task Use_WhenTheChangesCannotBeSaved_UsesNothing()
    {
        Store(Profile(1, "Research"));
        _profileService.Setup(service => service.UpdateProfileAsync(It.IsAny<WorkspaceProfileEntity>()))
            .ThrowsAsync(new InvalidOperationException("disk full"));
        var viewModel = await OpenAsync(1);
        viewModel.EditNotes = "one more thing";

        await viewModel.UseProfileCommand.ExecuteAsync(null);

        _activeProfile.Verify(service => service.UseAsync(It.IsAny<long>()), Times.Never);
        viewModel.ErrorMessage.Should().StartWith("The profile was not saved.");
    }

    [Fact]
    public async Task Use_WhenItFails_SaysSo()
    {
        Store(Profile(1, "Research"));
        _activeProfile.Setup(service => service.UseAsync(1)).ThrowsAsync(new InvalidOperationException("locked"));
        var viewModel = await OpenAsync(1);

        await viewModel.UseProfileCommand.ExecuteAsync(null);

        viewModel.ErrorMessage.Should().StartWith("The profile was not put into use.").And.NotContain("locked");
        viewModel.Profiles[0].IsInUse.Should().BeFalse();
    }

    [Fact]
    public async Task SavingAndDeleting_ReachTheProfileInUse()
    {
        Store(Profile(1, "Research"));
        var viewModel = await OpenAsync(1);
        viewModel.ConfirmDestructiveActionAsync = _ => Task.FromResult(true);

        viewModel.EditNotes = "one more thing";
        await viewModel.SaveProfileCommand.ExecuteAsync(null);
        _activeProfile.Verify(service => service.RefreshAsync(), Times.Once);

        await viewModel.DeleteProfileCommand.ExecuteAsync(null);
        _activeProfile.Verify(service => service.RefreshAsync(), Times.Exactly(2));
    }

    private WorkspaceProfileViewModel CreateViewModel(
        IWorkspaceProfileService? profiles = null, ILocalizationService? localization = null) =>
        new(
            profiles ?? _profileService.Object,
            _activeProfile.Object,
            _collectionService.Object,
            _modelManager.Object,
            _aiService.Object,
            localization ?? ReswLocalization.For());

    private void Install(params string[] models) =>
        _modelManager.Setup(manager => manager.GetInstalledModelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(models.Select(name => new AiModel { Id = name, Name = name }).ToList());

    private static void Pick(WorkspaceProfileViewModel viewModel, string model) =>
        viewModel.Model.Selected = viewModel.Model.Options.Single(option => option.Value == model);

    /// <summary>Using and stopping do what the service does, from what is stored.</summary>
    private void LetProfilesBeUsed()
    {
        _activeProfile.Setup(service => service.UseAsync(It.IsAny<long>())).Returns(async (long id) =>
        {
            var profile = (await _profileService.Object.GetProfileAsync(id))!;
            _aiService.SetupGet(service => service.ActiveModelId).Returns(profile.ActiveModelId ?? "llama3.1:8b");
            _activeProfile.SetupGet(service => service.Current).Returns(new ProfileInUse(
                id, profile.Name, profile.ActiveModelId, CollectionSet.Parse(profile.ActiveCollectionIds)));
        });
        _activeProfile.Setup(service => service.StopAsync())
            .Callback(() => _activeProfile.SetupGet(service => service.Current).Returns((ProfileInUse?)null))
            .Returns(Task.CompletedTask);
    }

    private async Task<WorkspaceProfileViewModel> OpenAsync(long id)
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.SelectedProfile = viewModel.Profiles.Single(profile => profile.Id == id);
        return viewModel;
    }

    private void Store(params WorkspaceProfileEntity[] profiles)
    {
        _profileService.Setup(service => service.GetAllProfilesAsync()).ReturnsAsync(profiles);
        foreach (var profile in profiles)
        {
            _profileService.Setup(service => service.GetProfileAsync(profile.Id)).ReturnsAsync(profile);
        }
    }

    private void StoreCollections(params CollectionEntity[] collections) =>
        _collectionService.Setup(service => service.GetAllCollectionsAsync()).ReturnsAsync(collections);

    private static CollectionEntity Collection(long id, string name, long? parentId = null) =>
        new() { Id = id, Name = name, ParentCollectionId = parentId };

    private static WorkspaceProfileEntity Profile(
        long id,
        string name,
        string? description = null,
        string? model = null,
        string? collectionIds = null,
        string? notes = null,
        bool isDefault = false)
    {
        var createdAt = new DateTime(2026, 4, 22, 8, 0, 0, DateTimeKind.Utc);
        return new WorkspaceProfileEntity
        {
            Id = id,
            Name = name,
            Description = description,
            ActiveModelId = model,
            ActiveCollectionIds = collectionIds,
            CustomSettings = notes,
            IsDefault = isDefault,
            CreatedAt = createdAt,
            UpdatedAt = createdAt.AddMinutes(id)
        };
    }
}
