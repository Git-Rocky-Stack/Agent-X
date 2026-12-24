using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.App.Views.Dialogs;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App;

public sealed partial class MainWindow
{
    private async Task ShowCommandPaletteAsync()
    {
        var dialog = new CommandPaletteDialog(new CommandPaletteViewModel(ListPaletteEntries()));
        await dialog.ShowOverAsync(Content.XamlRoot);
    }

    /// <summary>
    /// What the palette offers: the rail's pages under the rail's own names and headings, so that the
    /// two cannot drift apart, then three actions, then the shortcuts of the page on screen.
    /// </summary>
    private List<PaletteEntry> ListPaletteEntries()
    {
        var catalog = App.GetService<ShortcutCatalog>();
        var localization = App.GetService<ILocalizationService>();
        var entries = new List<PaletteEntry>();

        void AddPage(NavigationViewItem item, string group)
        {
            if (item.Tag is not string tag || string.IsNullOrEmpty(tag)) return;

            entries.Add(new PaletteEntry(
                item.Content?.ToString() ?? tag,
                group,
                catalog.PageChordDisplay(tag),
                () =>
                {
                    _navigationService.NavigateToPage(tag);
                    return Task.CompletedTask;
                }));
        }

        var heading = string.Empty;
        foreach (var entry in NavView.MenuItems)
        {
            if (entry is NavigationViewItemHeader header) heading = header.Content?.ToString() ?? string.Empty;
            if (entry is NavigationViewItem item) AddPage(item, heading);
        }

        // Settings stands at the foot of the rail to be in reach; it belongs to the system pages
        var system = NavSystemHeader.Content?.ToString() ?? string.Empty;
        foreach (var item in NavView.FooterMenuItems.OfType<NavigationViewItem>()) AddPage(item, system);

        var actions = localization.GetString("Palette_Actions");
        void AddAction(string id, string name) =>
            entries.Add(new PaletteEntry(name, actions, catalog.ActionChordDisplay(id), () =>
            {
                _navigationService.ExecuteAction(id);
                return Task.CompletedTask;
            }));

        AddAction("NewConversation", localization.GetString("Palette_NewConversation"));
        AddAction("ImportFiles", localization.GetString("Palette_ImportFiles"));
        AddAction("ToggleTheme", localization.GetString("Palette_ToggleTheme"));

        if (ContentFrame.CurrentSourcePageType?.Name is { } page)
        {
            var onThisPage = localization.GetString("Palette_OnThisPage");
            entries.AddRange(_shortcutRegistry.ForScope(page)
                .Where(shortcut => !shortcut.Scope.IsGlobal)
                .OrderBy(shortcut => shortcut.Label, StringComparer.CurrentCulture)
                .Select(shortcut => new PaletteEntry(
                    shortcut.Label, onThisPage, shortcut.DisplayChord, () => shortcut.Handler(CancellationToken.None))));
        }

        return entries;
    }
}
