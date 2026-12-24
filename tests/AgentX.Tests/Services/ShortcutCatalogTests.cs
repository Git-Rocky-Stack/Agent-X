using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AgentX.App.Services;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Shortcuts;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.Services;

public class ShortcutCatalogTests
{
    [Fact]
    public void SeedDefaults_registers_global_shortcuts_from_legacy_catalog()
    {
        var registry = new ShortcutRegistry();
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());

        catalog.SeedDefaults(NoopActions());

        var ids = registry.All().Select(s => s.Id);
        ids.Should().Contain(new[]
        {
            "cmd.palette",
            "nav.chat",
            "nav.vault",
            "nav.search",
            "nav.settings",
            "nav.analytics",
            "nav.operations",
            "nav.page1",
            "nav.page9",
            "nav.workflows",
            "nav.webimport",
            "nav.dashboard",
            "nav.graph",
            "help.shortcuts",
            "help.cheatsheet",
            "help.jump",
        });
    }

    [Fact]
    public async Task SeedDefaults_navigation_shortcut_invokes_configured_navigation_action()
    {
        var registry = new ShortcutRegistry();
        var navigatedTo = string.Empty;
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());

        catalog.SeedDefaults(NoopActions(navigateAsync: (page, _, _) =>
        {
            navigatedTo = page;
            return Task.CompletedTask;
        }));

        var shortcut = registry.FindByPrimaryKey(new KeyChord(KeyModifiers.Ctrl, VirtualKeyCode.N), null);
        shortcut.Should().NotBeNull();

        await shortcut!.Handler(CancellationToken.None);

        navigatedTo.Should().Be("Chat");
    }

    [Fact]
    public async Task SeedDefaults_help_shortcuts_invokes_configured_cheatsheet_action()
    {
        var registry = new ShortcutRegistry();
        var cheatsheetCalls = 0;
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());

        catalog.SeedDefaults(NoopActions(showCheatsheetAsync: _ =>
        {
            cheatsheetCalls++;
            return Task.CompletedTask;
        }));

        var shortcut = registry.FindByPrimaryKey(
            new KeyChord(KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.Oem2),
            null);

        shortcut.Should().NotBeNull();
        await shortcut!.Handler(CancellationToken.None);

        cheatsheetCalls.Should().Be(1);
    }

    [Fact]
    public async Task SeedDefaults_analytics_shortcut_invokes_configured_navigation_action()
    {
        var registry = new ShortcutRegistry();
        var navigatedTo = string.Empty;
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());

        catalog.SeedDefaults(NoopActions(navigateAsync: (page, _, _) =>
        {
            navigatedTo = page;
            return Task.CompletedTask;
        }));

        var shortcut = registry.FindByPrimaryKey(
            new KeyChord(KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.A),
            null);

        shortcut.Should().NotBeNull();
        await shortcut!.Handler(CancellationToken.None);

        navigatedTo.Should().Be("Analytics");
    }

    [Fact]
    public async Task SeedDefaults_operations_shortcut_invokes_configured_navigation_action()
    {
        var registry = new ShortcutRegistry();
        var navigatedTo = string.Empty;
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());

        catalog.SeedDefaults(NoopActions(navigateAsync: (page, _, _) =>
        {
            navigatedTo = page;
            return Task.CompletedTask;
        }));

        var shortcut = registry.FindByPrimaryKey(
            new KeyChord(KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.O),
            null);

        shortcut.Should().NotBeNull();
        await shortcut!.Handler(CancellationToken.None);

        navigatedTo.Should().Be("Operations");
    }

    [Fact]
    public void SeedDefaults_is_idempotent()
    {
        var registry = new ShortcutRegistry();
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());

        catalog.SeedDefaults(NoopActions());
        catalog.SeedDefaults(NoopActions());

        registry.All().Select(s => s.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Ctrl_N_carries_the_new_conversation_intent_so_its_label_is_true()
    {
        var registry = new ShortcutRegistry();
        object? parameter = "unset";
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());

        catalog.SeedDefaults(NoopActions(navigateAsync: (_, p, _) =>
        {
            parameter = p;
            return Task.CompletedTask;
        }));

        var shortcut = registry.FindByPrimaryKey(new KeyChord(KeyModifiers.Ctrl, VirtualKeyCode.N), null);
        await shortcut!.Handler(CancellationToken.None);

        parameter.Should().Be(NavigationIntents.NewConversation);
    }

    [Fact]
    public async Task Plain_page_shortcuts_carry_no_parameter()
    {
        var registry = new ShortcutRegistry();
        object? parameter = "unset";
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());

        catalog.SeedDefaults(NoopActions(navigateAsync: (_, p, _) =>
        {
            parameter = p;
            return Task.CompletedTask;
        }));

        var shortcut = registry.FindByPrimaryKey(new KeyChord(KeyModifiers.Ctrl, VirtualKeyCode.I), null);
        await shortcut!.Handler(CancellationToken.None);

        parameter.Should().BeNull();
    }

    [Fact]
    public void PageChordDisplay_reads_the_live_registry_and_is_null_for_pages_without_a_chord()
    {
        var registry = new ShortcutRegistry();
        var catalog = new ShortcutCatalog(registry, ReswLocalization.For());
        catalog.SeedDefaults(NoopActions());

        catalog.PageChordDisplay("KnowledgeVault").Should().Be("Ctrl+I");
        catalog.PageChordDisplay("Chat").Should().Be("Ctrl+2");
        catalog.PageChordDisplay("Inbox").Should().BeNull();
        catalog.ActionChordDisplay("NewConversation").Should().Be("Ctrl+N");
        catalog.ActionChordDisplay("ToggleTheme").Should().BeNull();
    }

    [Fact]
    public void Labels_and_categories_are_the_ones_the_keyboard_shortcuts_dialog_should_show()
    {
        // The Ctrl+number shortcuts showed the pages' internal tags ("AskFiles").
        var registry = new ShortcutRegistry();
        new ShortcutCatalog(registry, ReswLocalization.For()).SeedDefaults(NoopActions());

        var byId = registry.All().ToDictionary(s => s.Id);
        byId["nav.page3"].Label.Should().Be("Ask Your Files");
        byId["nav.page8"].Label.Should().Be("Model Manager");
        byId["nav.page3"].Category.Should().Be("Pages");
        byId["cmd.palette"].Label.Should().Be("Command Palette");
        byId["cmd.palette"].Category.Should().Be("Commands");
        byId["help.cheatsheet"].Label.Should().Be("Keyboard Shortcuts");
        byId["help.cheatsheet"].Category.Should().Be("Commands");
        byId["help.shortcuts"].Label.Should().Be("Keyboard Shortcuts", "it opens the same list as F1");
        byId["nav.graph"].Category.Should().Be("Pages");
    }

    [Fact]
    public void Labels_and_categories_come_from_the_resources()
    {
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => $"<{key}>");
        localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>()))
            .Returns((string key, object[] args) => $"<{key}:{string.Join("|", args)}>");
        var registry = new ShortcutRegistry();

        new ShortcutCatalog(registry, localization.Object).SeedDefaults(NoopActions());

        registry.All().Should().OnlyContain(s => s.Label.StartsWith("<Shortcut_") && s.Category!.StartsWith("<Shortcut_"));
        registry.All().Single(s => s.Id == "nav.page2").Label
            .Should().Be("<Shortcut_PageChat>");
    }

    private static ShortcutCatalogActions NoopActions(
        Func<string, object?, CancellationToken, Task>? navigateAsync = null,
        Func<CancellationToken, Task>? showPaletteAsync = null,
        Func<CancellationToken, Task>? showJumpToAsync = null,
        Func<CancellationToken, Task>? showCheatsheetAsync = null)
    {
        return new ShortcutCatalogActions(
            navigateAsync ?? ((_, _, _) => Task.CompletedTask),
            showPaletteAsync ?? (_ => Task.CompletedTask),
            showJumpToAsync ?? (_ => Task.CompletedTask),
            showCheatsheetAsync ?? (_ => Task.CompletedTask));
    }
}
