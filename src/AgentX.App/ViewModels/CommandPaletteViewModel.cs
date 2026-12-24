using AgentX.Core.Services.Shortcuts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

/// <summary>One thing the palette can open or do.</summary>
/// <param name="Name">What it is called, in the user's language.</param>
/// <param name="Group">The heading it stands under.</param>
/// <param name="Keys">The keys that do the same, or null.</param>
/// <param name="RunAsync">What choosing it does.</param>
public sealed record PaletteEntry(string Name, string Group, string? Keys, Func<Task> RunAsync)
{
    /// <summary>What a screen reader says for this row.</summary>
    public override string ToString() => Name;
}

/// <summary>The entries under one heading.</summary>
public sealed class PaletteGroup(string name, IEnumerable<PaletteEntry> entries) : List<PaletteEntry>(entries)
{
    public string Name { get; } = name;

    public override string ToString() => Name;
}

/// <summary>Finds a page or an action by a few letters of its name.</summary>
public partial class CommandPaletteViewModel : ObservableObject
{
    private readonly IReadOnlyList<PaletteEntry> _entries;

    /// <param name="entries">Everything the palette offers, in the order it is shown.</param>
    public CommandPaletteViewModel(IReadOnlyList<PaletteEntry> entries)
    {
        _entries = entries;
        _groups = Grouped(entries);
    }

    [ObservableProperty] private string _query = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoMatch))]
    private IReadOnlyList<PaletteGroup> _groups;

    /// <summary>Something was typed and nothing is called that.</summary>
    public bool HasNoMatch => Groups.Count == 0;

    partial void OnQueryChanged(string value) =>
        Groups = Grouped(string.IsNullOrWhiteSpace(value)
            ? _entries
            : FuzzyMatcher.Rank(_entries, entry => entry.Name, value.Trim()).Select(match => match.Item));

    /// <summary>
    /// Groups stand in the order of their first entry, so once something is typed the best match is
    /// the first row and Enter opens it.
    /// </summary>
    private static List<PaletteGroup> Grouped(IEnumerable<PaletteEntry> entries) =>
        entries.GroupBy(entry => entry.Group).Select(group => new PaletteGroup(group.Key, group)).ToList();
}
