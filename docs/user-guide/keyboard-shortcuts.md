# Agent-X Keyboard Shortcuts

**Every key Agent-X answers to**

Every shortcut on this page is one Agent-X actually registers. Global shortcuts are seeded by `ShortcutCatalog` (`src/AgentX.App/Services/ShortcutCatalog.cs`); page shortcuts are registered by the page while it is open. Press `F1` anywhere for the live Keyboard Shortcuts dialog, which lists the global shortcuts plus the ones the current page registers.

---

## Table of Contents

1. [Global Shortcuts](#global-shortcuts)
2. [Navigation Shortcuts](#navigation-shortcuts)
3. [Chat Shortcuts](#chat-shortcuts)
4. [Knowledge Vault Shortcuts](#knowledge-vault-shortcuts)
5. [Search and Other Pages](#search-and-other-pages)
6. [Quick Chat](#quick-chat)
7. [Editing Shortcuts](#editing-shortcuts)
8. [Accessibility Shortcuts](#accessibility-shortcuts)
9. [Platform-Specific Notes](#platform-specific-notes)

---

## Global Shortcuts

### Application-Level

| Shortcut | Action | Notes |
|----------|--------|-------|
| `Ctrl+K` | Open Command Palette | Every page on the navigation rail, three actions, and the current page's shortcuts |
| `Ctrl+Shift+P` | Open Command Palette | Alternate chord |
| `Ctrl+P` | Jump To | Open a page, a document, or a conversation by name |
| `F1` | Keyboard Shortcuts | Global shortcuts plus the current page's |
| `Ctrl+Shift+/` | Keyboard Shortcuts | Same as `F1`; the dialog shows it as `Ctrl+Shift+?` |
| `Ctrl+,` | Open Settings | |
| `Ctrl+N` | New Conversation | Opens AI Chat on a fresh conversation |
| `Win+Shift+A` | Quick Chat | A system-wide hotkey: it works while Agent-X runs, also when its window is hidden in the notification area. If another program already uses it, Agent-X logs that and the hotkey does nothing |

These work from the main window, also while a text box has the focus. They do not fire inside dialogs (the Command Palette, Jump To, the Keyboard Shortcuts dialog, confirmations).

### Inside the Command Palette

| Shortcut | Action |
|----------|--------|
| Type | Filter the list (fuzzy match: the letters in order, not necessarily adjacent, so "knv" finds Knowledge Vault) |
| `Up` / `Down` | Move through the list |
| `Enter` | Open the lit row: a page, an action or a shortcut of the current page |
| `Esc` | Close the palette |

The palette lists the rail's pages under their rail names and groups, then three actions (New Conversation, Import Files, Toggle Theme), then ON THIS PAGE with the shortcuts the current page registers. Once you type, the best match stands first.

### Inside Jump To

| Shortcut | Action |
|----------|--------|
| Type | Filter pages, documents and conversations |
| `Up` / `Down` | Move through results |
| `Enter` | Open the selected item |
| `Esc` | Close Jump To |

Jump To lists every page under the name the rail gives it (plus Onboarding, which is how you reopen the setup wizard), then your documents and conversations. The list shows up to 100 rows; every document and conversation can be found by typing its name.

### The Keyboard Shortcuts dialog

`F1` (or `Ctrl+Shift+/`) lists the shortcuts of the page you are on first, marked "Current page", then the ones that work everywhere, grouped as Commands and Pages. Chords that do the same thing stand in one row. It is a read-only list; there is no search box.

---

## Navigation Shortcuts

### Main Navigation

| Shortcut | Page |
|----------|------|
| `Ctrl+D` | Dashboard |
| `Ctrl+I` | Knowledge Vault |
| `Ctrl+F` | Semantic Search |
| `Ctrl+Shift+F` | Semantic Search (alternate) |
| `Ctrl+G` | Knowledge Graph |
| `Ctrl+Shift+W` | Workflows |
| `Ctrl+Shift+E` | Web Import |
| `Ctrl+Shift+A` | Analytics |
| `Ctrl+Shift+O` | Operations |
| `Ctrl+,` | Settings |

`Ctrl+I` only opens the Knowledge Vault. To open the file picker as well, use Import Files in the Command Palette.

### Quick-Access Slots

`Ctrl+1` through `Ctrl+9` open nine pages in this fixed order (it is not the order of the navigation rail):

| Shortcut | Page |
|----------|------|
| `Ctrl+1` | Dashboard |
| `Ctrl+2` | AI Chat |
| `Ctrl+3` | Ask Your Files |
| `Ctrl+4` | Semantic Search |
| `Ctrl+5` | Knowledge Vault |
| `Ctrl+6` | Collections |
| `Ctrl+7` | Workflows |
| `Ctrl+8` | Model Manager |
| `Ctrl+9` | Settings |

Every other page is one `Ctrl+K` (Command Palette) or `Ctrl+P` (Jump To) search away.

---

## Chat Shortcuts

### Conversation Management

These are registered by the AI Chat page and work while it is open.

| Shortcut | Action |
|----------|--------|
| `Ctrl+Shift+N` | New conversation |
| `Ctrl+B` | Show or hide the conversation list |
| `Ctrl+N` | New conversation (global; also works from any other page) |

In the conversation list, `Enter` opens the focused conversation, and `Shift+F10` or the Menu key opens its menu (Pin or Unpin conversation, Delete conversation), like a right-click.

### Message Field

| Shortcut | Action |
|----------|--------|
| `Enter` | Send the message |
| `Shift+Enter` | Insert a line break |

The same keys work while you edit a message you sent: `Enter` saves and resends it, `Shift+Enter` inserts a line break, and `Esc` gives the edit up. Under **New folder** in the **Folder** key, `Enter` moves the conversation to the folder you named. `Esc` closes the Branch Comparison window.

**Copy**, **Regenerate**, **Edit**, **Delete**, **Branch** and the ratings **Good** and **Poor** are keys on each message; they have no keyboard shortcuts. The **Voice** key records speech into the message field; right-click it to transcribe an audio file instead.

---

## Knowledge Vault Shortcuts

Registered by the Knowledge Vault page while it is open.

| Shortcut | Action |
|----------|--------|
| `F5` | Refresh the document list |
| `Ctrl+I` | Open the Knowledge Vault (global) |

Importing, deleting and re-indexing are done with the page's keys and with **Select**; they have no shortcuts of their own.

---

## Search and Other Pages

| Page | Shortcut | Action |
|------|----------|--------|
| Semantic Search | `Ctrl+F` | Open the page (global) |
| Semantic Search | `Enter` | Run the search in the search box |
| Ask Your Files | `Enter` | Ask the question; `Shift+Enter` inserts a line break |
| Dashboard | `Enter` | In the search box, open Semantic Search with the query |
| Analytics | `Enter` | In the field under Find past messages, search |
| Annotations | `Enter` | In the search box, search |
| Knowledge Graph | `Enter` | In the search box, select the first match |
| Settings | `Ctrl+S` | Save settings (registered by the Settings page while it is open) |

The search mode (Semantic, Keyword, Hybrid) and filters are chosen on the page; they have no shortcuts.

---

## Quick Chat

`Win+Shift+A`, or Quick Chat in the tray icon's menu, opens a small always-on-top window for a one-off question to the active AI provider.

| Shortcut | Action |
|----------|--------|
| `Enter` | Ask |
| `Esc` | Stop the answer and close the window |

---

## Editing Shortcuts

Text boxes throughout the app (the chat's message field, search boxes, forms) use the standard Windows text editing keys.

### Text Editing

| Shortcut | Action |
|----------|--------|
| `Ctrl+C` | Copy |
| `Ctrl+X` | Cut |
| `Ctrl+V` | Paste |
| `Ctrl+Z` | Undo |
| `Ctrl+Y` | Redo |
| `Ctrl+A` | Select all text in the box |

### Cursor Movement

| Shortcut | Action |
|----------|--------|
| `Left` / `Right` | Move cursor left/right |
| `Ctrl+Left` / `Ctrl+Right` | Move by word |
| `Home` | Start of line |
| `End` | End of line |
| `Ctrl+Home` | Start of text |
| `Ctrl+End` | End of text |

### Text Selection

| Shortcut | Action |
|----------|--------|
| `Shift+Left` / `Shift+Right` | Select characters |
| `Ctrl+Shift+Left` / `Ctrl+Shift+Right` | Select words |
| `Shift+Home` | Select to line start |
| `Shift+End` | Select to line end |

The global shortcuts take priority inside text boxes too: `Ctrl+F`, `Ctrl+I` or `Ctrl+D` in a text box opens that page.

---

## Accessibility Shortcuts

### System Accessibility

These are Windows shortcuts; they work in Agent-X like in any other app.

| Shortcut | Action |
|----------|--------|
| `Windows+Ctrl+Enter` | Toggle Narrator |
| `Windows+U` | Open Accessibility settings |
| `Windows++` / `Windows+-` | Magnifier zoom in / out |
| `Left Alt+Left Shift+Print Screen` | Toggle high contrast |

### Application Accessibility

Agent-X has no zoom shortcuts of its own; use Windows text size or display scaling instead. Every page is reachable from the keyboard: `Tab` moves between controls, and `Ctrl+K` or `Ctrl+P` reach any page. Under a Windows contrast theme the app switches to the system contrast colors.

---

## Platform-Specific Notes

### Windows 11

| Shortcut | Notes |
|----------|-------|
| `Windows+Shift+S` | System screenshot, works within Agent-X |

### Keyboard Layouts

Agent-X shortcuts are defined for US keyboard layouts. On other layouts the punctuation chords (`Ctrl+,` and `Ctrl+Shift+/`) can sit on different physical keys; `F1` and the navigation rail work on every layout.

---

## Customization

Shortcuts are fixed in this release: there is no settings page for rebinding keys, adding chords, or resetting a shortcut map. The Keyboard Shortcuts dialog (`F1`) always shows exactly what is bound.

---

## Quick Reference Card

Print this for quick reference:

```
Agent-X Keyboard Shortcuts
+-------------------------------------------+
| Everywhere                                |
|   Ctrl+K        Command Palette           |
|   Ctrl+P        Jump To                   |
|   F1            Keyboard Shortcuts        |
|   Ctrl+N        New Conversation          |
|   Ctrl+,        Settings                  |
|   Win+Shift+A   Quick Chat                |
+-------------------------------------------+
| Pages                                     |
|   Ctrl+D        Dashboard                 |
|   Ctrl+I        Knowledge Vault           |
|   Ctrl+F        Semantic Search           |
|   Ctrl+G        Knowledge Graph           |
|   Ctrl+Shift+W  Workflows                 |
|   Ctrl+Shift+E  Web Import                |
|   Ctrl+Shift+A  Analytics                 |
|   Ctrl+Shift+O  Operations                |
|   Ctrl+1..9     Quick-access slots        |
+-------------------------------------------+
| On the page                               |
|   Chat:   Ctrl+Shift+N new, Ctrl+B list   |
|   Chat:   Enter send, Shift+Enter newline |
|   Vault:  F5 refresh                      |
|   Settings: Ctrl+S save                   |
+-------------------------------------------+
```

---

## Tips

1. **Learn a few first**
   - `Ctrl+K`, `Ctrl+P` and `Ctrl+N` cover most of what the others do

2. **Use the Command Palette**
   - Type a few letters in order; they need not be adjacent

3. **Jump straight to your material**
   - `Ctrl+P` opens a specific document or conversation, not just a page

4. **Handle several documents at once**
   - **Select** in the Knowledge Vault re-indexes or deletes several documents together

---

*Last updated: 2026-12-23*
