using System.Collections.ObjectModel;
using AgentX.Core.Services.Shortcuts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

public enum JumpToItemKind
{
    Page,
    Document,
    Conversation,
}

public sealed record JumpToItem(
    string Id,
    string Label,
    string? Subtitle,
    JumpToItemKind Kind,
    Func<CancellationToken, Task> OpenAction)
{
    /// <summary>What a screen reader says for this row.</summary>
    public override string ToString() => Label;
}

/// <summary>Finds a page, a document or a conversation by name.</summary>
public partial class JumpToViewModel : ObservableObject
{
    /// <summary>More rows than anyone reads; everything stays findable by its name.</summary>
    public const int MaxShown = 100;

    private readonly Func<CancellationToken, Task<IReadOnlyList<JumpToItem>>> _loadCandidates;
    private IReadOnlyList<JumpToItem> _allCandidates = [];

    public JumpToViewModel(Func<CancellationToken, Task<IReadOnlyList<JumpToItem>>> loadCandidates)
    {
        _loadCandidates = loadCandidates;
    }

    [ObservableProperty] private string _query = string.Empty;

    /// <summary>Something was typed and nothing is called that.</summary>
    [ObservableProperty] private bool _hasNoMatch;

    public ObservableCollection<JumpToItem> Results { get; } = new();

    partial void OnQueryChanged(string value) => Refresh();

    public async Task LoadAsync(CancellationToken ct = default)
    {
        _allCandidates = await _loadCandidates(ct);
        Refresh();
    }

    public Task ExecuteAsync(JumpToItem item) => item.OpenAction(CancellationToken.None);

    private void Refresh()
    {
        // Without a name the pages come first, then the rest in the order it was loaded
        var ordered = string.IsNullOrWhiteSpace(Query)
            ? _allCandidates.OrderBy(c => c.Kind)
            : FuzzyMatcher.Rank(_allCandidates, c => c.Label, Query).Select(s => s.Item);

        Results.Clear();
        foreach (var result in ordered.Take(MaxShown))
        {
            Results.Add(result);
        }

        HasNoMatch = Results.Count == 0 && _allCandidates.Count > 0;
    }
}
