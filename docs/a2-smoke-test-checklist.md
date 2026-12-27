# A2 Task 12: Smoke Test Checklist for Keyboard Power Mode

This checklist verifies the keyboard shortcuts, the Command Palette, Jump To and the Keyboard Shortcuts dialog in version 2.5.0.

## Command Palette (Ctrl+K and Ctrl+Shift+P)

- [ ] **1. Ctrl+K and Ctrl+Shift+P open the same palette, with the focus in its field**
  - Press Ctrl+K
  - Verify the Command Palette appears with the focus in the field
  - Press Escape to dismiss, then do the same with Ctrl+Shift+P

- [ ] **2. Typing filters the list (fuzzy match, best match first)**
  - Open the palette
  - Type "knv"
  - Verify Knowledge Vault stands first
  - Type letters no page or action has; verify "No page or action has that name."
  - Press Escape to dismiss

- [ ] **3. Up and Down move through the list, Enter opens the lit row, the palette closes**
  - Open the palette
  - Use Up and Down to move through the list
  - Press Enter
  - Verify the palette closes and the page opens or the action runs

## Jump To (Ctrl+P)

- [ ] **4. Ctrl+P opens Jump To with pages, documents and conversations**
  - Press Ctrl+P
  - Verify the dialog lists the pages (Onboarding among them), then documents, then conversations
  - Press Escape to dismiss

- [ ] **5. Typing a document name filters the list; Enter opens that document**
  - Open Jump To with Ctrl+P
  - Type the name of a document
  - Verify the list shows the matching documents
  - Press Enter on the document
  - Verify the Knowledge Vault opens with its Document Preview

## Keyboard Shortcuts dialog (F1 / Ctrl+Shift+/)

- [ ] **6. F1 opens the Keyboard Shortcuts dialog, grouped**
  - Press F1
  - Verify the dialog appears
  - Verify the groups Commands and Pages
  - Press Escape to dismiss

- [ ] **7. Ctrl+Shift+/ also opens the dialog**
  - Press Ctrl+Shift+/ (the dialog shows it as Ctrl+Shift+?)
  - Verify the dialog appears
  - Press Escape to dismiss

- [ ] **8. Global shortcuts and the current page's shortcuts both appear**
  - Open AI Chat, the Knowledge Vault or Settings and press F1
  - Verify the page's own shortcuts stand first, marked "Current page"
  - Verify chords that do the same thing stand in one row
  - Press Escape to dismiss

- [ ] **9. Escape and the Close key close the dialog**
  - Open the dialog and press Escape
  - Open it again and choose Close

## Navigation shortcuts

- [ ] **10. Ctrl+1 to Ctrl+9 open the nine numbered pages**
  - Verify the order: Dashboard, AI Chat, Ask Your Files, Semantic Search, Knowledge Vault, Collections, Workflows, Model Manager, Settings

- [ ] **11. The letter shortcuts open their pages**
  - Ctrl+D Dashboard, Ctrl+I Knowledge Vault, Ctrl+F and Ctrl+Shift+F Semantic Search, Ctrl+G Knowledge Graph
  - Ctrl+Shift+W Workflows, Ctrl+Shift+E Web Import, Ctrl+Shift+A Analytics, Ctrl+Shift+O Operations, Ctrl+, Settings

- [ ] **12. Ctrl+N opens AI Chat on a new conversation**
  - Open an existing conversation, go to another page and press Ctrl+N
  - Verify AI Chat opens with an empty conversation

## Page shortcuts

- [ ] **13. On the Knowledge Vault page, F5 refreshes the document list**
  - Open the Knowledge Vault
  - Press F5
  - Verify the document list refreshes

- [ ] **14. On the AI Chat page, Ctrl+Shift+N, Ctrl+B and Enter work**
  - Press Ctrl+B twice; verify the conversation list hides and returns
  - Press Ctrl+Shift+N; verify a new conversation starts
  - Type a message with a line break (Shift+Enter), then press Enter; verify it is sent

- [ ] **15. On the Settings page, Ctrl+S saves**
  - Open Settings and press F1; verify "Save settings" is listed for the current page
  - Change a setting and press Ctrl+S
  - Verify the page reports the settings as saved

## Regression checks

- [ ] **16. Page shortcuts work only on their page**
  - On the Dashboard, press F5, Ctrl+B and Ctrl+S
  - Verify nothing happens

- [ ] **17. No multi-step chords are seeded: every shortcut works at once**
  - Press a single-key shortcut (F1, or F5 on the Knowledge Vault page)
  - Verify it works without a prefix key

- [ ] **18. Escape dismisses any open dialog without side effects**
  - Open each dialog (Command Palette, Jump To, Keyboard Shortcuts)
  - Press Escape
  - Verify the dialog closes and the page behind it is unchanged

## Pre-existing functionality

- [ ] **19. App launches without errors**
  - Launch app
  - Verify no errors or crashes

- [ ] **20. Navigation between pages works normally**
  - Click every item on the navigation rail
  - Verify each page loads

- [ ] **21. Chat sends messages normally**
  - Open AI Chat
  - Type and send a message
  - Verify the message and its reply appear

- [ ] **22. Document import works normally**
  - Import a file with Import Files in the Knowledge Vault
  - Verify it appears in the list and becomes Indexed

---

## Pass/Fail Summary

### Test Results

**Total Tests:** 22  
**Passed:** [ ]  
**Failed:** [ ]  
**Blocked:** [ ]

### Notes

- Record any observed issues or unexpected behavior
- Note if any shortcuts conflict with existing OS shortcuts
- Document any accessibility concerns

### Test Environment

- OS: [ ]
- Active AI provider: [ ]
- Agent-X Build: [ ]
- Date: [ ]

### Tester Signature

_________________________