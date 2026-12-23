using System.Collections.ObjectModel;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// A drop-down of the user's collections. Its first entry stands for no particular one, so a choice
/// can always be taken back.
/// </summary>
public sealed partial class CollectionPicker : ObservableObject
{
    private readonly ICollectionService _collections;
    private readonly string _firstEntry;

    [ObservableProperty] private FilterOption<long?>? _selected;

    /// <param name="collections">Where the collections are stored.</param>
    /// <param name="firstEntry">What the entry for no particular collection is called, for example "All collections".</param>
    public CollectionPicker(ICollectionService collections, string firstEntry)
    {
        _collections = collections ?? throw new ArgumentNullException(nameof(collections));
        _firstEntry = firstEntry;
        Options = new(List(firstEntry, []));
        _selected = Options[0];
    }

    public ObservableCollection<FilterOption<long?>> Options { get; }

    /// <summary>The chosen collection, or null for no particular one.</summary>
    public long? SelectedId => Selected?.Value;

    /// <summary>Reads the collections again. The choice is kept while its collection still exists.</summary>
    public async Task LoadAsync()
    {
        IReadOnlyList<FilterOption<long?>> options;
        try
        {
            options = List(_firstEntry, await _collections.GetAllCollectionsAsync());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load the collections to choose from");
            return;
        }

        if (options.SequenceEqual(Options))
        {
            return;
        }

        // Emptying the list makes the drop-down let go of its choice.
        var chosen = SelectedId;
        Options.Clear();
        foreach (var option in options)
        {
            Options.Add(option);
        }

        Selected = Options.FirstOrDefault(option => option.Value == chosen) ?? Options[0];
    }

    /// <summary>The entries of a drop-down: <paramref name="firstEntry"/>, then every collection.</summary>
    public static IReadOnlyList<FilterOption<long?>> List(
        string firstEntry, IReadOnlyList<CollectionEntity> collections, bool withCounts = false) =>
    [
        new FilterOption<long?>(null, firstEntry),
        .. Named(collections).Select(entry => new FilterOption<long?>(
            entry.Collection.Id, entry.Name, withCounts ? entry.Collection.DocumentCount : null))
    ];

    /// <summary>
    /// The collections in the order of their names. A collection inside another is named after it
    /// ("Reactor Program: Inspection"), because two of them can be called the same.
    /// </summary>
    public static IReadOnlyList<(CollectionEntity Collection, string Name)> Named(IReadOnlyList<CollectionEntity> collections)
    {
        var byId = collections.ToDictionary(collection => collection.Id);
        return collections
            .Select(collection => (Collection: collection, Name: NameOf(collection, byId)))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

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
}
