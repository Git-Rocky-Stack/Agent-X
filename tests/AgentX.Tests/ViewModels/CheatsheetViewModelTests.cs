using System.Linq;
using System.Threading.Tasks;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Shortcuts;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.ViewModels;

public class CheatsheetViewModelTests
{
    [Fact]
    public void The_shortcuts_of_the_page_in_view_come_first()
    {
        var registry = new ShortcutRegistry();
        registry.Register(Descriptor("cmd.open", "Open", ShortcutScope.Global, VirtualKeyCode.O, KeyModifiers.Ctrl, "Commands"));
        registry.Register(Descriptor("nav.settings", "Settings", ShortcutScope.Global, VirtualKeyCode.OemComma, KeyModifiers.Ctrl, "All pages"));
        registry.Register(Descriptor("docs.refresh", "Refresh", new ShortcutScope("DocumentsPage"), VirtualKeyCode.F5, KeyModifiers.None, "Documents"));
        registry.Register(Descriptor("chat.new", "New Conversation", new ShortcutScope("ChatPage"), VirtualKeyCode.N, KeyModifiers.Ctrl, "Chat"));

        var sut = new CheatsheetViewModel(registry, "DocumentsPage", ReswLocalization.For());

        sut.Groups.Select(g => (g.Header, g.CurrentScopeLabel)).Should().Equal(
            ("Documents", "Current page"),
            ("Commands", ""),
            ("All pages", ""));
    }

    [Fact]
    public void Chords_that_do_the_same_thing_share_a_row()
    {
        // The list named Command Palette and Semantic Search twice, one row under the other
        var registry = new ShortcutRegistry();
        registry.Register(Descriptor("search", "Search", ShortcutScope.Global, VirtualKeyCode.F, KeyModifiers.Ctrl, "Pages"));
        registry.Register(Descriptor("graph", "Graph", ShortcutScope.Global, VirtualKeyCode.G, KeyModifiers.Ctrl, "Pages"));
        registry.Register(Descriptor("search.alt", "Search", ShortcutScope.Global, VirtualKeyCode.F, KeyModifiers.Ctrl | KeyModifiers.Shift, "Pages"));

        var rows = new CheatsheetViewModel(registry, null, ReswLocalization.For()).Groups.Single().Rows;

        rows.Select(row => row.Label).Should().Equal("Search", "Graph");
        rows[0].Chords.Should().Equal("Ctrl+F", "Ctrl+Shift+F");
    }

    [Fact]
    public void Marks_the_current_page_group_in_the_users_language()
    {
        var registry = new ShortcutRegistry();
        registry.Register(Descriptor("docs.refresh", "Refresh", new ShortcutScope("DocumentsPage"), VirtualKeyCode.F5, KeyModifiers.None, "Documents"));

        var sut = new CheatsheetViewModel(registry, "DocumentsPage", ReswLocalization.For("de"));

        sut.Groups.Single().CurrentScopeLabel.Should().Be("Aktuelle Seite");
    }

    private static ShortcutDescriptor Descriptor(
        string id,
        string label,
        ShortcutScope scope,
        VirtualKeyCode key,
        KeyModifiers modifiers,
        string? category = null)
    {
        return new ShortcutDescriptor(
            id,
            label,
            scope,
            new[] { new KeyChord(modifiers, key) },
            _ => Task.CompletedTask,
            category);
    }
}
