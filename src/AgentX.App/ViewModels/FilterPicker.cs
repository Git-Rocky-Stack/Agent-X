using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

/// <summary>
/// A drop-down whose first entry stands for no particular one, so a choice can always be taken
/// back.
/// </summary>
public partial class FilterPicker<T> : ObservableObject
{
    private readonly FilterOption<T> _none;

    [ObservableProperty] private FilterOption<T>? _selected;

    /// <param name="firstEntry">What the entry for no particular one is called, for example "All collections".</param>
    public FilterPicker(string firstEntry)
    {
        _none = new FilterOption<T>(default, firstEntry);
        Options = [_none];
        _selected = _none;
    }

    public ObservableCollection<FilterOption<T>> Options { get; }

    /// <summary>
    /// Puts <paramref name="entries"/> below the first entry. The choice is kept while its entry is
    /// still among them.
    /// </summary>
    public void Offer(IEnumerable<FilterOption<T>> entries)
    {
        FilterOption<T>[] options = [_none, .. entries];
        if (options.SequenceEqual(Options))
        {
            return;
        }

        // Emptying the list makes the drop-down let go of its choice.
        var chosen = Selected is null ? default : Selected.Value;
        Options.Clear();
        foreach (var option in options)
        {
            Options.Add(option);
        }

        Selected = Options.FirstOrDefault(option => EqualityComparer<T>.Default.Equals(option.Value, chosen)) ?? _none;
    }
}
