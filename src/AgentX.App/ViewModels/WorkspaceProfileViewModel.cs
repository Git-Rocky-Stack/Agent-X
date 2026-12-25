using System.Collections.ObjectModel;
using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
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
/// The Workspace Profiles page: a list of profiles and the one that is open. A profile holds the
/// model and the collections of one piece of work, and notes for the user. Opening one changes
/// nothing in the app; using it does (<see cref="IActiveProfileService"/>).
/// </summary>
public partial class WorkspaceProfileViewModel : ObservableObject
{
    private readonly IWorkspaceProfileService _profileService;
    private readonly IActiveProfileService _activeProfile;
    private readonly ICollectionService _collectionService;
    private readonly IModelManager _modelManager;
    private readonly IAiService _aiService;
    private readonly ILocalizationService _localization;

    /// <summary>The models a profile can ask for; null until they have been read.</summary>
    private IReadOnlyList<AiModel>? _installedModels;

    /// <summary>Whether the fields are being filled from a profile, and not by the user.</summary>
    private bool _isFilling;

    public WorkspaceProfileViewModel(
        IWorkspaceProfileService profileService,
        IActiveProfileService activeProfile,
        ICollectionService collectionService,
        IModelManager modelManager,
        IAiService aiService,
        ILocalizationService localization)
    {
        _profileService = profileService;
        _activeProfile = activeProfile;
        _collectionService = collectionService;
        _modelManager = modelManager;
        _aiService = aiService;
        _localization = localization;
        Model = new FilterPicker<string>(localization.GetString("Workspace_ModelFromSettings"));
        Model.PropertyChanged += (_, _) => OnModelChosen();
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
    [NotifyCanExecuteChangedFor(nameof(UseProfileCommand))]
    private ProfileDisplayItem? _selectedProfile;

    [ObservableProperty]
    private string _editName = string.Empty;

    [ObservableProperty]
    private string _editDescription = string.Empty;

    [ObservableProperty]
    private string _editNotes = string.Empty;

    [ObservableProperty]
    private bool _editIsDefault;

    /// <summary>The model the open profile asks for, after the entry that leaves it to Settings.</summary>
    public FilterPicker<string> Model { get; }

    /// <summary>Why the chosen model does not answer, or that the models were not read. Empty otherwise.</summary>
    [ObservableProperty]
    private string _modelNote = string.Empty;

    /// <summary>Which model answers while the open profile is in use.</summary>
    [ObservableProperty]
    private string _modelInUse = string.Empty;

    /// <summary>What the questions look in while the open profile is in use.</summary>
    [ObservableProperty]
    private string _scopeInUse = string.Empty;

    /// <summary>Every collection, checked when it belongs to the open profile.</summary>
    public ObservableCollection<ProfileCollectionChoice> Collections { get; } = [];

    /// <summary>What stands in place of the collections: that there are none, or that they were not read.</summary>
    [ObservableProperty]
    private string _collectionsNote = string.Empty;

    /// <summary>Why the open profile was not saved, used, copied or deleted, or empty.</summary>
    [ObservableProperty]
    private string _errorMessage = string.Empty;

    /// <summary>Whether the profile stands as it was last saved here.</summary>
    [ObservableProperty]
    private bool _isSaved;

    /// <summary>Asks the user before a profile is deleted. Set by the page.</summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    // --- Loading ---------------------------------------------------------------------

    /// <summary>
    /// Reads the profiles, the collections and the models. The page calls this each time it is shown;
    /// changes that are not saved yet stay as they are.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (!Profiles.Any(profile => profile.HasUnsavedEdits))
        {
            await LoadProfilesAsync();
        }

        ShowInUse();

        // Last, because a provider that is not running takes a while to say so
        await LoadModelsAsync();
    }

