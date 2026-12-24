using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Workspace;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The drop-down of what to look in: every document, the collections of the workspace profile in
/// use, or one collection. It starts out on the profile's, and the user can choose otherwise.
/// </summary>
public sealed class ScopePicker : FilterPicker<CollectionSet>
{
    private readonly ICollectionService _collections;
    private readonly IActiveProfileService _activeProfile;
    private readonly ILocalizationService _localization;
    private readonly bool _withCounts;

    private IReadOnlyList<(CollectionEntity Collection, string Name)> _known = [];
    private ProfileInUse? _profile;
    private FilterOption<CollectionSet>? _profileEntry;

    /// <param name="withCounts">Whether a collection's entry says how many documents it holds.</param>
    public ScopePicker(
        ICollectionService collections,
        IActiveProfileService activeProfile,
        ILocalizationService localization,
        bool withCounts = false)
        : base(localization.GetString("Collections_All"))
    {
        _collections = collections ?? throw new ArgumentNullException(nameof(collections));
        _activeProfile = activeProfile ?? throw new ArgumentNullException(nameof(activeProfile));
        _localization = localization;
        _withCounts = withCounts;
    }

    /// <summary>The collections to look in, or null for every document.</summary>
    public CollectionSet? Collections => Selected?.Value;

    /// <summary>
    /// Reads the collections and the profile in use again. The choice is kept while its collections
    /// exist, until another profile is used.
    /// </summary>
    public async Task LoadAsync()
    {
        try
        {
            _known = CollectionPicker.Named(await _collections.GetAllCollectionsAsync());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load the collections to look in");
            return;
        }

        var profile = _activeProfile.Current;
        var isAnother = profile?.Id != _profile?.Id || !Equals(profile?.Collections, _profile?.Collections);
        var chosen = Selected is { } selected && !(isAnother && selected == _profileEntry) ? selected.Value : null;

        _profile = profile;
        _profileEntry = StillThere(profile?.Collections) is { } named
            ? new FilterOption<CollectionSet>(named, _localization.GetString("Collections_OfProfile", profile!.Name))
            : null;

        Show(isAnother && _profileEntry is not null ? _profileEntry.Value : chosen);
    }

    /// <summary>
    /// Chooses what a saved search looked in. Collections deleted since are left out, and when none
    /// is left every document is looked in.
    /// </summary>
    public void Choose(CollectionSet? collections) => Show(collections);

    /// <summary>What a set of collections is called: their names. Empty when none of them exists.</summary>
    public string NameOf(CollectionSet? collections) =>
        string.Join(", ", _known
            .Where(entry => collections?.Ids.Contains(entry.Collection.Id) == true)
            .Select(entry => entry.Name));

    private void Show(CollectionSet? wanted)
    {
        var chosen = StillThere(wanted);
        List<FilterOption<CollectionSet>> entries = [];
        if (_profileEntry is not null)
        {
            entries.Add(_profileEntry);
        }

        entries.AddRange(_known.Select(entry => new FilterOption<CollectionSet>(
            CollectionSet.Of(entry.Collection.Id), entry.Name, _withCounts ? entry.Collection.DocumentCount : null)));

        if (chosen is not null && !entries.Exists(entry => chosen.Equals(entry.Value)))
        {
            // A saved search in the collections of a profile that is not in use
            entries.Insert(0, new FilterOption<CollectionSet>(chosen, NameOf(chosen)));
        }

        Offer(entries);
        Selected = Options.First(option => Equals(option.Value, chosen));
    }

    private CollectionSet? StillThere(CollectionSet? collections) =>
        collections is null
            ? null
            : CollectionSet.Of(collections.Ids.Where(id => _known.Any(entry => entry.Collection.Id == id)));
}
