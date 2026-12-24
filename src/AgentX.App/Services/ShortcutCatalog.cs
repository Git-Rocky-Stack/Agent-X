using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Shortcuts;

namespace AgentX.App.Services;

/// <param name="NavigateAsync">
/// Navigates to a page tag with an optional navigation parameter (an entity id or one
/// of <see cref="NavigationIntents"/>).
/// </param>
public sealed record ShortcutCatalogActions(
    Func<string, object?, CancellationToken, Task> NavigateAsync,
    Func<CancellationToken, Task> ShowCommandPaletteAsync,
    Func<CancellationToken, Task> ShowJumpToAsync,
    Func<CancellationToken, Task> ShowCheatsheetAsync);

/// <summary>
/// Seeds global keyboard shortcuts into the shared A2 registry. Their labels and categories are
/// what the Keyboard Shortcuts dialog lists, in the user's language.
/// </summary>
public sealed class ShortcutCatalog
{
    private readonly IShortcutRegistry _registry;
    private readonly ILocalizationService _localization;
    private bool _seeded;

    /// <summary>
    /// The registry id whose primary chord is the canonical keyboard route to a page.
    /// Surfaces that print a hint next to a page name (the command palette) read the
    /// chord from the registry through this map, so a remapped or removed shortcut
    /// can never leave a stale hint behind.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> PageShortcutIds =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Dashboard"] = "nav.dashboard",
            ["Chat"] = "nav.page2",
            ["AskFiles"] = "nav.page3",
            ["Search"] = "nav.search",
            ["KnowledgeVault"] = "nav.vault",
            ["Collections"] = "nav.page6",
            ["Workflows"] = "nav.workflows",
            ["ModelManager"] = "nav.page8",
            ["Settings"] = "nav.settings",
            ["Analytics"] = "nav.analytics",
            ["Operations"] = "nav.operations",
            ["WebImport"] = "nav.webimport",
            ["KnowledgeGraph"] = "nav.graph",
        };

    /// <summary>Same idea as <see cref="PageShortcutIds"/>, for palette actions.</summary>
    private static readonly IReadOnlyDictionary<string, string> ActionShortcutIds =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["NewConversation"] = "nav.chat",
        };

    public ShortcutCatalog(IShortcutRegistry registry, ILocalizationService localization)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
    }

    public void SeedDefaults(ShortcutCatalogActions actions)
    {
        if (actions is null) throw new ArgumentNullException(nameof(actions));
        if (_seeded) return;

        _seeded = true;

        // Chords that do the same thing carry the same label: the shortcut list shows them in one row
        var commands = _localization.GetString("Shortcut_CategoryCommands");
        var palette = _localization.GetString("Shortcut_CommandPalette");
        var shortcuts = _localization.GetString("Shortcut_KeyboardShortcuts");
        Global("cmd.palette", palette, KeyModifiers.Ctrl, VirtualKeyCode.K, actions.ShowCommandPaletteAsync, commands);
        Global("cmd.palette.alt", palette, KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.P, actions.ShowCommandPaletteAsync, commands);
        Global("help.jump", _localization.GetString("Shortcut_JumpTo"), KeyModifiers.Ctrl, VirtualKeyCode.P, actions.ShowJumpToAsync, commands);

        // Labelled "New Conversation", so it starts one rather than landing on whatever
        // thread was last open.
        Global("nav.chat", _localization.GetString("Shortcut_NewConversation"), KeyModifiers.Ctrl, VirtualKeyCode.N, Navigate(actions, "Chat", NavigationIntents.NewConversation), commands);
        Global("help.cheatsheet", shortcuts, KeyModifiers.None, VirtualKeyCode.F1, actions.ShowCheatsheetAsync, commands);
        Global("help.shortcuts", shortcuts, KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.Oem2, actions.ShowCheatsheetAsync, commands);

        var pages = _localization.GetString("Shortcut_CategoryPages");
        string[] numbered =
        [
            "Dashboard", "Chat", "AskFiles", "Search", "KnowledgeVault", "Collections", "Workflows", "ModelManager", "Settings"
        ];
        for (var i = 0; i < numbered.Length; i++)
        {
            Page($"nav.page{i + 1}", numbered[i], KeyModifiers.Ctrl, VirtualKeyCode.D1 + i);
        }

        Page("nav.dashboard", "Dashboard", KeyModifiers.Ctrl, VirtualKeyCode.D);
        Page("nav.search", "Search", KeyModifiers.Ctrl, VirtualKeyCode.F);
        Page("nav.search.alt", "Search", KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.F);
        Page("nav.vault", "KnowledgeVault", KeyModifiers.Ctrl, VirtualKeyCode.I);
        Page("nav.workflows", "Workflows", KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.W);
        Page("nav.settings", "Settings", KeyModifiers.Ctrl, VirtualKeyCode.OemComma);
        Page("nav.operations", "Operations", KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.O);
        Page("nav.analytics", "Analytics", KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.A);
        Page("nav.webimport", "WebImport", KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.E);
        Page("nav.graph", "KnowledgeGraph", KeyModifiers.Ctrl, VirtualKeyCode.G);

        void Page(string id, string tag, KeyModifiers modifiers, VirtualKeyCode key) =>
            Global(id, PageName(tag), modifiers, key, Navigate(actions, tag), pages);
    }

    /// <summary>
    /// The name the rail gives a page.
    /// </summary>
    private string PageName(string pageTag) => pageTag switch
    {
        "Dashboard" => _localization.GetString("Shortcut_Dashboard"),
        "Chat" => _localization.GetString("Shortcut_PageChat"),
        "AskFiles" => _localization.GetString("Shortcut_PageAskFiles"),
        "Search" => _localization.GetString("Shortcut_SemanticSearch"),
        "KnowledgeVault" => _localization.GetString("Shortcut_KnowledgeVault"),
        "Collections" => _localization.GetString("Shortcut_PageCollections"),
        "Workflows" => _localization.GetString("Shortcut_Workflows"),
        "ModelManager" => _localization.GetString("Shortcut_PageModelManager"),
        "Settings" => _localization.GetString("Shortcut_Settings"),
        "Operations" => _localization.GetString("Shortcut_Operations"),
        "Analytics" => _localization.GetString("Shortcut_Analytics"),
        "WebImport" => _localization.GetString("Shortcut_WebImport"),
        "KnowledgeGraph" => _localization.GetString("Shortcut_KnowledgeGraph"),
        _ => pageTag
    };

    /// <summary>
    /// Display chord for the canonical shortcut that opens <paramref name="pageTag"/>,
    /// or null when the page has none. Read from the live registry, never from a literal.
    /// </summary>
    public string? PageChordDisplay(string pageTag) =>
        PageShortcutIds.TryGetValue(pageTag, out var id) ? ChordDisplay(id) : null;

    /// <summary>Display chord for a palette action id, or null when it has none.</summary>
    public string? ActionChordDisplay(string actionId) =>
        ActionShortcutIds.TryGetValue(actionId, out var id) ? ChordDisplay(id) : null;

    private string? ChordDisplay(string shortcutId) =>
        _registry.All().FirstOrDefault(d => d.Id == shortcutId)?.PrimaryKey.Display;

    private static Func<CancellationToken, Task> Navigate(
        ShortcutCatalogActions actions, string pageTag, object? parameter = null)
        => ct => actions.NavigateAsync(pageTag, parameter, ct);

    private void Global(
        string id,
        string label,
        KeyModifiers modifiers,
        VirtualKeyCode key,
        Func<CancellationToken, Task> handler,
        string category)
    {
        _registry.Register(new AgentX.Core.Services.Shortcuts.ShortcutDescriptor(
            id,
            label,
            ShortcutScope.Global,
            new[] { new KeyChord(modifiers, key) },
            handler,
            category));
    }
}