    private async Task LoadProfilesAsync()
    {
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

    private async Task LoadModelsAsync()
    {
        try
        {
            var models = await _modelManager.GetInstalledModelsAsync();
            _installedModels = models.Where(model => !model.IsForEmbeddings).ToList();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load the models for the workspace profiles");
            _installedModels = null;
        }

        _isFilling = true;
        ShowModel(Model.Selected?.Value);
        _isFilling = false;
        ModelNote = _installedModels is null
            ? _localization.GetString("Workspace_ModelsFailed", ProviderStatusText.CheckHint(_localization, _aiService))
            : MissingModelNote();
    }

    // --- The profile in use ----------------------------------------------------------

    /// <summary>Marks the profile in use, and says what follows from it when it is the open one.</summary>
    private void ShowInUse()
    {
        var inUse = _activeProfile.Current;
        foreach (var profile in Profiles)
        {
            profile.IsInUse = profile.Id == inUse?.Id;
        }

        ModelInUse = string.IsNullOrEmpty(_aiService.ActiveModelId)
            ? string.Empty
            : _localization.GetString("Workspace_InUseModel", _aiService.ActiveModelId);

        var named = Collections
            .Where(collection => inUse?.Collections?.Ids.Contains(collection.Id) == true)
            .Select(collection => collection.Name)
            .ToList();
        ScopeInUse = named.Count > 0
            ? _localization.GetString("Workspace_InUseCollections", string.Join(", ", named))
            : _localization.GetString("Workspace_InUseEverything");

        UseProfileCommand.NotifyCanExecuteChanged();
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
        ShowModel(fields.Model);
        EditNotes = fields.Notes ?? string.Empty;
        EditIsDefault = fields.IsDefault;

        var chosen = ProfileFields.SplitIds(fields.CollectionIds);
        foreach (var collection in Collections)
        {
            collection.IsChosen = chosen.Contains(collection.StoredId);
        }

        _isFilling = false;
        ErrorMessage = string.Empty;
        ModelNote = MissingModelNote();
        NoteEdits();
    }

    /// <summary>Offers the models, and chooses <paramref name="id"/> even when it is not one of them.</summary>
    private void ShowModel(string? id)
    {
        var entries = (_installedModels ?? []).Select(model => new FilterOption<string>(model.Id, model.Name)).ToList();
        var chosen = entries.Find(entry => AiModel.IsSameName(entry.Value!, id));
        if (id is not null && chosen is null)
        {
            chosen = new FilterOption<string>(id, id);
            entries.Insert(0, chosen);
        }

        Model.Offer(entries);
        Model.Selected = chosen ?? Model.Options[0];
    }

    private void OnModelChosen()
    {
        // The drop-down lets go of its choice while its entries are replaced
        if (!_isFilling && Model.Selected is not null)
        {
            ModelNote = MissingModelNote();
            NoteEdits();
        }
    }

    /// <summary>Says that the chosen model does not answer because the provider does not have it.</summary>
    private string MissingModelNote()
    {
        if (_installedModels is not { } models
            || Model.Selected?.Value is not { } id
            || models.Any(model => model.IsNamed(id)))
        {
            return string.Empty;
        }

        var (providerId, displayName) = ProviderStatusText.IdentityOf(_aiService);
        return _localization.GetString(
            "Workspace_ModelMissing", ProviderStatusText.NameOf(_localization, providerId, displayName));
    }

    partial void OnEditNameChanged(string value) => NoteEdits();

    partial void OnEditDescriptionChanged(string value) => NoteEdits();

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
        UseProfileCommand.NotifyCanExecuteChanged();
    }

    /// <summary>What the fields hold, in the form it is compared and stored.</summary>
    private ProfileFields CurrentFields(ProfileDisplayItem profile) => new(
        EditName.Trim(),
        NullIfBlank(EditDescription),
        ChosenModel(profile.Stored.Model),
        NullIfBlank(EditNotes),
        ChosenIds(profile.Stored.CollectionIds),
        EditIsDefault);

    /// <summary>The chosen model. One that is stored without its tag ("llama3.2") stays that way.</summary>
    private string? ChosenModel(string? stored)
    {
        var id = Model.Selected?.Value;
        return id is not null && AiModel.IsSameName(id, stored) ? stored : id;
    }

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
            return;
        }

        await ChangeUseAsync(_activeProfile.RefreshAsync, _localization.GetString("Workspace_UseFailed"));
    }

    private bool CanUseProfile() =>
        SelectedProfile is { IsInUse: false, Unsaved: null or { Name.Length: > 0 } };

    /// <summary>Puts the open profile into use, with the changes made here.</summary>
    [RelayCommand(CanExecute = nameof(CanUseProfile))]
    private async Task UseProfileAsync()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        if (profile.HasUnsavedEdits)
        {
            await SaveProfileAsync();
            if (ErrorMessage.Length > 0)
            {
                return;
            }
        }

        await ChangeUseAsync(() => _activeProfile.UseAsync(profile.Id), _localization.GetString("Workspace_UseFailed"));
    }

    /// <summary>Uses no profile: the model from Settings answers, and questions look in every document.</summary>
    [RelayCommand]
    private Task StopProfileAsync() => ChangeUseAsync(_activeProfile.StopAsync, _localization.GetString("Workspace_StopFailed"));

    private async Task ChangeUseAsync(Func<Task> change, string failure)
    {
        ErrorMessage = string.Empty;

        try
        {
            await change();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to change the workspace profile in use");
            ErrorMessage = failure;
        }

        ShowInUse();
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
            return;
        }

        await ChangeUseAsync(_activeProfile.RefreshAsync, _localization.GetString("Workspace_StopFailed"));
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

    /// <summary>Whether the profile is put into use when the app starts.</summary>
    [ObservableProperty]
    private bool _isDefault;

    [ObservableProperty]
    private bool _isInUse;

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
    public long Id { get; } = id;

    /// <summary>The id as a profile stores it.</summary>
    public string StoredId { get; } = id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string Name { get; } = name;

    [ObservableProperty]
    private bool _isChosen;

    public override string ToString() => Name;
}
