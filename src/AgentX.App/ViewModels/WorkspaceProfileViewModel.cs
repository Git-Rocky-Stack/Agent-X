using System.Collections.ObjectModel;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The Workspace Profiles page: a list of profiles and the one that is open. A profile is a
/// record of the model, the collections and the notes that belong to one piece of work. Nothing
/// applies it to the running app, so the page must not claim otherwise.
/// </summary>
public partial class WorkspaceProfileViewModel : ObservableObject
{
    private readonly IWorkspaceProfileService _profileService;
    private readonly ICollectionService _collectionService;
    private readonly ILocalizationService _localization;

    /// <summary>Whether the open profile has changes that are not saved.</summary>
    private bool _isEdited;

    public WorkspaceProfileViewModel(
        IWorkspaceProfileService profileService,
        ICollectionService collectionService,
        ILocalizationService localization)
    {
        _profileService = profileService;
        _collectionService = collectionService;
        _localization = localization;
    }

    // --- The list --------------------------------------------------------------------

    public ObservableCollection<ProfileDisplayItem> Profiles { get; } = [];

    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Why the list was not read or a profile was not created, or empty.</summary>
    [ObservableProperty]
    private string _listError = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateProfileCommand))]
    private string _newProfileName = string.Empty;

    [ObservableProperty]
    private string _newProfileDescription = string.Empty;

    // --- The open profile ------------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveProfileCommand))]
    private ProfileDisplayItem? _selectedProfile;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveProfileCommand))]
    private string _editName = string.Empty;

    [ObservableProperty]
    private string _editDescription = string.Empty;

    [ObservableProperty]
    private string _editModel = string.Empty;

    [ObservableProperty]
    private string _editNotes = string.Empty;

    [ObservableProperty]
    private bool _editIsDefault;

    /// <summary>Every collection, checked when it belongs to the open profile.</summary>
    public ObservableCollection<ProfileCollectionChoice> Collections { get; } = [];

    /// <summary>What stands in place of the collections: that there are none, or that they were not read.</summary>
    [ObservableProperty]
    private string _collectionsNote = string.Empty;

    /// <summary>Why the open profile was not saved, copied or deleted, or empty.</summary>
    [ObservableProperty]
    private string _errorMessage = string.Empty;

    /// <summary>Whether the profile stands as it was last saved here.</summary>
    [ObservableProperty]
    private bool _isSaved;

    /// <summary>Asks the user before a profile is deleted. Set by the page.</summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    // --- Loading ---------------------------------------------------------------------

    /// <summary>
    /// Reads the profiles and the collections. The page calls this each time it is shown; changes
    /// that are not saved yet stay as they are.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (_isEdited)
        {
            return;
        }

        IsLoading = Profiles.Count == 0;
        ListError = string.Empty;

        try
        {
            await LoadCollectionsAsync();

            var openId = SelectedProfile?.Id;
            var entities = await _profileService.GetAllProfilesAsync();

            Profiles.Clear();
            foreach (var entity in entities)
            {
                Profiles.Add(ProfileDisplayItem.From(entity));
            }

            SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == openId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load the workspace profiles");
            ListError = _localization.GetString("Workspace_LoadFailed");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadCollectionsAsync()
    {
        try
        {
            var entities = await _collectionService.GetAllCollectionsAsync();
            var byId = entities.ToDictionary(collection => collection.Id);

            Collections.Clear();
            foreach (var choice in entities
                         .Select(collection => new ProfileCollectionChoice(collection.Id, NameOf(collection, byId)))
                         .OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                choice.PropertyChanged += (_, _) => MarkEdited();
                Collections.Add(choice);
            }

            CollectionsNote = Collections.Count == 0 ? _localization.GetString("Workspace_NoCollections") : string.Empty;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load the collections for the workspace profiles");
            Collections.Clear();
            CollectionsNote = _localization.GetString("Workspace_CollectionsFailed");
        }
    }

    /// <summary>A collection's name after the names of the collections it is in.</summary>
    private static string NameOf(CollectionEntity collection, Dictionary<long, CollectionEntity> byId)
    {
        var names = new List<string> { collection.Name };
        var seen = new HashSet<long> { collection.Id };
        while (collection.ParentCollectionId is { } parentId
               && seen.Add(parentId)
               && byId.TryGetValue(parentId, out var parent))
        {
            names.Insert(0, parent.Name);
            collection = parent;
        }

        return string.Join(": ", names);
    }

    // --- Editing ---------------------------------------------------------------------

    partial void OnSelectedProfileChanged(ProfileDisplayItem? value)
    {
        EditName = value?.Name ?? string.Empty;
        EditDescription = value?.Description ?? string.Empty;
        EditModel = value?.Model ?? string.Empty;
        EditNotes = value?.Notes ?? string.Empty;
        EditIsDefault = value?.IsDefault ?? false;

        var chosen = SplitIds(value?.CollectionIds);
        foreach (var collection in Collections)
        {
            collection.IsChosen = chosen.Contains(collection.StoredId);
        }

        ErrorMessage = string.Empty;
        IsSaved = false;
        _isEdited = false;
    }

    partial void OnEditNameChanged(string value) => MarkEdited();

    partial void OnEditDescriptionChanged(string value) => MarkEdited();

    partial void OnEditModelChanged(string value) => MarkEdited();

    partial void OnEditNotesChanged(string value) => MarkEdited();

    partial void OnEditIsDefaultChanged(bool value) => MarkEdited();

    private void MarkEdited()
    {
        _isEdited = true;
        IsSaved = false;
    }

    private static string[] SplitIds(string? ids) =>
        ids?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    /// <summary>
    /// The checked collections, as they are stored. An entry that is not in the list (a collection
    /// that was deleted, or any of them while the list could not be read) is kept.
    /// </summary>
    private string? ChosenIds(string? storedIds)
    {
        var listed = Collections.Select(collection => collection.StoredId).ToHashSet();
        var ids = Collections
            .Where(collection => collection.IsChosen)
            .Select(collection => collection.StoredId)
            .Concat(SplitIds(storedIds).Where(id => !listed.Contains(id)));

        return NullIfBlank(string.Join(",", ids));
    }

    private static string? NullIfBlank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // --- Commands --------------------------------------------------------------------

    private bool CanCreateProfile() => !string.IsNullOrWhiteSpace(NewProfileName);

    /// <summary>Creates a profile and opens it.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateProfile))]
    private async Task CreateProfileAsync()
    {
        ListError = string.Empty;

        try
        {
            var entity = await _profileService.CreateProfileAsync(
                NewProfileName.Trim(), NullIfBlank(NewProfileDescription));

            NewProfileName = string.Empty;
            NewProfileDescription = string.Empty;
            Open(entity);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to create a workspace profile");
            ListError = _localization.GetString("Workspace_CreateFailed");
        }
    }

    private bool CanSaveProfile() => SelectedProfile is not null && !string.IsNullOrWhiteSpace(EditName);

    /// <summary>Stores the fields, the checked collections and the default mark.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveProfile))]
    private async Task SaveProfileAsync()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        // Read before the first await: another profile may be opened while this one is saved.
        var name = EditName.Trim();
        var description = NullIfBlank(EditDescription);
        var model = NullIfBlank(EditModel);
        var notes = NullIfBlank(EditNotes);
        var collectionIds = ChosenIds(profile.CollectionIds);
        var isDefault = EditIsDefault;

        ErrorMessage = string.Empty;
        IsSaved = false;
        _isEdited = false;

        try
        {
            var entity = await _profileService.GetProfileAsync(profile.Id);
            if (entity is null)
            {
                ErrorMessage = _localization.GetString("Workspace_ProfileMissing");
                return;
            }

            entity.Name = name;
            entity.Description = description;
            entity.ActiveModelId = model;
            entity.ActiveCollectionIds = collectionIds;
            entity.CustomSettings = notes;
            await _profileService.UpdateProfileAsync(entity);

            if (isDefault && !profile.IsDefault)
            {
                await _profileService.SetDefaultProfileAsync(profile.Id);
                foreach (var other in Profiles)
                {
                    other.IsDefault = ReferenceEquals(other, profile);
                }
            }
            else if (!isDefault && profile.IsDefault)
            {
                await _profileService.ClearDefaultProfileAsync(profile.Id);
                profile.IsDefault = false;
            }

            profile.ReadFrom(entity);
            IsSaved = ReferenceEquals(SelectedProfile, profile) && !_isEdited;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save workspace profile {ProfileId}", profile.Id);
            _isEdited = true;
            ErrorMessage = _localization.GetString("Workspace_SaveFailed");
        }
    }

    /// <summary>Copies the open profile, as it was last saved, and opens the copy.</summary>
    [RelayCommand]
    private async Task DuplicateProfileAsync()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        ErrorMessage = string.Empty;

        try
        {
            var copyName = _localization.GetString("Workspace_CopyName", profile.Name);
            Open(await _profileService.DuplicateProfileAsync(profile.Id, copyName));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to duplicate workspace profile {ProfileId}", profile.Id);
            ErrorMessage = _localization.GetString("Workspace_DuplicateFailed");
        }
    }

    /// <summary>Deletes the open profile once the user has confirmed it.</summary>
    [RelayCommand]
    private async Task DeleteProfileAsync()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        var confirmed = await new ConfirmationRequest(
            _localization.GetString("Workspace_DeleteConfirmTitle"),
            _localization.GetString("Workspace_DeleteConfirmMessage", profile.Name),
            _localization.GetString("Workspace_DeleteConfirmButton"),
            _localization.GetString("Workspace_ConfirmCancelButton")).IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed)
        {
            return;
        }

        ErrorMessage = string.Empty;

        try
        {
            await _profileService.DeleteProfileAsync(profile.Id);
            SelectedProfile = null;
            Profiles.Remove(profile);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete workspace profile {ProfileId}", profile.Id);
            ErrorMessage = _localization.GetString("Workspace_DeleteFailed");
        }
    }

    private void Open(WorkspaceProfileEntity entity)
    {
        var item = ProfileDisplayItem.From(entity);
        Profiles.Add(item);
        SelectedProfile = item;
    }
}

