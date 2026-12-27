# Agent-X Quick Start Guide

**From installation to your first answers from your own documents**

This guide walks through installing Agent-X, the setup wizard it shows on first run,
choosing where the AI runs, importing documents, and asking questions about them. Page,
button and setting names are given as the English interface shows them. Agent-X also runs
in German, Spanish, French, Japanese and Simplified Chinese: it follows your Windows display
language, and **Settings > Appearance > Language** changes it.

---

## Table of Contents

1. [Install Agent-X](#1-install-agent-x)
2. [First run: the setup wizard](#2-first-run-the-setup-wizard)
3. [Choose where the AI runs](#3-choose-where-the-ai-runs)
4. [Import your documents](#4-import-your-documents)
5. [Ask questions about your files](#5-ask-questions-about-your-files)
6. [Chat with the AI](#6-chat-with-the-ai)
7. [Search your documents](#7-search-your-documents)
8. [Next steps](#8-next-steps)
9. [Getting help](#9-getting-help)

---

## 1. Install Agent-X

**Requirements:** a 64-bit (x64) PC with Windows 10 version 2004 (build 19041) or later, or
Windows 11. The installer refuses older Windows builds.

Download the SLIM installer from the
[GitHub Releases page](https://github.com/Git-Rocky-Stack/Agent-X/releases). Agent-X has two kinds of
installer:

| Installer | Built-in AI model | Use it when |
|-----------|-------------------|-------------|
| `AgentX-Setup-<version>-x64.exe` (SLIM) | Not included. The setup wizard offers to download it (about 1.9 GB) on first run. | Most installs |
| `AgentX-Setup-<version>-x64-offline.exe` (OFFLINE) | Included (Llama 3.2 3B Instruct), so the model works without a download | Machines with no or slow internet access |

The OFFLINE installer is about 2 GB, too large for a GitHub release asset. When a version has one,
its download link is in the release notes. To check that a download is genuine, follow
[`RELEASE-SIGNING.md`](../../RELEASE-SIGNING.md#verifying-a-download).

This guide describes version 2.5.0. Its SLIM installer is on the
[release page](https://github.com/Git-Rocky-Stack/Agent-X/releases/tag/v2.5.0); the OFFLINE installer
of 2.5.0 is not published, so [build it from source](../../README.md#build-from-source) if you need it.

**Running the installer:**

1. Double-click the installer. Setup asks whether to install for you only (no administrator
   rights needed; the default folder is `%LOCALAPPDATA%\Programs\Agent-X`) or for all users
   (in Program Files, with administrator rights).
2. A Start menu shortcut is always created. A desktop shortcut is optional and off by
   default.
3. On the last page, leave **Launch Agent-X** checked to start the app right away.

Agent-X keeps its data in `%LOCALAPPDATA%\AgentX`: the database (`agentx.db`), the
`settings.json` file, the downloaded models in `Models` and the log files in `Logs`.

---

## 2. First run: the setup wizard

The first time Agent-X starts, it opens the setup wizard instead of the Dashboard. There is
no passphrase or unlock screen on a new installation. (Database encryption is optional and
uses a key tied to your Windows account; see [Next steps](#8-next-steps).)

The wizard has five steps, listed on the plate at the left with a lamp at the one you are on.
**Next** goes on and **Back** returns to the previous step. The navigation rail stays hidden
until you finish. Your choices are saved by the last step, **Finish Setup**, and you can change
all of them later in Settings.

### Step 1: Overview

Three short sections say what stays on your computer, what Agent-X costs and what comes next.
Choose **Next**.

### Step 2: Built-in Model

This is the language model that comes with Agent-X, **Llama 3.2 3B Instruct (Q4_K_M)**. It runs
on your computer and needs no account.

- If it is installed (the OFFLINE installer brings it), its lamp reads **Installed**.
- If not, choose **Download Model** (about 1.9 GB, from Hugging Face). You can go on with the
  other steps while it downloads. When the download is complete, the built-in model becomes the
  active AI provider at once.

**Runs on** names what the model will use: the processor, or your NVIDIA graphics card. The
graphics card needs at least 2 GB of video memory and the NVIDIA CUDA 12 Toolkit; when something
is missing, the line below says what.

### Step 3: Ollama

[Ollama](https://ollama.com) is a free program that runs other open AI models, on this computer
or on your network. Agent-X does not need it. If you do not use it, choose **Next**.

- **Ollama address** is `http://localhost:11434` unless you change it. Agent-X checks it when
  the step opens, and **Test Connection** checks it again. The answer is "Connected" or "Ollama
  did not answer at this address. Check that it is running, then test again."
- When Ollama is connected and has models, **Chat model** and **Embedding model** list them.
  Agent-X selects a Llama 3, Mistral or Phi model for chat, and an embedding model: the built-in
  model when it is installed, which the list then offers first, or else one it finds in Ollama.
  When Ollama has no models yet, the step names a command that installs one.

The embedding model turns your documents into vectors for search. If you pick an Ollama embedding
model here, Agent-X uses it for all indexing and searching from then on, even when
the built-in model is installed, so Ollama must be running whenever you import or search.
You can change this later in **Settings** (see [section 3](#3-choose-where-the-ai-runs)).

### Step 4: Cloud Providers

Optional. **OpenAI API key** and **Anthropic API key** add the models of these providers, which
bill you for what you use. Leave both empty to stay local. A key you enter is stored encrypted
on your computer (Windows DPAPI) and sent only to its provider.

### Step 5: Summary

The summary shows what will answer, the state of the built-in model, Ollama and the cloud keys,
the Ollama models you chose and the data folder (`%LOCALAPPDATA%\AgentX`). If no model is ready,
it says so. Choose **Finish Setup**: Agent-X saves your choices and opens the Dashboard.

The provider that is already active stays active when it can answer. Otherwise it becomes the
first available of:

1. the built-in model, if it is installed;
2. Ollama, if it is connected;
3. OpenAI, if you entered a key;
4. Anthropic, if you entered a key.

If you leave the wizard before **Finish Setup** (for example with a keyboard shortcut), it
counts as skipped and does not come back on the next start; what you entered is not saved. To
open it again, press `Ctrl+P` (Jump To), type **Onboarding** and press Enter.

---

## 3. Choose where the AI runs

Agent-X works with one AI provider at a time. You pick it in **Settings > AI Providers >
Active Provider** (`Ctrl+,`), then click **Save Settings** at the bottom of the page:

| Active Provider | Where it runs | What it needs |
|-----------------|---------------|---------------|
| **Built-in model** (the default) | On your computer | The built-in model file (downloaded in the wizard or brought by the OFFLINE installer) |
| **Ollama** | In Ollama, usually on your computer | Ollama running at the **Ollama address**; the **Default Chat Model** installed in Ollama (the **Model Manager** page can download models) |
| **OpenAI** | OpenAI's servers | An **API Key**; **Default Model** is `gpt-4o-mini` unless you change it |
| **Anthropic Claude** | Anthropic's servers | An **API Key**; **Default Model** is `claude-sonnet-5` unless you change it |

**Where your content goes.** Every AI feature sends its text to the active provider. With a
model on this computer nothing leaves it. With OpenAI or Anthropic, that provider receives
your chat messages, your Ask Your Files questions together with the document passages
retrieved for them, the start of each document for its tags and for a title you ask for, and
whatever you run through Quick Actions and Workflows. **Automatic routing** under **Multi-Model
Routing** in Settings (off by default) can also send a chat message to a cloud provider you have
a key for. An empty AI Chat conversation states where your messages will be sent.

**Embeddings are separate from the chat provider.** Importing and searching documents needs
an embedding model. With the default **Embedding Model** setting (`all-minilm`, under
**Ollama**), Agent-X uses the built-in model when it is installed and otherwise
asks Ollama for `all-minilm` (install it with `ollama pull all-minilm`). An OpenAI embedding
model name such as `text-embedding-3-small` in that box sends document text to OpenAI for
embedding. Anthropic has no embedding service. If you use only a cloud chat provider, make
sure one of these embedding options is available, or documents cannot be indexed.

**GPU acceleration for the built-in model.** In **Settings > AI Providers**, under **Built-in
model**, **Automatic GPU layers** is on by default: with an NVIDIA GPU it puts 16 layers on
the GPU for 2 to 4 GB of video memory, 28 for 4 to 6 GB and 33 for 6 GB or more (none below
2 GB). Turn it off to set **GPU Layers** yourself (0 keeps the model on the CPU). Layers run on
the GPU only when the NVIDIA CUDA 12 Toolkit is installed. **Save Settings** reloads the
built-in model; no restart is needed.

---

## 4. Import your documents

Open the **Knowledge Vault** from the rail (KNOWLEDGE group) or with `Ctrl+I`.

**Ways to import:**

- **Import Files** opens a file picker for every format Agent-X can read. Select one or more
  files.
- **Import Folder** imports every supported file in a folder and all its subfolders.
- **Drag and drop:** while the vault is empty, you can drop files or folders on the area below
  **No documents yet**.
- **Watch folders:** in **Settings > Knowledge Vault > Watch Folders**, **Add Folder** (with
  or without **Include subfolders**) makes Agent-X import the supported files already in the
  folder and then new and changed ones while it runs. This happens while **Auto-index watch
  folders** is on (the default); adding or removing a folder takes effect at once, turning
  it on or off when you save settings.

Before importing picked or dropped files, Agent-X compares their content with the vault. When
exact copies are already there, it lists them as "Already in the vault" and waits: choose
**Skip Duplicates**, **Import All** or **Cancel Import**. Import Folder skips duplicates and says
how many.

**Supported formats:**

| Kind | Extensions | Notes |
|------|------------|-------|
| Documents | `.pdf`, `.docx`, `.md`, `.markdown`, `.mdx`, `.txt` | Legacy `.doc` and `.rtf` files are not supported |
| Data and config | `.csv`, `.json`, `.xml`, `.log`, `.yaml`, `.yml`, `.toml`, `.ini`, `.cfg` | |
| Code | `.cs`, `.js`, `.ts`, `.py`, `.java`, `.cpp`, `.c`, `.h`, `.go`, `.rs`, `.swift`, `.kt`, `.rb`, `.php`, `.html`, `.htm`, `.css`, `.scss`, `.sql`, `.sh`, `.xaml` | |
| Images | `.png`, `.jpg`, `.jpeg`, `.bmp`, `.tiff` | Text is read with Windows OCR |
| Audio | `.mp3`, `.wav`, `.m4a`, `.flac`, `.ogg`, `.webm` | Transcribed on your computer once the speech-to-text model is installed (**Model Manager > Speech-to-Text Model > Download**, about 142 MB) |
| Web shortcuts | `.url`, `.webloc` | Agent-X fetches the linked page. For web pages in general, use the **Web Import** page or the browser extension |

**What happens after import.** The vault stores the extracted text and the path to your file;
the file itself is not copied or moved. Each document is then indexed in the background: its
text is split into passages, embedded, and added to the keyword index. The lamp in a document's
row goes from **Pending** to **Processing** to **Indexed**, and **In Queue** and the
**Indexing** lamp show what is left. A document that cannot be indexed is marked
**Failed**, with the reason under its name; **Re-index** tries again. After indexing, the AI model
suggests up to five tags for the document.

Click a row to open the **Document Preview**. It shows the details, the tags and the document
text, where you can select words to annotate them. Its keys are **Generate Title** (asks the
model for a short title), **Workflow**, **Show in Folder**, **Re-index** and **Delete**.
**Select** above the list turns on checkboxes for re-indexing or deleting several documents.
Deleting asks first and never deletes the file on disk. The filter box searches the list by file
name or tag; to search inside documents, use Semantic Search or Ask Your Files.

---

## 5. Ask questions about your files

**Ask Your Files** answers questions from your indexed documents and cites its sources. Open
it from the rail (INTELLIGENCE group) or with `Ctrl+3`.

1. A line at the top shows how many passages can be searched, or says that no document can be
   searched yet.
2. To narrow the search, pick a collection in the list at the top; **All collections**
   searches the whole vault. While a profile with collections is in use, the list starts on
   those.
3. Type a question in **Ask a question about your documents** and press Enter. Clicking
   one of the examples under **Try asking** puts it in the box.
4. Agent-X retrieves the most relevant passages (semantic and keyword search combined), gives
   them to the active AI model, and streams the answer with numbered citations such as `[1]`.
5. The **Sources** panel on the right lists each cited passage with the document name, the
   page when the format has pages and an excerpt. **Show in Folder** shows the file in File
   Explorer.

The model is told to answer only from the retrieved passages, but check the cited sources for
anything that matters. **Stop** ends an answer early, and **Clear** empties the page. Questions
and answers on this page are not saved as conversations.

---

## 6. Chat with the AI

**AI Chat** is a general conversation with the active model. Open it with `Ctrl+2`, or press
`Ctrl+N` anywhere to start a new conversation.

- The model box at the top lists the active provider's models. To use another provider, change
  it in Settings.
- An empty conversation shows **Start a conversation** and a line saying where your messages
  go.
- Type in **Message Agent-X**: Enter sends, Shift+Enter starts a new line, and **Stop** ends a
  reply early.
- Below a reply are keys to rate it (**Good**, **Poor**), **Copy**, **Regenerate** (the latest
  reply only) and **Delete** it. Your own messages have **Edit** (then **Save and resend**),
  **Copy**, **Branch** and **Delete**.
- Conversations are saved in the local database and listed at the left, where you can search
  them. Right-click one to pin or delete it, and use the **Folder** key above the conversation
  to file it.

AI Chat does not search your Knowledge Vault; for answers from your documents, use Ask Your
Files. Chat can add live web results in Research Mode: first turn on **Settings > Research
Mode > Web search in chat** and enter a Brave or Serper API key or a SearXNG address, then
switch on **Research** below the message box. Research Mode is off by default,
and with it on your questions are sent to the search provider.

---

## 7. Search your documents

**Semantic Search** finds passages by meaning. Open it with `Ctrl+F` (or `Ctrl+4`).

1. Type in **Search your documents** and press Enter.
2. Under **Search mode**, choose **Semantic** (the default, by meaning), **Keyword**
   (full-text search for exact words, names and IDs) or **Hybrid** (both, merged with
   Reciprocal Rank Fusion).
3. Narrow the results with **Collection** and **File Type**, or open **Advanced** for
   **Min relevance** (30% by default), **Max results** (20 by default) and a date range.
4. Each result shows its relevance, an excerpt, and the page when the format has pages.
   **Show in Folder** shows the file in File Explorer; **Workflow** sends the result to the
   Workflows page.

**Save Search**, shown with the results, keeps the words, the mode, the filters and the order
under **Saved Searches**. **Search History** lists your recent searches.

---

## 8. Next steps

| Page | What it does | Shortcut |
|------|--------------|----------|
| **Collections** | Group documents; Ask Your Files and Semantic Search can be limited to a collection | `Ctrl+6` |
| **Profiles** | Puts the model and the collections of one piece of work into use together; Settings stay as they are | none |
| **Knowledge Graph** | Shows how your documents, tags and collections connect | `Ctrl+G` |
| **Workflows** | Runs multi-step AI text pipelines on demand | `Ctrl+Shift+W` |
| **Quick Actions** | Summarizes a document or extracts its key points, translates pasted text, scans for duplicates and suggests collections | none |
| **Compare Documents** | Compares two or more documents: similarities, differences and contradictions | none |
| **Web Import** | Imports web pages, YouTube videos, RSS or Atom feeds and sitemaps into the vault | `Ctrl+Shift+E` |
| **Model Manager** | Downloads and deletes Ollama models; installs the speech-to-text model | `Ctrl+8` |
| **Hardware Advisor** | Recommends Ollama models for your hardware | none |
| **Settings** | Providers, answers, Knowledge Vault, Research Mode, storage, encryption, local API | `Ctrl+,` |

- **Database encryption:** **Settings > Database Encryption** encrypts the database with
  SQLCipher, using a key tied to your Windows account. It is off by default.
- **Keyboard:** `Ctrl+K` opens the Command Palette, `Ctrl+P` opens Jump To (pages, documents
  and conversations), and `F1` lists every shortcut. `Win+Shift+A` opens Quick Chat from
  anywhere in Windows while Agent-X runs.
- **Closing the window** hides Agent-X to the notification area, where it keeps running (watch
  folders, the local API for the browser extension). Its tray menu has **Open Agent-X**,
  **Quick Chat**, **Settings** and **Exit**; use **Exit** to quit.
- **In-app guide:** **User Guide**, in the SUPPORT group at the end of the rail, covers every
  page.

Further reading:

- [User Guide](../../USER-GUIDE.md): complete feature documentation
- [Scenarios](../scenarios/README.md): worked examples
- [Templates](../templates/README.md): system prompts, workflow templates and prompts to reuse
- [Keyboard shortcuts](../keyboard-shortcuts.md)
- [FAQ](../faq.md) and [Troubleshooting](../troubleshooting.md)

---

## 9. Getting help

| Document | Description |
|----------|-------------|
| [Product documentation](../../README.md) | Features, install, build, configuration, data storage |
| [Architecture](../../ARCHITECTURE.md) | System architecture overview |
| [Developer Guide](../../DEVELOPER-GUIDE.md) | Developer reference |
| [API Reference](../../API-REFERENCE.md) | Public API documentation |

- **Bugs:** open an issue on [GitHub](https://github.com/Git-Rocky-Stack/Agent-X/issues) with
  the version shown at the bottom of the Settings page. The log files in
  `%LOCALAPPDATA%\AgentX\Logs` usually show what went wrong.
- **Security problems:** report them privately as described in
  [`SECURITY.md`](../../../SECURITY.md).
- **What changed:** see the [CHANGELOG](../../../CHANGELOG.md).
