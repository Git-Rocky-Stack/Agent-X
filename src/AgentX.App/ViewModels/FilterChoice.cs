using AgentX.App.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

/// <summary>
/// One entry of the list on a side plate that says what the page shows: the value the page filters
/// by, the name shown for it in the user's language, and how many items it stands for.
/// </summary>
public sealed partial class FilterChoice(string value, string label) : ObservableObject
{
    public string Value { get; } = value;

    public string Label { get; } = label;

    /// <summary>True for the entry the page is showing.</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>How many items there are; null until they were counted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(SpokenName))]
    private int? _count;

    public string CountText => Count is { } count ? Figures.Grouped(count) : string.Empty;

    public string SpokenName => Count is null ? Label : $"{Label}: {CountText}";

    public override string ToString() => Label;
}
