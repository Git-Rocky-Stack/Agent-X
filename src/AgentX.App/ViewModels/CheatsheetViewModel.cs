using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Shortcuts;

namespace AgentX.App.ViewModels;

/// <summary>What a shortcut does, and every chord that does it.</summary>
public sealed record CheatsheetRow(string Label, IReadOnlyList<string> Chords);

/// <summary>Shortcuts that belong together.</summary>
/// <param name="Header">What the group is called.</param>
/// <param name="Rows">Its shortcuts, in the order they were registered.</param>
/// <param name="CurrentScopeLabel">"Current page" on the group of the page in view, otherwise empty.</param>
public sealed record CheatsheetGroup(string Header, IReadOnlyList<CheatsheetRow> Rows, string CurrentScopeLabel);

/// <summary>
/// The shortcuts that work right now: those of the page in view first, then the ones that work
/// everywhere. Chords that do the same thing share one row.
/// </summary>
public sealed class CheatsheetViewModel
{
    public CheatsheetViewModel(
        IShortcutRegistry registry,
        string? activeScopeName,
        ILocalizationService localization)
    {
        var available = string.IsNullOrWhiteSpace(activeScopeName)
            ? registry.All().Where(d => d.Scope.IsGlobal)
            : registry.ForScope(activeScopeName);
        var currentPage = localization.GetString("Cheatsheet_CurrentPage");

        Groups = available
            .GroupBy(d => d.Category ?? d.Scope.Name)
            .OrderBy(group => group.All(d => d.Scope.IsGlobal))
            .Select(group => new CheatsheetGroup(
                group.Key,
                group.GroupBy(d => d.Label)
                    .Select(row => new CheatsheetRow(row.Key, row.Select(d => d.DisplayChord).ToList()))
                    .ToList(),
                group.All(d => d.Scope.IsGlobal) ? string.Empty : currentPage))
            .ToList();
    }

    public IReadOnlyList<CheatsheetGroup> Groups { get; }
}
