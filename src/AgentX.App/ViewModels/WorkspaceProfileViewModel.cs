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

    /// <summary>Whether the fields are being filled from a profile, and not by the user.</summary>
    private bool _isFilling;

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
    private ProfileDisplayItem? _selectedProfile;

    [ObservableProperty]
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
        if (Profiles.Any(profile => profile.HasUnsavedEdits))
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

            Collections.Clear();
            foreach (var (collection, name) in CollectionPicker.Named(entities))
            {
                var choice = new ProfileCollectionChoice(collection.Id, name);
                choice.PropertyChanged += (_, _) => NoteEdits();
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

    // --- Editing ---------------------------------------------------------------------

    /// <summary>
    /// Fills the fields. Changes that were not saved are kept with their profile, so opening another
    /// one in between loses nothing.
    /// </summary>
    partial void OnSelectedProfileChanged(ProfileDisplayItem? value)
    {
        var fields = value?.Unsaved ?? value?.Stored ?? ProfileFields.None;

        _isFilling = true;
        EditName = fields.Name;
        EditDescription = fields.Description ?? string.Empty;
        EditModel = fields.Model ?? string.Empty;
        EditNotes = fields.Notes ?? string.Empty;
        EditIsDefault = fields.IsDefault;

        var chosen = ProfileFields.SplitIds(fields.CollectionIds);
        foreach (var collection in Collections)
        {
            collection.IsChosen = chosen.Contains(collection.StoredId);
        }

        _isFilling = false;
        ErrorMessage = string.Empty;
        NoteEdits();
    }

    partial void OnEditNameChanged(string value) => NoteEdits();

    partial void OnEditDescriptionChanged(string value) => NoteEdits();

    partial void OnEditModelChanged(string value) => NoteEdits();

    partial void OnEditNotesChanged(string value) => NoteEdits();

    partial void OnEditIsDefaultChanged(bool value) => NoteEdits();

    private void NoteEdits()
    {
        if (_isFilling)
        {
            return;
        }

        if (SelectedProfile is { } profile)
        {
            profile.Unsaved = CurrentFields(profile) is var fields && fields != profile.Stored ? fields : null;
        }

        IsSaved = false;
        SaveProfileCommand.NotifyCanExecuteChanged();
    }

    /// <summary>What the fields hold, in the form it is compared and stored.</summary>
    private ProfileFields CurrentFields(ProfileDisplayItem profile) => new(
        EditName.Trim(),
        NullIfBlank(EditDescription),
        NullIfBlank(EditModel),
        NullIfBlank(EditNotes),
        ChosenIds(profile.Stored.CollectionIds),
        EditIsDefault);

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
            .Concat(ProfileFields.SplitIds(storedIds).Where(id => !listed.Contains(id)));

        return ProfileFields.JoinIds(ids);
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

    private bool CanSaveProfile() => SelectedProfile?.Unsaved is { Name.Length: > 0 };

    /// <summary>Stores the fields, the checked collections and the default mark.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveProfile))]
    private async Task SaveProfileAsync()
    {
        // Read before the first await: another profile may be opened while this one is saved.
        if (SelectedProfile is not { Unsaved: { } fields } profile)
        {
            return;
        }

        ErrorMessage = string.Empty;
        IsSaved = false;

        try
        {
            var entity = await _profileService.GetProfileAsync(profile.Id);
            if (entity is null)
            {
                ErrorMessage = _localization.GetString("Workspace_ProfileMissing");
                return;
            }

            entity.Name = fields.Name;
            entity.Description = fields.Description;
            entity.ActiveModelId = fields.Model;
            entity.ActiveCollectionIds = fields.CollectionIds;
            entity.CustomSettings = fields.Notes;
            await _profileService.UpdateProfileAsync(entity);

            if (fields.IsDefault && !profile.IsDefault)
            {
                await _profileService.SetDefaultProfileAsync(profile.Id);
                foreach (var other in Profiles)
                {
                    other.IsDefault = ReferenceEquals(other, profile);
                }
            }
            else if (!fields.IsDefault && profile.IsDefault)
            {
                await _profileService.ClearDefaultProfileAsync(profile.Id);
                profile.IsDefault = false;
            }

            profile.ReadFrom(entity);
            if (profile.Unsaved == fields)
            {
                profile.Unsaved = null;
            }

            SaveProfileCommand.NotifyCanExecuteChanged();
            IsSaved = ReferenceEquals(SelectedProfile, profile) && !profile.HasUnsavedEdits;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save workspace profile {ProfileId}", profile.Id);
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

    /// <summary>What the user changed and has not saved, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedEdits))]
    private ProfileFields? _unsaved;

    private string? _model;
    private string? _collectionIds;
    private string? _notes;

    public bool HasUnsavedEdits => Unsaved is not null;

    /// <summary>What the profile holds in the database.</summary>
    public ProfileFields Stored => new(Name, Description, _model, _notes, _collectionIds, IsDefault);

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
        _model = entity.ActiveModelId;
        _collectionIds = ProfileFields.JoinIds(ProfileFields.SplitIds(entity.ActiveCollectionIds));
        _notes = entity.CustomSettings;
        Created = FormatHelper.Date(entity.CreatedAt);
        Updated = FormatHelper.TimeAgoWithMonths(entity.UpdatedAt);
    }

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;
}

/// <summary>Everything the user can change about a profile.</summary>
/// <param name="CollectionIds">The ids of its collections, sorted and separated by commas.</param>
public sealed record ProfileFields(
    string Name, string? Description, string? Model, string? Notes, string? CollectionIds, bool IsDefault)
{
    public static ProfileFields None { get; } = new(string.Empty, null, null, null, null, false);

    public static string[] SplitIds(string? ids) =>
        ids?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    /// <summary>In one order, so that the same collections always compare as equal.</summary>
    public static string? JoinIds(IEnumerable<string> ids)
    {
        var joined = string.Join(',', ids.Order(StringComparer.Ordinal));
        return joined.Length > 0 ? joined : null;
    }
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