/// <summary>A profile as it is stored: a row of the list, and what the fields start from.</summary>
public sealed partial class ProfileDisplayItem : ObservableObject
{
    public long Id { get; private init; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string? _description;

    [ObservableProperty]
    private bool _isDefault;

    [ObservableProperty]
    private string _created = string.Empty;

    [ObservableProperty]
    private string _updated = string.Empty;

    public string? Model { get; private set; }

    /// <summary>The collections as they are stored: their ids, separated by commas.</summary>
    public string? CollectionIds { get; private set; }

    public string? Notes { get; private set; }

    public static ProfileDisplayItem From(WorkspaceProfileEntity entity)
    {
        var item = new ProfileDisplayItem { Id = entity.Id, IsDefault = entity.IsDefault };
        item.ReadFrom(entity);
        return item;
    }

    /// <summary>Takes over what was stored, except for the default mark, which is stored on its own.</summary>
    public void ReadFrom(WorkspaceProfileEntity entity)
    {
        Name = entity.Name;
        Description = entity.Description;
        Model = entity.ActiveModelId;
        CollectionIds = entity.ActiveCollectionIds;
        Notes = entity.CustomSettings;
        Created = FormatHelper.Date(entity.CreatedAt);
        Updated = FormatHelper.TimeAgoWithMonths(entity.UpdatedAt);
    }

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;
}

/// <summary>A collection the open profile may name.</summary>
public sealed partial class ProfileCollectionChoice(long id, string name) : ObservableObject
{
    /// <summary>The id as a profile stores it.</summary>
    public string StoredId { get; } = id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string Name { get; } = name;

    [ObservableProperty]
    private bool _isChosen;

    public override string ToString() => Name;
}
