# Agent-X User Guide

**Agent-X: local-first document intelligence for Windows**

Version 2.5.1 | Last updated: December 26, 2026

---

## Table of Contents

1. [Product Promise and Data Boundaries](#1-product-promise-and-data-boundaries)
2. [System Requirements](#2-system-requirements)
3. [Installation and Model Setup](#3-installation-and-model-setup)
4. [First Run Onboarding](#4-first-run-onboarding)
   - [What Ships in 2.5.1](#what-ships-in-251)
5. [Navigation Map](#5-navigation-map)
6. [Dashboard](#6-dashboard)
7. [Operations](#7-operations)
8. [AI Chat and Quick Chat](#8-ai-chat-and-quick-chat)
9. [Ask Your Files](#9-ask-your-files)
10. [Knowledge Vault](#10-knowledge-vault)
11. [Web Import](#11-web-import)
12. [Collections and Profiles](#12-collections-and-profiles)
13. [Semantic Search](#13-semantic-search)
14. [Knowledge Graph](#14-knowledge-graph)
15. [Compare Documents](#15-compare-documents)
16. [Quick Actions](#16-quick-actions)
17. [Workflows](#17-workflows)
18. [Smart Inbox](#18-smart-inbox)
19. [Weekly Digest](#19-weekly-digest)
20. [Past Self and Draft as Me](#20-past-self-and-draft-as-me)
21. [Analytics](#21-analytics)
22. [Model Manager](#22-model-manager)
23. [Hardware Advisor](#23-hardware-advisor)
24. [Backup and Restore](#24-backup-and-restore)
25. [Collaborative Sync](#25-collaborative-sync)
26. [Calendar, Email, and Plugins](#26-calendar-email-and-plugins)
27. [Annotations](#27-annotations)
28. [Settings](#28-settings)
29. [Command Palette, Jump To, and Shortcuts](#29-command-palette-jump-to-and-shortcuts)
30. [Instrument Strip, Notifications, and Tray](#30-instrument-strip-notifications-and-tray)
31. [Privacy and Security](#31-privacy-and-security)
32. [Troubleshooting](#32-troubleshooting)
33. [FAQ](#33-faq)
34. [Supported File Types](#34-supported-file-types)

---

## 1. Product Promise and Data Boundaries

Agent-X imports your documents, indexes them, searches them by meaning, and answers questions from them with citations. It chats with a local model or, if you choose, a cloud model, and runs repeatable prompt workflows. It works without an account.

### What stays local by default

- Documents' extracted text, passages, embeddings, conversations, memories, workflow runs, sync logs, annotations, and settings are stored under `%LocalAppData%\AgentX\`. Imported files are not copied; the vault keeps the path to each original file.
- With the built-in local model (the default AI provider) or an Ollama server on the same machine, chat, embeddings, Ask Your Files, summaries, document analysis, and workflow runs execute on your machine.
- The database is encrypted only after you turn on database encryption in Settings (see [Database encryption](#database-encryption)).
- Search indexes live in SQLite and the local vector store. Already-installed local models need no internet connection.

### Optional external connections

Agent-X connects to services only when you set them up or ask for them:

- **OpenAI and Anthropic** when one of them is the active provider, or when **Automatic routing** is on with their keys. OpenAI also receives the text of your documents and searches when **Embedding Model** in Settings names one of its models (`text-embedding-*`), whichever provider answers.
- **An Ollama server on another computer**, when the Ollama address in Settings points there and Ollama answers or makes the embeddings.
- **Google and Microsoft** for the calendar and email connectors and their sign-in.
- **Web sites and the search provider of Research Mode** when you import URLs or search the web from AI Chat.
- **Model downloads**: the built-in model, the speech-to-text model, and Ollama pulls, when you start them.
- **Collaborative Sync folders** on local, network, or cloud-synced drives.

When a cloud provider is active, your prompts and the context assembled for them are sent to that provider. Keep sensitive documents on the built-in model or a local Ollama model when data residency matters. The foot of the Dashboard reads "No cloud service is switched on" when nothing is set up to send data off the computer, and otherwise lists what does: a cloud AI provider or an Ollama server on another computer, an embedding model at either, model routing with a cloud key, web search, calendar sync, and email sync. An empty chat says where its messages go, and the last lamp of the strip reads **Local** or **Network**.

---

## 2. System Requirements

| Component | Requirement |
| --- | --- |
| OS | Windows 10 build 19041 or later, or Windows 11 (the installer checks the build) |
| Architecture | x64 |
| Runtime | Nothing to install separately; the app carries its own runtime |
| Memory | No fixed minimum is enforced. The model you run must fit in free memory; the Hardware Advisor suggests model sizes for your GPU memory or RAM |
| Storage | The app, about 1.9 GB for the built-in model if you use it, about 142 MB for the optional speech-to-text model, plus space for Ollama models, the database, backups, and sync packages |
| GPU (optional) | The built-in model can offload layers to an NVIDIA GPU with 2 GB of video memory or more when the NVIDIA CUDA 12 Toolkit is installed. Ollama uses the GPUs it supports on its own |

Agent-X works on CPU-only systems; CPU inference is slower, so choose smaller models there.

---

## 3. Installation and Model Setup

### Install Agent-X

Download `AgentX-Setup-2.5.1-x64.exe` from the [v2.5.1 release](https://github.com/Git-Rocky-Stack/Agent-X/releases/tag/v2.5.1). It is code-signed, so Windows names its publisher; SmartScreen may still ask you to confirm while the release is new.

The installer does not include the built-in model. Setup offers **Download Model** (about 1.9 GB), and OpenAI or Anthropic keys work at once without it. For a computer without internet access, [build the OFFLINE installer from source](README.md#build-from-source); it includes the built-in model (Llama 3.2 3B, Q4_K_M).

1. Run the installer.
2. Start Agent-X from the Start Menu, or from the desktop shortcut if you asked for one.
3. Go through first-run onboarding.

Your data is kept under `%LocalAppData%\AgentX\`. Uninstalling removes the program and its log files and leaves the rest of that folder, including the built-in model, in place.

### Install Ollama (optional)

Agent-X chats with its built-in local model by default, and OpenAI and Anthropic need only an API key. Install Ollama if you want to run other open models on your machine.

1. Download Ollama for Windows from `https://ollama.com/download`.
2. Install and start Ollama.
3. Verify it is available:

```powershell
ollama list
```

### Pull starter models

If you use Ollama, pull at least one chat model. Embeddings come from the **Embedding Model** setting: with its default value (`all-minilm`), Agent-X embeds with the built-in model when that model is installed and otherwise asks Ollama for `all-minilm`, so pull it too when the built-in model is not installed:

```powershell
ollama pull llama3.2
ollama pull all-minilm
```

Any other Ollama embedding model name in the setting (for example `nomic-embed-text` or `mxbai-embed-large`) is used through Ollama, and a `text-embedding-*` name uses OpenAI.

---

## 4. First Run Onboarding

On first launch, Agent-X hides the navigation rail and shows a five-step wizard called **Setup**. The plate at the left lists the steps: a blue lamp marks the one in front of you, a green lamp the ones behind. **Next** and **Back** move between them, and **Finish Setup** on the last step saves your choices.

### Overview

What is processed on this computer and what is sent elsewhere, what each kind of model costs, and what to do after setup.

### Built-in Model

The model that ships with Agent-X: its name, its size, and what it runs on. Below them stands **Installed** or **Not installed**. **Download Model** downloads it with a progress meter, **Cancel Download** stops it, and you can go on with setup while it downloads. When it finishes, the built-in model becomes the active provider. A line under the display explains what it runs on:

- the graphics card, with its video memory and the number of layers it takes;
- the processor, because the NVIDIA CUDA 12 Toolkit is not installed;
- the processor, because there is no NVIDIA graphics card or it has less than 2 GB of video memory.

### Ollama

The step looks for Ollama at the saved address, `http://localhost:11434` by default. If it finds none it says nothing: Ollama is optional, and **Next** goes on without it. For another address, type it under **Ollama address** and choose **Test Connection**. Once Ollama answers, its models appear under **Chat model** and **Embedding model**, with the models from your settings chosen, or else the first that suit. When the built-in model is installed, **Embedding model** offers it too, and it stays chosen unless you pick another; a model whose name contains `minilm`, `nomic`, `embed`, or `bge` is taken for an embedding model. A line above them says how large a model the memory of this computer suits.

| Model role | Purpose | Used by |
| --- | --- | --- |
| Chat model | Writes text | AI Chat, Ask Your Files, Quick Actions, Workflows, Compare Documents, Draft as Me |
| Embedding model | Turns text into vectors | Indexing, Semantic Search, Ask Your Files, the search for similar documents |

Embedding model sizes, for reference: `all-minilm` about 46 MB (384 dimensions, the default setting), `nomic-embed-text` about 274 MB (768 dimensions), `mxbai-embed-large` about 670 MB (1024 dimensions). Vectors of two models cannot be compared, so re-index your documents after you change the embedding model.

### Cloud Providers

Takes an OpenAI and an Anthropic API key; both are optional. Keys are stored in `settings.json`, encrypted with Windows DPAPI, and are sent only to their provider. When a cloud model answers, your question and the document passages it needs go to that provider.

### Summary

Shows what will answer your questions, the state of the built-in model, Ollama and the cloud keys, the chosen Ollama models, and the data folder. If nothing can answer yet, a line says what is missing. **Finish Setup** saves the Ollama address, the API keys and the models, and sets the active provider: the one already in use if it can answer, otherwise the built-in model when it is installed, otherwise Ollama when it is connected, otherwise OpenAI or Anthropic when you entered a key. Everything can be changed later in Settings.

After setup the Dashboard opens. In the background, the indexer queues documents that were left pending or interrupted, and, with **Auto-index watch folders** on, Agent-X catches up on files added or changed in your watch folders while it was closed.

### Running setup again

- **Open the wizard again**: press `Ctrl+P` (Jump To) and choose **Onboarding**. It starts from your saved settings, so only what you change is changed.
- **Change one thing**: the provider, models, and keys can be changed at any time in Settings.
- **Leaving early**: leaving the wizard before **Finish Setup** (with a shortcut, the command palette, Jump To, or the tray menu) counts as skipping it, so it does not come back on the next launch. The Menu key and the lamps of the strip do nothing while the wizard is open.
- **Force onboarding**: delete `%LocalAppData%\AgentX\settings.json` while the app is closed. This resets every setting and removes your API keys.
- **Skip onboarding**: set `"onboardingCompleted": true` in `settings.json` while the app is closed.

### After onboarding

1. Import a few documents (Knowledge Vault, `Ctrl+I`).
2. Ask a question about them in **Ask Your Files** (`Ctrl+3`) and check the cited sources.
3. Create a collection for a project so that search and Ask Your Files can be limited to it.
4. Run a built-in workflow on a pasted text.
5. Turn on **Database Encryption** in Settings if the database should be encrypted on disk.

---

## What Ships in 2.5.1

A summary of the main capabilities, each described in its own section.

### Search and answers

| Capability | Description |
| --- | --- |
| Hybrid search | Semantic (vector) and keyword (FTS5) results merged with Reciprocal Rank Fusion (k=60); vaults with fewer than about 10,000 embedded passages are searched with an exact scan, larger ones through an HNSW index |
| Ask Your Files | Question rephrasings and, for long questions, a hypothetical answer (HyDE); hybrid retrieval, deduplication, reranking, neighboring text, and shortening when the passages do not fit the model; numbered citations |
| Conversation memory | Facts noted after each reply; up to eight that match a new message are added to its context; **Memories** in the **Context** panel lists and deletes them |
| Knowledge Graph | Documents, collections, and tags and how they are connected, as a drawing and as a list |
| Tagging | After indexing, the AI model suggests up to five tags per document |

### Data layer

| Feature | Description |
| --- | --- |
| Database | SQLite through EF Core, upgraded by migrations at startup |
| Encryption | SQLCipher, off until you turn it on, with a key tied to your Windows account |
| Vector store | Embeddings stored with each passage; HNSW index for large vaults |
| Logs | Daily log files under `%LocalAppData%\AgentX\Logs\`, the last seven kept. Search texts, questions, and titles are replaced by their length; names of files, folders, collections, tags, workflows, and profiles are written out |

### Tasks

| Feature | Description |
| --- | --- |
| Workflows | Multi-step prompt chains you run on demand, with four built-in templates (Summarize & Act, Research Brief, Document Review, Content Repurpose), run history, and token counts |
| Quick Actions | Summary and key points for one document, translation of pasted text (ten languages), searches for identical files and similar documents, collection and tag suggestions |
| Compare Documents | Similarities, differences, contradictions, and unique points across two or more documents |
| Batch operations | Select several documents in the Knowledge Vault to re-index or delete them |
| Web Import | URLs, RSS or Atom feeds, sitemaps, and YouTube captions into the vault |
| Profiles | The model and the collections of one piece of work, put into use together |
| Smart Inbox | Review of browser clips; connector and plugin items arrive already accepted |

### Other features

| Feature | Description |
| --- | --- |
| Analytics | Totals, 30-day activity, models, document types, response times, workflow and conversation statistics |
| Collaborative Sync | Encrypted record exchange through a shared folder; the last change wins, by hand or on a schedule |
| Calendar and email connectors | Read-only Google and Microsoft connectors, with your own OAuth client, that import events and messages |
| Local API | Token-protected HTTP listener on `localhost:9846` for the browser extension and the Android app (`/api/documents`, `/api/conversations`, `/api/search`, `/api/collections`, `/api/inbox/clip`, and health checks) |
| Plugins | `.agentx-plugin` or `.zip` packages that add document formats or bring items into the vault through the Smart Inbox; other plugin types are listed but not called yet |
| Past Self and Draft as Me | A local record of views you state in chat, looked up by topic and time, and drafts in your voice written by your AI provider |

### Languages

The user interface is available in English (en-US), German (de), Spanish (es), French (fr), Japanese (ja), and Simplified Chinese (zh-CN). See **Language** under [Settings](#28-settings).

---

## 5. Navigation Map

The navigation rail groups the pages as follows.

| Group | Pages |
| --- | --- |
| Intelligence | Dashboard, Operations, Weekly Digest, Analytics, Past Self, AI Chat, Ask Your Files, Quick Actions, Workflows |
| Knowledge | Knowledge Vault, Web Import, Smart Inbox, Collections, Semantic Search, Knowledge Graph, Compare Documents, Annotations |
| System | Model Manager, Hardware Advisor, Backup & Restore, Profiles, Plugins, Collaborative Sync, Calendar, Email |
| Support | User Guide, Privacy Policy, Terms of Service |

Settings sits at the foot of the rail. The command palette (`Ctrl+K`) and Jump To (`Ctrl+P`) reach the same pages from the keyboard.

The **Menu** key at the left end of the strip along the bottom of the window hides and shows the rail. In a window narrower than 1222 pixels the rail folds away by itself; **Menu** then opens it until you have chosen a page. The window can be made as small as 960 by 600.

---

## 6. Dashboard

The Dashboard is the page Agent-X opens on at startup (after onboarding), and `Ctrl+D` returns to it. It shows the state of your AI provider, your vault, and your recent work.

### What it shows

- **AI connection:** the display at the top names the active provider (the built-in model by default), says whether it is connected, and shows the current model. When the provider cannot be reached, it says what to check, and the key beside it reads **Set Up AI** and opens Settings. Otherwise the key reads **New Conversation**.
- **Search the Knowledge Vault:** type a query and press Enter to open Semantic Search with it.
- **Figures:** **Documents** with the number indexed and the number of collections, **Storage**, **Conversations** with their tokens, and **System** with the graphics card, RAM, and video memory. A figure that cannot be read says "Could not be read".
- **Next Steps:** up to three things to do, each with a key that opens the page for it: a sync to run again, a workflow run to look at, documents to index, items waiting in the Smart Inbox, summaries to refresh. When nothing waits, it offers what you have not set up yet, such as importing documents, sync, a connector, or a workflow.
- **Operations Overview:** one lamp each for **Conversation Summaries**, **Workflows**, **Smart Inbox**, **Collaborative Sync**, and **Connectors & Plugins**. **Open Operations** opens the page with the details.
- **Recent Documents** and **Recent Conversations:** the latest five of each. Click one to open it; **View All** opens the Knowledge Vault or AI Chat.
- **Document Types** and **Top Collections:** what the vault holds, by file type and in its five largest collections.
- **Your Belief Evolution:** appears when a view you recorded has changed. It shows up to five topics with the earlier and the current view; **Acknowledge** takes one off the list, and **Explore Past Self** opens the Past Self page.
- **Privacy:** the lines at the bottom say "No cloud service is switched on", or name the features that send data off this computer.

The Dashboard reads everything again each time you open it. **Refresh** does the same while it is open.

---

## 7. Operations

The Operations page (`Ctrl+Shift+O`) gathers the state of the work Agent-X does in the background. It reads the state when you open the page and when you click **Refresh**; it does not update by itself.

### Status and next steps

**Status** says how many areas need attention and names them, or says "Nothing needs attention".

**Next Steps** lists what the current state calls for, each with a key that does it or opens the page for it: refresh out-of-date conversation summaries, run a failed sync again, review a workflow run that failed or was cancelled, index a document again, sort the Smart Inbox, or generate its previews. When nothing waits, the list is not shown.

### Areas

| Area | What it shows | Keys |
| --- | --- | --- |
| Conversation Summaries | How many conversations are summarized or out of date, and recent summaries | Open Analytics |
| Workflows | Recent workflow runs | Open Workflows |
| Smart Inbox | Waiting items, and recently imported documents with their indexing state | Open Inbox, Open Vault, Retry Index on a document |
| Collaborative Sync | The state of sync and recent syncs | Open Sync |
| Connectors & Plugins | Installed plugins and whether they are on | Enable Connector, Open Plugin, Open Plugins |

### Opening an item

Click an item to open its page with that item in front: a sync opens Collaborative Sync, a workflow run opens Workflows, a document opens its preview in the vault. A note at the top of the page says **Opened from Operations** with the item's name; **Dismiss** closes it.

---

## 8. AI Chat and Quick Chat

AI Chat is the full conversational workspace. Quick Chat is a small window for one-off questions.

### Holding a conversation

1. Select **AI Chat**, press `Ctrl+2`, or press `Ctrl+N` for a new conversation.
2. Pick a model in the model box at the top when needed; it lists the active provider's models, without embedding models. The model you pick also becomes the provider's model in Settings (with the built-in provider it is not stored, and holds until you save settings or close Agent-X). While a [profile](#profiles) with a model of its own is in use, the model you pick answers until you stop the profile, and Settings are not changed. The lamp beside the box says whether the provider is connected; when it is not, **Reconnect** checks again.
3. Type in the message box. Enter or **Send** sends, and Shift+Enter starts a new line.
4. The reply appears as it is written; **Stop** ends it early and keeps the text written so far.
5. Up to three questions appear under **Ask next**; clicking one puts it in the message box.

An empty chat says where your messages go: whether they stay on this computer, or which provider or service receives them. AI Chat does not search the Knowledge Vault. Ask about your documents in [Ask Your Files](#9-ask-your-files).

### Managing conversations

- Conversations are stored in the local SQLite database (encrypted only when database encryption is on).
- The list at the left shows pinned conversations first, then the most recent. **Search conversations** matches titles and message text. Once a conversation is in a folder, a drop-down above the list limits it to one folder.
- Right-click a conversation to pin, unpin, or delete it. Deleting asks first; branches made from the conversation are kept. Conversations cannot be renamed, and there is no command that deletes all of them.
- The **Folder** key at the top moves the open conversation to Work, Research, Personal, Archive, a folder already in use, or one you name under **New folder**. It then shows the folder's name.
- `Ctrl+N` (anywhere) or `Ctrl+Shift+N` (on the chat page) starts a new conversation; `Ctrl+B` or the **List** key shows or hides the list.
- Each conversation keeps its own history. When a conversation no longer fits in the **Context Window** set in Settings, Agent-X keeps the latest messages and the earlier ones that best match the new question, and may add a summary of the rest.

### Exporting

- **Export** at the top saves the open conversation as Markdown, HTML, PDF, JSON, plain text, CSV, Word (.docx), or PowerPoint (.pptx). A Markdown export can follow a template: Research report, Executive summary, or Annotated bibliography.
- **Include citations**, **Include metadata**, and **Include timestamps** are on, **Include model info** is off, until you change them. Every answer is saved with the name of the model that wrote it, and an answer with web results with the pages it was given: **Include citations** lists each answer's sources under it, numbered as its [n] markers, and **Include model info** names its model.
- **Copy as Markdown** in the same dialog puts the conversation on the clipboard instead, and **Show in Folder** opens the folder of the file just saved.
- **Export all** at the foot of the list saves every listed conversation in one Markdown file.
- Files go to the Exports folder in the data folder, and Agent-X says where.

### Tools beside the message box

| Key | Use |
| --- | --- |
| **Voice** | Click it to dictate into the message box, and **Stop** to end the recording. Right-click it to transcribe an audio file. It needs the speech-to-text model from the Model Manager page (see [Audio](#audio)) |
| **Research** | Adds web search results to your next answers. It also needs **Web search in chat** in Settings and a search provider. The message text is the search query, and only the selected provider is used. The results an answer was given (title, address, and snippet only; pages are not fetched) are listed under it as **Web sources**, and clicking one opens it in your browser |
| **Context** | Opens the panel that shows what an answer was built from (see below) |
| **Prompt** | Applies one of ten built-in system prompts, such as Code Helper or Socratic Teacher, to this conversation. It is stored with the conversation; your own prompts cannot be added yet |
| Answer mode | **Solo** gives one answer. **Multi** has the model write facts and objections separately and then a closing answer that draws on both (three model calls). **Debate** lets facts, objections, and ideas answer each other over two rounds before the closing answer (seven model calls). Every part is shown as soon as it is written |

### Context and memories

**Context** shows what the latest answer was built from; the note under an answer opens the panel for that answer. It counts the messages used, those that did not fit, and the estimated tokens, and shows how messages were chosen, the **Conversation summary** (which can be written again there), and messages brought in **From other conversations**.

After each reply, a background model call notes facts worth keeping. Up to eight stored facts that closely match a new message are added to its context, whichever conversation they came from. With a cloud provider this is one more billed call per reply. **Memories** in the Context panel lists every fact: **Delete** removes one at once, and **Clear all** asks first, then deletes them all.

### Branches

**Branch** on one of your own messages asks for a name, which is optional. **Create** then makes a separate branch that starts with everything up to this message, and opens it. **Branches**, below the conversations, lists the main conversation and every branch; select a row to open it. While a branch is open, the keys below the list **Compare** it with the conversation it came from (the last message both share, and what each says after it), **Merge** it into the main conversation, or **Delete** it. Merging and deleting ask first; deleting a branch also deletes the branches made from it.

### Messages

Replies are shown with headings, lists, bold, italics, inline code, and code blocks with a language label, highlighting, and a **Copy** key. Highlighting covers C#, Python, JavaScript, TypeScript, SQL, JSON, HTML, XML, Rust, Go, Java, Bash, YAML, CSS, and C/C++. Tables, block quotes, and math are shown as plain text.

- On a reply: **Good** and **Poor** rate it, **Copy**, **Regenerate** (the latest reply only), and **Delete**.
- On your own message: **Edit**, **Copy**, **Branch**, and **Delete**. **Save and resend** sends the edited message again and removes it and everything after it first.
- Deleting a single message does not ask first.

### Quick Chat

Press `Win+Shift+A` anywhere in Windows, or choose **Quick Chat** in the tray menu, to open a small window that stays on top. Type under **Ask anything** and press Enter or **Ask**. It sends one question at a time to the active AI provider and shows the reply as it arrives; **Stop** keeps what has arrived so far, **Clear** empties the window, and `Esc` closes it. Each question stands on its own: Quick Chat does not search the Knowledge Vault, and questions and replies are not saved.

When **Screen awareness in Quick Chat** is on (Settings, Research Mode section; off by default), Quick Chat also reads the title and the on-screen text (OCR) of the window that was in front when you opened it, adds them to the question, and says so. With a cloud provider, that text is sent too.

---

## 9. Ask Your Files

Ask Your Files answers questions from your documents. It searches the indexed documents, gives the best passages to the active chat model, and shows the answer with numbered citations.

### How it works

1. Pick a collection in the list at the top, or leave it on **All collections**. While a [profile](#profiles) with collections is in use, the list starts on **Profile:** with its name, which looks in all of them. Single documents cannot be selected.
2. Type a question and press Enter.
3. Agent-X asks the model for a few rephrasings of the question and, for questions of 80 characters or more, drafts a hypothetical answer (HyDE); each version is searched with semantic and keyword retrieval, merged with Reciprocal Rank Fusion.
4. The passages are deduplicated, reranked (a pass that spreads results across documents, then a model-based pass), and widened with neighboring text, keeping as many as **Passages per Answer** in Settings allows (5 by default). Only when they do not fit the model's context window are they shortened to the parts that matter for the question.
5. The model writes the answer from the passages, citing them as [1], [2], and so on. **Stop** ends it early and keeps the text written so far; **Clear** starts over.

When no passage matches, the answer says so and asks you to put the question in other words. When nothing is indexed yet, the page offers **Open Vault** instead of example questions.

Before passages go to a model, Agent-X masks the e-mail addresses, phone numbers, US social security numbers, card numbers, IP addresses, and access keys it recognizes in them by their form.

### Reading citations

**Sources** holds a card for each cited passage, with its number, document name, page number when the format has pages, and an excerpt that begins with the sentence behind the answer; the lines under the answer repeat the cited numbers with the document names. **Show in Folder** shows the file in File Explorer; it does not jump to the passage. Numbers with no matching passage are left out, and the [n] markers in the answer text are plain text. If a citation looks weak, rephrase the question, choose a collection, or re-index the document. Answers are not saved with your conversations and cannot be exported.

---

## 10. Knowledge Vault

The Knowledge Vault (`Ctrl+I`) lists your documents and shows how far they are indexed. It stores each document's extracted text, its passages, and the path to the original file; the file itself is not copied, so re-indexing needs it to stay where it was imported from.

### Importing

- **Import Files**: pick one or more files. The picker offers every format Agent-X can read, including images, audio, web shortcuts and formats added by active plugins.
- **Import Folder**: imports every supported file in a folder and its subfolders, including images and audio.
- **Drag and drop**: while the vault is empty, drop files or folders on the page. Once documents are listed there is no drop area.
- **Watch folders** (Settings > Knowledge Vault > Watch Folders): folders Agent-X keeps importing from. Add one with **Add Folder**, with or without its subfolders. While **Auto-index watch folders** is on, Agent-X imports the supported files already in it, then new and changed files while it runs. Removing a folder stops watching it; documents already imported stay. A document you delete is not imported again while its file stays unchanged, even if you move the file to another watch folder; import the file yourself to bring it back. Adding or removing a folder takes effect at once, and turning **Auto-index watch folders** on or off takes effect when you save settings.
- Web Import, accepted Smart Inbox items, and workflow results saved as documents.

Import Files and drag and drop first compare each file's content with the vault. Exact copies of documents already there are listed, and you choose **Skip Duplicates**, **Import All**, or **Cancel Import**. A folder import skips such copies and says how many. Every import ends with a line that counts what was imported and names the files that were not, with the reason.

### Finding documents

- **Filter by file name or tag** matches part of a name, ignoring case. It does not search the text of documents; Semantic Search and Ask Your Files do.
- The keys under **File Type** (All, PDF, Word, Text, Code, Images, Audio, Web Pages, Calendar, Email) and **Status** (All, Indexed, Not indexed, Failed) narrow the list.
- **Advanced** opens the filters **Collection**, **Tag**, **Imported After**, and **Imported Before**, and says how many of them are set.
- **Clear All** lifts every filter. **Sort By** orders the list by date, name, size, or type.

### Document preview

The list has one row per document: its name with the title, or the reason when indexing failed, then type, size, import date, and status. Click a row to open **Document Preview**. It adds pages, words, passages, the AI summary, and tags, and these keys:

| Key | Result |
| --- | --- |
| **Generate Title** | The active model writes a short title |
| **Workflow** | Opens the Workflows page with the document's name, title, summary, and the beginning of its text as input |
| **Show in Folder** | Shows the original file in File Explorer |
| **Re-index** | Reads the original file again and indexes it again |
| **Delete** | Removes the document from the vault, after asking |

**Document Text** shows the indexed text one passage at a time, with **Previous** and **Next**. Select text there to create an annotation (see [Annotations](#27-annotations)).

### Deleting and working on several documents

Deleting asks first, naming the document or giving the count; Cancel is the default. It removes the document from the vault together with its text, passages, embeddings, keyword entries, tags, collection memberships, and annotations, and cannot be undone. The original file on disk is not touched.

**Select** puts a box in front of each row. Check several documents, or use **Select All**, then **Re-index** or **Delete**. Documents cannot be tagged or put into a collection from this page; tags are suggested by the AI model after indexing, and documents join a collection on the Collections page.

### Indexing

| Status | Meaning |
| --- | --- |
| Pending | Imported, waiting to be indexed |
| Processing | Text is being read, split into passages, and embedded |
| Indexed | Search and Ask Your Files can use it |
| Failed | The row, the preview, and the Operations page show why |

Re-index documents after changing the embedding model, **Passage Length (tokens)**, or **Passage Overlap**, and after fixing the cause of a failure. Documents already indexed keep their old passages until then. `F5` or **Refresh** reads the list again.

Documents indexed by earlier versions of Agent-X, which did not record the embedding model behind each passage, are embedded again automatically while nothing else is being indexed. Their stored text is reused (nothing is extracted again) and embedded with the embedding model currently selected in Settings.

---

## 11. Web Import

Web Import (`Ctrl+Shift+E`) turns web pages into vault documents. Each page is saved as a Markdown file in the `WebImports` folder of the data folder and indexed like a local file. A page whose text is already in the vault is reported as **Already there** and not imported again.

### Importing pages

1. Paste one or more URLs, one per line, under **Enter URLs** (web articles and YouTube videos).
2. **Preview First URL** shows the first page's title, site, author, word count, and extracted text without importing it.
3. Pick a collection under **Add to Collection (optional)** if you like; there is no tag field.
4. **Import All** fetches, extracts, and imports each URL in turn.

**Stop** ends a running import; pages imported before that stay.

### Feeds and sitemaps

- **RSS / Atom Feed**: enter the **Feed URL** and choose **Import Feed**. It imports the items the feed lists at that moment; the feed is not read again later, so import it again for new items.
- **Sitemap Import**: enter the **Sitemap URL** and choose **Import from Sitemap**. It imports up to 100 of the pages the sitemap lists.

**Import Results** lists every page with its state (Imported, Already there, or Failed), its word count, and the reason when it was not imported.

### What is extracted

- A readability pass removes scripts, navigation, headers, footers, sidebars, form controls, embedded media, figures and captions, hidden elements, and blocks whose class names mark them as comments, ads, or cookie notices, then keeps the article (or the densest block of text).
- The text keeps paragraphs, headings as separate lines, list items, and data tables (as Markdown tables); heading levels, emphasis, code formatting, and link addresses are dropped.
- The title, author, publication date, site name, and description come from the page's meta tags, OpenGraph, and JSON-LD data.
- For a YouTube URL, the video's captions become the text; a video without captions fails with a message.
- When a page is empty, or runs scripts and shows fewer than 200 visible characters, Agent-X loads it again in a headless Chromium browser (Playwright) and extracts the rendered page. This needs a Playwright Chromium browser on the computer, which Agent-X does not install; without one, the page as downloaded is used. There is no setting or per-site choice for this.

A URL you type may point to this computer or your local network, so intranet pages import normally. Links that come from remote content (the items of a public feed or sitemap, a redirect from a public page, and what a public page loads when it is rendered) may not; they fail with a message that the address leads to this computer or a private network. The check is repeated when the connection is opened, against the address the name resolved to when it was checked. Cloud metadata endpoints such as 169.254.169.254 are never read, even from a URL you type.

### Tips

- Import the address of the article itself, not of the home page.
- Use collections to group imported pages by project.
- When a page fails, read the reason beside it: the page may need a sign-in, the site may not have answered, or no article text was found.

---

## 12. Collections and Profiles

Collections organize documents inside your vault. A profile puts the model and the collections of one piece of work into use together.

### Collections

Use a collection for a project, a client, or a topic. A document can belong to several collections, and a collection can hold sub-collections one level deep. **Rename**, **Export**, and **Delete** are in the **More** menu of each collection.

| Action | Result |
| --- | --- |
| Create Collection | Adds a collection with a name and an optional description |
| Rename | Changes the name only |
| Export | Saves a ZIP to the Exports folder of the data folder with `manifest.json` (the collection's details and each document's name, path, type, size, import date, page and word counts, summary, language, indexing status, and content hash) and `README.txt`; it contains no files, text, passages, or embeddings and cannot be imported |
| Add Documents | Imports the picked files and adds them to the open collection. A file already in the vault adds the existing document instead of a copy, and a line says how many files were added, were already in the collection, or failed |
| Remove | Takes a document out of the collection; it stays in the vault |
| Move | Opens **Move Collection**. **Destination** offers **Top level** (for a sub-collection) and the other top-level collections. A collection that has sub-collections of its own stays at the top level |
| Delete | Asks first and names the collection; Cancel is the default. Its documents stay in the vault, and its sub-collections move up one level |

**Select** lets you check several collections and delete them together with **Delete Selected**, which asks with the count.

Collections limit Semantic Search, Ask Your Files, document lookups in workflows, the vault filter, and Collaborative Sync.

### Profiles

A profile holds what belongs to one piece of work: a name, a description, a model, the collections it uses, and your notes. While a profile is in use, its model answers, and Ask Your Files and Semantic Search start with its collections. The settings themselves do not change. One profile can be in use at a time, and Agent-X works the same without any.

All profiles share the same vault, conversations, and settings. A profile is not a separate environment.

| Action | Result |
| --- | --- |
| Create Profile | Adds a profile with the name under **New profile name** and an optional description, and opens it |
| Use Profile | Saves what you changed, then puts the profile into use in place of any other |
| Stop Using | Stands in place of **Use Profile** while the profile is in use. The model from Settings answers again, and Ask Your Files and Semantic Search start with all documents |
| Save Profile | Stores your changes; it can be pressed once something has changed. Changes to the profile in use apply at once |
| Duplicate | Copies the profile, as it was last saved, as "Name (Copy)", without the start mark, and opens the copy |
| Delete Profile | Asks first, then removes the profile only; documents, collections, and conversations stay. If the profile was in use, it stops |

Lamps in the list mark the profile that is **In use**, the one used **At start**, and those with changes that are **Not saved**. You can open another profile without saving: the changes wait with their profile, and are lost only when you close Agent-X.

### Setting up and using a profile

1. Open **Profiles** in the System group, type a name under **New profile name**, and choose **Create Profile**.
2. Under **Details**, pick a **Model**, and under **Collections**, check the ones that belong to the work. Both are optional.
3. Write what you want to remember under **Notes**. Notes are for you to read; the model is never given them.
4. Choose **Use Profile**. The page then says which model answers and which collections your questions start with.
5. Choose **Stop Using** when you are done.

A profile stays in use until you stop it, use another one, or close Agent-X. To have it in use after every start, check **Use this profile when Agent-X starts** and save it. Only one profile can have this mark: saving another one with the box checked moves it there.

### The model of a profile

**Model** lists the models the active provider has, without embedding models. **Model from Settings**, the first entry, leaves the choice to Settings. The profile's model answers wherever the active model is used: AI Chat, Quick Chat, Ask Your Files, Quick Actions, and workflows. A profile does not change the provider or the embedding model.

- **When the model is missing**, for example because you deleted it or switched to another provider, the page says so, and the model from Settings answers. The profile keeps its choice. After you switch back to the provider that has the model, it answers again by itself; after you download it again, choose **Stop Using**, then **Use Profile**.
- **When you pick another model** in AI Chat, or with **Set Active** in Model Manager, that model answers in place of the profile's model for as long as the profile is in use. The profile keeps its own model and its collections, and Settings are not changed: after **Stop Using**, the model from Settings answers. To get the profile's model back, choose **Stop Using**, then **Use Profile**.

### The collections of a profile

While a profile with collections is in use, Ask Your Files and Semantic Search offer them together as one entry, **Profile:** with the profile's name, right after **All collections**. Both pages start on this entry, and a question or search then looks in all of the profile's collections. You can pick a single collection or **All collections** instead at any time.

- A profile with no collection checked adds no entry, and both pages look in every document.
- A collection that has been deleted is left out.
- The profile does not filter the Knowledge Vault, and it does not limit document lookups in workflows or Collaborative Sync.

### Seeing which profile is in use

The strip along the bottom of the window shows the name of the profile in use beside the name of the model, on every page. Point at the **Model** lamp to read both in words. Without a profile in use, only the model is named.

---

## 13. Semantic Search

Semantic Search (`Ctrl+F`) searches the text of every indexed document, by meaning, by exact words, or both.

### Search modes

| Mode | Best for |
| --- | --- |
| Semantic | Ideas phrased differently from the original text |
| Keyword | Exact names, codes, invoice numbers, quoted phrases |
| Hybrid | A broad search where both meaning and exact words matter |

Hybrid merges the semantic and the keyword results with Reciprocal Rank Fusion, so a strong match from either can rank well. The page opens in Semantic mode; Ask Your Files always uses both. Semantic and Hybrid need an embedding model; Keyword does not.

### Filters

- **Collection** and **File Type** limit the search. While a [profile](#profiles) with collections is in use, **Collection** starts on **Profile:** with its name. A file type stands for a family: **Word**, for example, or **Images** with every image format.
- **Advanced** opens **Min relevance** (30% by default), **Max results** (20 by default, up to 100), and **Imported after** and **Imported before**, which compare the date a document was imported. **Reset** puts these back.
- **Clear Filters** appears when a search with filters finds nothing, and lifts them all, including the collections of a profile.
- **Clear** beside **Search** empties the search and its results; the filters and saved searches stay.

Phrases such as "in the Pricing collection" or "from last week" in a query are searched as ordinary words; use the filters instead.

### Results

- Each result shows the file name, its type, the page when the format has pages, its collections, an excerpt, and one **Relevance** figure of at most 100%.
- **Show in Folder** shows the file in File Explorer. **Workflow** opens the Workflows page with the result as input.
- The list can be sorted by relevance, by date (**Newest First** or **Oldest First**), or by file name.
- **Search History** lists recent searches; click one to run it again. **Clear** beside it empties the list.

### Saved Searches

**Save Search** keeps the words, the mode, every filter, and the order. **Saved Searches** lists them: **Apply** puts everything back and runs the search again, and **Remove** deletes it. A search saved with the collections of a profile keeps them, whether or not the profile is in use later. Collections deleted since are left out, and when none is left, all documents are searched.

### Search tips

- Ask a natural question in Semantic mode, and type exact words in Keyword mode.
- Use Hybrid when unsure.
- Re-index your documents after changing the embedding model.

---

## 14. Knowledge Graph

Knowledge Graph (`Ctrl+G`) draws how documents are connected through their collections and tags.

### What it shows

- A circle for each document, larger the more text it holds, a square for each collection and a small diamond for each tag, in the color shown under the graph.
- A line from each document to its collections and tags, and between two documents that share a collection or tag (thicker when they share more). The documents of a collection or tag with more than 50 documents are joined through it only. The lines say nothing about how alike the contents are.
- At the right, the most connected items and the ones that are not connected at all.
- The number of documents, collections, tags, and connections.

### Controls

- Click an item in the graph, or its row in the list, to pick it: it lights up with everything it is connected to, and the list shows those items by kind. **Open in Vault** opens a picked document. **Close**, or a click on empty space, goes back.
- Type in the search field to light the matches and list them; Enter picks the first one.
- **Zoom in** and **Zoom out**, or the mouse wheel, enlarge the graph up to 400%; drag it to move it. **Reset** shows the whole graph again.
- The boxes under the graph hide or show documents, collections, and tags.
- **Refresh** reads the vault again and draws the graph anew. Its layout is computed once each time.

Use the graph to find documents that are connected to nothing, and groups that deserve a collection of their own.

---

## 15. Compare Documents

Compare Documents analyzes two or more vault documents together. It takes up to five passages of each document, those that best match the focus topic when you give one, and asks the active model for a comparison. A long document is therefore compared by its best passages, not by its whole text.

### Inputs

- Check at least two documents in the list at the left; **Filter by file name** narrows it.
- **Focus topic (optional)** steers which passages are compared.
- **Detail Level**: **Detailed** (the default) asks for every meaningful point, **Summary** for at most three points in each list.

**Compare** starts it, and **Cancel** stops it.

### Output

| Section | Description |
| --- | --- |
| Summary | Overall comparison, with the tokens used and the time taken |
| Similarities | Shared ideas, claims, themes, or structure |
| Differences | Where documents diverge |
| Contradictions | Conflicts that may need checking |
| Unique Points by Document | Findings that only one document has, grouped by document |

**Export Report** saves the comparison as Markdown. It is not kept in the app.

---

## 16. Quick Actions

Quick Actions runs one-off tasks on a document, on pasted text, or on the whole vault. Results appear on the page; nothing is saved to a document or applied automatically.

| Tab | What it does |
| --- | --- |
| Summarize | Writes a summary of one document: sections are summarized first, then combined. At most 40 sections are read (about 300 pages), spread over the whole text |
| Key Points | Lists the main facts and takeaways of one document |
| Translate | Translates pasted text into Spanish, French, German, Chinese, Japanese, Korean, Portuguese, Italian, Russian, or Arabic; longer text is translated in parts split at paragraph, line, or sentence breaks |
| Duplicates | **Find Identical Files** groups documents with the same content (SHA-256). **Find Similar Documents** groups documents that say nearly the same thing: at least half of the longer one has to be similar. Every indexed document is compared |
| Organize | **Suggest Collections and Tags** suggests a collection and tags for up to 20 documents that are in no collection |

While a job runs, a line says what it is doing, and **Stop** ends it.

Summarize and Key Points need an indexed document; when the chosen one is not indexed, or indexing it failed, a line under the list says so, with **Open Vault** beside it. **Show in Vault** opens a document found under Duplicates or Organize.

---

## 17. Workflows

Workflows (`Ctrl+Shift+W` or `Ctrl+7`) are reusable multi-step prompt chains. Each step's output feeds the next, which suits tasks that need the same logic repeatedly, such as preparing briefs, extracting action items, or repurposing content.

### Built-in starter templates

The Workflows page includes four built-in templates, each made of AI prompt steps:

- **Summarize & Act**: summary, key points as a numbered list, and prioritized action items.
- **Research Brief**: topic analysis, key arguments, and a structured brief.
- **Document Review**: summary, strengths and weaknesses, and improvement suggestions.
- **Content Repurpose**: the core message, then a tweet thread, a professional email, and a blog post.

Each template says what it is **Best For** and what **You'll Get**, with examples. **Customize a copy** opens a copy whose steps you can change.

Workflows run only when you click **Run**. There are no schedules, event triggers, or notifications.

### Creating a workflow

1. Click **New Workflow** (or **Customize a copy** on a template), name the workflow, and pick a category.
2. Click **Add Step** for each step and pick its **Step type**: AI prompt, Document lookup, Text transform, Condition, or Output format.
3. Write each step's **Prompt template**, where `{{input}}` stands for the workflow's input and `{{previous_output}}` for the previous step's output, and fill in the step's settings when its type has them (see below).
4. Arrange the steps with **Move up** and **Move down**, then **Save Workflow**.

The editor has no per-step model, temperature, or token-limit fields. Steps use the active model; some built-in template steps carry a temperature, and a workflow copied as JSON keeps any per-step values when you bring it back with **Import Workflow**.

### Step types and settings

- **AI prompt** sends its prompt to the active AI provider.
- **Document lookup** asks your documents the way Ask Your Files does, with the prompt as the question, and passes on the answer. Settings (optional): `{"collection": "Contracts"}` limits it to the collection with that name, in any letter case. When there is no such collection, the step fails and says so.
- **Text transform** applies one operation to its template text, or to the previous output when the template is empty. Settings (optional): `{"transform": "lowercase"}`; the transforms are uppercase, lowercase, titlecase, trim, extract_lines, word_count, char_count, reverse_lines, deduplicate_lines, sort_lines, and number_lines. Without settings, the text is made uppercase.
- **Condition** tests the previous step's output and outputs one of two texts; it does not skip steps. Settings (required): `{"condition": "contains", "value": "urgent", "trueBranch": "Urgent: {{previous_output}}", "falseBranch": "{{previous_output}}"}`. The conditions are contains, not_contains, starts_with, ends_with, equals, matches (a regular expression), and length_greater_than (a whole number in quotes, such as "100"); comparisons ignore letter case. A branch that is left out passes the previous output through.
- **Output format** reformats its template text or the previous output. Settings (optional): `{"format": "bullet_list"}`; the formats are json, markdown, html, bullet_list, and numbered_list, and `prefix` and `suffix` add text before and after the output.

The empty box under **Step settings (JSON)** shows an example, the line under the box lists what the type reads, and a mistake is described under the box as you type. A workflow is not saved while any step's settings have a problem. Setting names are case-sensitive, and text values go in double quotes.

### Running and inspecting

Type or paste the input under **Run Workflow** and click **Run**; **Cancel** stops the run. **Step Outputs** shows what each step produced, with tokens, and **Final Output** the result. Runs record progress, per-step output, model, tokens, duration, and any error, and **Recent Runs** reopens a stored result with **Open Result**, without running the workflow again.

### Saving and sharing

- **Copy to Clipboard** copies the result, **Save as Document** adds it to the Knowledge Vault (it becomes searchable after indexing), and **Export Result** saves it as a file in the Exports folder of the data folder.
- **Copy as JSON** puts a workflow's definition on the clipboard. **Import Workflow** takes such a definition, pasted in, and adds the workflow.
- **Edit** and **Delete** are offered for your own workflows. Deleting asks first; it also removes the results of the workflow's runs, but not results you saved as documents.

---

## 18. Smart Inbox

Smart Inbox is where pages you clip with the browser extension wait until you decide what to do with them; they reach the Knowledge Vault only when you accept them. Calendar events and emails from the connectors, and items that data connector plugins add, appear here already accepted, because they are imported into the vault as they arrive. Files from watch folders go straight to the vault.

### Items

Each item shows its name, its status, and its file type or, for a browser clip, **Web clip**. Once generated, **AI Preview** shows a short summary with the suggested collection and tags. The **Status** list at the left (**Waiting**, **Accepted**, **Rejected**, **Deferred**, **All**) chooses which items are shown and counts them.

### Actions

| Key | Result |
| --- | --- |
| Generate AI Previews | For each waiting item without a preview, asks the active AI provider for a two- or three-sentence summary of the first 2,000 characters, a suggested collection, and up to five tags. **Stop Generating** ends it and keeps the previews made so far |
| Accept | Imports the item into the vault, into the collection chosen under **Target collection**, or, with **As suggested**, into the suggested one when it names one of your collections. Suggested tags are only shown |
| Defer | Changes the status only |
| Reject | Changes the status only; nothing is imported |
| Accept All Waiting | Accepts every waiting item, into the collection chosen under **Target collection** or else each into its suggested one |
| Delete Accepted and Rejected | Asks first, then deletes the entries of accepted and rejected items and keeps deferred ones; documents already imported stay in the vault |

When the same content is already in the vault, accepting an item does not import it twice.

---

## 19. Weekly Digest

Weekly Digest is a report on the last seven days, computed from the database; no AI model writes it.

### What a digest shows

- **New Documents**, **Conversations**, **Searches**, **Tokens Used** in chat messages, and **Storage added** by the new documents.
- **Top Searches**, **Top Collections** (by documents added), and **File Types Imported**, up to five each, with the change from the seven days before.
- **Most Active Conversations**: three, with their message and token counts.

### Actions

- **Generate Digest** builds a report for the last seven days; the period is fixed and nothing runs on a schedule.
- **Report History** opens earlier reports.
- Reports stay in the app: there is no export or email delivery.

---

## 20. Past Self and Draft as Me

Agent-X keeps a local record of views you state in AI Chat, built with fixed word rules on English phrasing, not with an AI model: a sentence with "I think", "I believe", or "I feel" followed by "that" becomes a belief with a topic and a stance, and each message you send updates a simple voice profile (words per sentence and formality). AI replies with marker words such as "key insight" or "important", and each annotation you save, are also kept as insights.

### Past Self

The list on the left holds every topic you have stated a view on, the latest first; **Find a topic** narrows it to those that contain your words. Pick a topic to see:

- **Your view then.** **First recorded** (the default) shows the first view you gave; **A week ago**, **A month ago**, **A year ago**, and **On a date** show the view you held at that time. When your view changed later, today's view stands under it with the date of the change. Below are the dates of the first and the last record and the confidence, which comes from how firmly the sentence was worded.
- **What you wrote:** the message the view was first read from.
- **Conversations and documents around then:** up to three of each that name the topic, from within 30 days of that time.
- **Saved insights on this topic:** up to five that share at least two of the topic's words. Insights cannot be edited or deleted in the app.

### Draft as Me

Say under **What to write** what you need and, if you like, a **Goal (optional)**. **Follow my views from** chooses today's views or those of a week, a month, or a year ago. Then click **Generate Draft**. The section shows the writing style the draft follows: Casual, Balanced, or Formal, the words per sentence, and the number of messages it was measured from. Your active AI provider writes the draft; the request includes this style, up to five views you had recorded by the chosen time on topics that share a word with your request, and up to three related insights. The draft appears as it is written; **Cancel** stops it. A note under the draft names the model and the views that were used. **Copy Draft** puts the finished draft on the clipboard. With a cloud provider, this text leaves your computer; nothing is sent when no AI provider is available.

---

## 21. Analytics

Analytics (`Ctrl+Shift+A`) shows how you use Agent-X, computed on this computer from your own data when the page opens and when you click **Refresh**. Days begin and end at midnight in your time zone. A group without data is not shown, and figures that cannot be read are left out with a line that says so.

| Group | Contents |
| --- | --- |
| Totals | Conversations, messages, tokens in conversations (with the averages per message and per conversation), documents and how many are indexed, searches, and workflow runs |
| Activity | Conversations, documents imported, and searches per day over the last 30 days, with the busiest day |
| Workflows | Runs, success rate, average time, workflows used in 30 days, the most used workflows, and the latest runs |
| Response time | Average, median, the time 95% of replies are faster than, fastest, slowest, and speed in tokens per second |
| Models | Models by number of conversations |
| Document Types | The vault by file type |
| Conversation summaries | How many conversations are summarized, out of date, or waiting for a summary, and the latest summaries |
| Conversation Themes | Groups of conversations with related summaries, and their activity over 30 days |
| Find past messages | Searches past messages across conversations by meaning; **Open Chat** opens the conversation of a match |

---

## 22. Model Manager

Model Manager works on the active AI provider: Ollama models when Ollama is active, the model files (.gguf) of the built-in provider when it is active (only the Llama 3.2 3B and 1B files of its catalog can be downloaded; other GGUF files can be copied into its models folder), and a read-only list for OpenAI and Anthropic. It also installs the speech-to-text model.

### Models

- **Installed Models** lists each model with its size on disk, parameters, context, quantization, family, and date.
- **Set Active** makes a model the active provider's model everywhere. For Ollama, OpenAI, and Anthropic it is stored in Settings and kept after a restart; with the built-in provider it is not stored, and holds until you save settings or close Agent-X. While a [profile](#profiles) with a model of its own is in use, it holds until you stop the profile, and Settings are not changed. The model in use is marked **Active**.
- **Download a Model**: type a **Model name**, or pick one under **Popular models**, and choose **Download**. The page shows the progress and can cancel it. **Browse Models** opens the Ollama library in your browser.
- **Delete** asks first and says how much space it frees. To use the model again, download it again.
- **Refresh** checks the connection and lists the models again.

### Speech-to-Text Model

This section installs the Whisper base model (`whisper-base`, about 142 MB) that transcribes imported audio files and voice input in AI Chat on this computer. It says whether the model is installed and how much space it takes. **Download** fetches the model with a progress bar, **Cancel download** stops and keeps nothing, and **Remove** deletes it. Nothing is downloaded until you choose **Download**. After a download, audio files that could not be transcribed without the model are queued again, and the page says how many.

### Embedding models

A model whose name contains `embed`, `nomic`, `bge`, or `minilm` counts as an embedding model: setup offers it as one, and AI Chat leaves it out of its model box.

---

## 23. Hardware Advisor

Hardware Advisor reads what this computer has and lists the Ollama models that fit. The readings stay on this computer. The advisor runs no benchmarks and does not check CUDA, ROCm, or oneAPI support.

### What it reads

- **Video Memory** and the graphics card. When there are several cards, the one with the most memory of its own counts. A card that borrows the computer's RAM has no video memory of its own and says so.
- **Processor cores** and the processor.
- **Total RAM**, how much of it is available, and how much is in use.
- A neural processor, when there is one. The models here do not use it.

**Refresh** reads everything again, for example after docking the laptop or closing a large program.

### Recommended Models

- **Memory for a model** is the graphics card's memory. Without a card of that kind it is a part of the available RAM.
- **Model size** is the largest size that fits, in billions of parameters.
- The chat, code, and embedding models below are the largest that fit, with their download size. When none fits, the smallest one is listed.

**Download** fetches a model and shows the progress in its row. An installed model shows a green lamp in place of the key. The models run in Ollama, so installing them here needs Ollama as the active provider.

### If answers are slow

- Choose a smaller or quantized model: one that does not fit into video memory runs partly on the processor.
- Keep the context window small on a computer with little memory.
- Use a small embedding model such as `all-minilm` for a large vault.

---

## 24. Backup and Restore

Backup and Restore protects local Agent-X data. A backup is a single `.agentxbak` file.

### What a backup contains

- The Agent-X database: extracted document text and passages, embeddings, conversations, workflows, collections, annotations, and history.
- With **Include pages saved by Web Import** on: the document files Agent-X keeps in its own storage folder, which are the pages saved by Web Import (`WebImports`). Files you imported from other folders are indexed where they live and are not copied into the backup; back those folders up separately.
- Never included: settings and API keys, the database encryption marker (`encryption.info.json`), logs, downloaded models, plugins, and caches.

If database encryption is on, the database inside the backup stays encrypted with this installation's key, so only this installation, on the same Windows account, can restore it.

### Backup options

| Option | Purpose |
| --- | --- |
| Destination Folder | Folder where the backup file is written |
| Include pages saved by Web Import | Adds the web-imported document files described above |
| Encrypt backup (AES-256) | Encrypts the backup file with a password, entered under **Encryption password**. The password is needed to restore and cannot be recovered |
| Notes (optional) | A line shown with the backup in the list, such as what it was made for |

### Scheduled backups

Scheduled backups are off by default. To turn them on, open **Backup & Restore**, turn on **Back up automatically** under **Scheduled Backups**, adjust the fields below, and select **Save Schedule**. The schedule applies at once: saving starts it, or stops it when the switch is off. There is no need to restart Agent-X or edit a file.

- **Interval (hours)** (1 to 720, default 168, which is weekly): a backup is due one interval after the last scheduled backup. One that is due when the schedule starts (at launch, or when you save it) runs about five minutes later. Scheduled backups run only while Agent-X is running.
- **Scheduled backups to keep** (default 5): after each scheduled backup, the oldest scheduled backups beyond this number are deleted (0 keeps all). Manual backups are never deleted this way.
- **Destination Folder**: leave it empty to use `%LocalAppData%\AgentX`; a folder on another drive is safer. Agent-X creates the folder when you save, and does not save a folder it cannot create.
- **Encrypt scheduled backups (AES-256)**: protects every scheduled backup with the password you enter. You need it to restore those backups. It is stored in `settings.json`, encrypted with Windows DPAPI.

The schedule is kept in the `backupSchedule` section of `%LocalAppData%\AgentX\settings.json`.

Backups raise no notifications; the Backup lamp on the instrument strip shows how old your latest backup is. It turns red when a scheduled backup fails, for example because the drive is not connected; Agent-X then tries again within the hour.

### Restore behavior

The backups made on this computer are listed under **Restore from Backup**, newest first, with their date, size and note: select **Restore** on one of them. For any other backup file, choose it under **Backup File** and select **Restore**. A backup whose file has been moved or deleted says **File not found**. **Delete** asks first, then deletes the backup file. If the backup is encrypted, Agent-X asks for its password, and asks again when the password is wrong.

Restore checks the backup before changing anything: the file is decrypted and validated, and its database is unpacked next to the current one and verified with this installation's database key. A backup made before you turned on database encryption is encrypted with the current key as it is restored. Only then is the current database replaced. If anything fails after that point, the previous database and document files are put back.

Restore replaces the database with the backup's database and puts the backup's web-imported document files back, overwriting files with the same name; other files in that folder are left in place. It does not change settings, API keys, or the encryption marker. While the database is replaced, other work in Agent-X (indexing, sync, status updates) waits, and semantic search closes its connection and then reloads its index from the restored database. Restart Agent-X when the restore completes, with the **Restart Agent-X** key that appears under the result: open pages and cached search results keep the previous data until then, and the restored database is upgraded to the current version at startup.

- If Agent-X reports that the database is in use, another program, such as a second Agent-X window, has the database file open. Close it, then restore again. Nothing is changed in that case.
- A backup whose database is encrypted with another key (another installation or Windows account) is refused, and nothing is changed.

### When to make a backup

Make a fresh backup before you:

- turn on database encryption;
- install a new version of Agent-X;
- import a large number of documents;
- change the sync scope;
- move to another computer;
- delete many documents.

---

## 25. Collaborative Sync

Collaborative Sync exchanges records between Agent-X installations through a folder they can all reach, such as a network share or a OneDrive or Dropbox folder, with no server and no account. Each installation writes its changes there as encrypted packages (`.axs` files, AES-256, with a key derived from the **Encryption Key** passphrase) and reads those of the others. Every computer reads every package and remembers which ones it has read; the packages stay in the folder.

All computers that share a folder need Agent-X 2.3.0 or later.

### What is synced

- Documents (their details), collections, tags, conversations (without their messages), annotations, and system prompts.
- With **Sync Scope** set to **Selected Collections**, only those collections (and their parent collections), their documents, and those documents' annotations are sent; tags, conversations, and system prompts are left out.

### What is not synced

- Original files, their text, and their index. A document whose file is at the same path on the other computer is indexed there; otherwise it is marked **Failed** there, with the reason.
- Chat messages and settings.
- Which documents a collection holds: collections arrive empty.

### What happens when you delete

- A document, annotation, or collection you delete is deleted on the other computers at their next sync: a document with its searchable text and its annotations, a collection without its documents. The files on disk are never touched. The question before the deletion says when sync is involved.
- The later action wins. If you annotate a document after it was deleted elsewhere, it stays and returns to every computer. If it is gone already, import its file again: it returns everywhere, without the annotations from before.
- A conversation disappears elsewhere only where the copy has no messages. Where the messages are, delete it there.
- A computer that is new to the sync folder, or that changes the folder or the key, keeps what it has.
- With **Selected Collections**, a computer loses only what is in those collections and what sync brought to it.
- If you changed the file of a document, delete the document on the computer where you changed it. Deleted on another one, it stays there.
- After you restore a backup, the next sync deletes again what the other computers deleted since. To get a document back, import its file again after that sync.
- Every computer needs a version later than 2.5.1. Older ones ignore deletions, and what you deleted with an older version has to be deleted once more on the other computers.
- Encrypted packages already in the sync folder can still hold the name, summary, and annotations of a document you deleted since, but not its full text.

### Configuration

| Field | Meaning |
| --- | --- |
| Sync Folder | Local, network, or cloud-synced folder used for the exchange (**Browse** picks one) |
| Encryption Key | The passphrase for the packages; it must be the same on every installation |
| Sync Scope | **All**, or **Selected Collections** with the list **Collections to Sync** |
| Sync Interval | How often a sync runs while **Sync automatically** is on: every 5, 15, or 30 minutes, every hour, or every 2 hours |

**Save Configuration** stores the settings. After a change of the folder, the passphrase, or the scope, the next sync sends everything again. **Sync automatically**, under **Sync Status**, can be switched on once the folder and the key are saved.

### Syncing by hand

**Sync Now** sends local changes, reads the new packages of the other computers, and says how many changes were sent and received, and how many were skipped because the copy here is newer. A sync that takes longer than 10 minutes is stopped. **Sync Status** shows **Last synced**, **Pending changes**, and **Duration**; its **Refresh** key reads them again.

### History and conflicts

When the same item was changed on two computers, the newer change wins, on every computer. There is no merging, and nothing to settle by hand. **Sync History** lists the last 50 imports and exports with their result, the number of changes, and, for a failed one, the reason.

---

## 26. Calendar, Email, and Plugins

The Calendar and Email pages set up the two built-in connectors. Two providers are supported, Microsoft (Outlook) and Google (Gmail and Google Calendar), both through OAuth; there is no CalDAV, IMAP, or Exchange Web Services connector. The connectors only read your account: they never send, reply, or change anything, and they do not trigger workflows.

### Accounts and their credentials

Agent-X ships no OAuth client, so connecting needs your own. Open **Credentials** beside the account, enter it and click **Save Credentials**; **Connect** then signs in through the browser, and **Cancel** stops waiting for the sign-in. The Calendar and Email pages share the credentials and the sign-in, so an account connected on one page is connected on both, and **Disconnect**, which asks first, stops both. What is already in the vault stays. No restart is needed.

- **Google** (Gmail and Google Calendar): in the Google Cloud Console (APIs & Services > Credentials), create an OAuth client ID of type Desktop app in a project with the Gmail API and Google Calendar API enabled and your account added as a test user. Enter the **Client ID** (it ends with `.apps.googleusercontent.com`) and the **Client secret**. The secret is masked until you click **Show** and is stored encrypted.
- **Microsoft** (Outlook mail and calendar): in the Microsoft Entra admin center (App registrations), register an app for accounts in any organizational directory and personal Microsoft accounts, and under Authentication add the Mobile and desktop applications platform with the **Redirect URI** shown on the page (`http://localhost:8401/oauth/callback` by default). Enter the **Application (client) ID**; no secret is needed.
- The form refuses spaces or line breaks, a Google client ID that does not end with `.apps.googleusercontent.com`, a Google client ID without its secret, and a Microsoft ID that is not in the form `00000000-0000-0000-0000-000000000000`, with a message under the field.
- To remove a provider, clear its client ID and save; the Google secret is removed with it.
- To change a client ID while an account is connected, first click **Disconnect** beside the account, then save the new ID and connect again. Changing only the Google client secret keeps the account connected.

### Calendar

| Control | Meaning |
| --- | --- |
| Sync Now | Reads the calendars at once |
| Last synced, Schedule | When the last sync ran and what it did, and when the next one is due |
| Sync on a schedule | Off by default |
| Interval (minutes) | 5, 10, 15, 30, or 60; 15 by default |
| Days back, Days ahead | 90 and 30 by default, up to 365 each |
| Include attendee details, Include event descriptions | What is kept of each event; both on by default |

**Save Settings** stores the choices. The first sync of a day, or after the days were changed, reads the whole range, so that meetings that have come into it arrive; later ones read only what changed.

An event that is deleted at the source (or, for Google, cancelled), or that no longer appears in the synced date range, is retired on the next sync. If it never reached the vault, it leaves the Smart Inbox. If it did, its vault document is kept, never deleted, and is marked instead: its name ends in "removed" and its text says why. An event that only aged out past the start of the range is left as it is.

### Email

| Control | Meaning |
| --- | --- |
| Sync Now; Last synced, Schedule; Sync on a schedule | As on the Calendar page |
| Interval (minutes) | 5, 10, 15, 30, or 60; 10 by default |
| Messages per sync, at most | 50 by default, up to 500 |
| Days back | 30 by default, up to 365 |
| Include attachment names in search index | Off by default. Attachments themselves are not downloaded |
| Folders to sync | The folders of every connected account; mail is read only from the checked ones (only the inbox by default). The Gmail and Outlook inboxes share one entry. **Refresh folders** reads the list again |

Each message is filed under a category such as action required, meeting, financial, newsletter, or notification by fixed keyword and sender rules; no AI model sorts your mail. A message without a plain-text part is stored and indexed as readable text converted from its HTML.

Each synced event or message is added to the Smart Inbox as an already-accepted item and imported into the vault as a searchable document.

### Plugins

The Plugins page installs and manages plugins, packages that end in `.agentx-plugin` or `.zip`. A plugin runs with the same rights as Agent-X itself and is not isolated, so install only plugins you trust.

- **Install Plugin** adds one from a file. It is off until you open it in the list and switch it on.
- A plugin's plate shows its details, its settings when it has any, and its documentation when it brings a README.
- **Uninstall Plugin** asks first, then deletes its folder with any data it keeps there.
- **Select** lets you enable, disable, or uninstall several plugins together.

Two types do something in this version: **Document format** adds file types the vault can read, and **Data connector** brings items into the Smart Inbox and the vault. The other types (AI provider, Quick Action, Workflow step, Theme, Extension) can be installed and are listed, but Agent-X does not call them yet.

---

## 27. Annotations

Annotations are highlights and notes on the text of vault documents.

### Creating annotations

Open a document's preview in the Knowledge Vault by clicking its row. **Document Text** shows the indexed text one passage at a time, with the passage's number and the keys **Previous** and **Next**. Select text in the passage to open **New Annotation** with the selection, add a note under **Note (optional)** if you like, and click **Save Annotation**; **Cancel** discards it. Annotations are saved in yellow, and moving to another passage or document drops an unsaved selection. A document that is not indexed yet has no text to annotate. **Annotations** in the preview lists those of the document, newest first; **Delete** on one of them asks first.

### The Annotations page

- **Search annotations** by their highlighted text or note.
- **Filter by color**; the list shows how many annotations each color has.
- **Edit** changes the note and the color (Yellow, Green, Blue, Red, or Purple).
- **Delete** asks first and names the document; the document itself is not changed.
- **Export as Markdown** saves every annotation to a Markdown file you name.

The passage text is not highlighted where annotations are. Annotations do not affect Ask Your Files or search ranking, and they are not part of the Weekly Digest or the Knowledge Graph. Each new annotation also becomes an insight (see [Past Self and Draft as Me](#20-past-self-and-draft-as-me)). Deleting a document deletes its annotations.

---

## 28. Settings

Settings (`Ctrl+,`) is one scrolling page of sections. **Save Settings** (`Ctrl+S`) stores your changes in `settings.json` in the data folder, with API keys encrypted by Windows, and applies them; it can be pressed only when something has changed. Theme, language, watch folders, and database encryption take effect at once, without saving. **Reset to Defaults** asks first, then restores and saves the defaults and clears the API keys you entered; the theme, the language, the watch folders, the API token, and database encryption stay as they are. Backups do not include settings.

### AI Providers

- **Active Provider**: Built-in model, Ollama, OpenAI, or Anthropic Claude.
- **Built-in model**: **Automatic GPU layers** is on by default and gives an NVIDIA GPU 16 layers with 2 to 4 GB of video memory, 28 with 4 to 6 GB, 33 with 6 GB or more, and none below 2 GB. Turning it off shows **GPU Layers** (0 to 999; 0 keeps the model on the CPU). Layers run on the GPU only when the NVIDIA CUDA 12 Toolkit is installed, and saving reloads the model.
- **Ollama**: **Ollama address**, **Default Chat Model**, and **Embedding Model**.
- **OpenAI** and **Anthropic Claude**: **API Key**, **API address**, and **Default Model**.
- **Test Connection** checks Ollama, OpenAI, or Anthropic. Anthropic offers no embeddings, so documents are indexed with the built-in model, Ollama, or OpenAI.

### Appearance

- **Theme**: Dark, Light, or System Default.
- **Language**: "Windows default", which follows the Windows display language, or one of the six languages, each listed by its own name. Pages that are already open keep the old language until a restart, so **Restart Agent-X** appears after a change; it waits until other changes on the page are saved.

### Multi-Model Routing

**Automatic routing** (off by default) chooses the provider for each AI Chat message by what it asks. Other pages keep using the active provider. **Routing Profile** decides where a message goes:

- **Balanced** (the default) sends analysis to OpenAI and code and creative writing to Anthropic, and leaves the rest to Ollama or the built-in model.
- **Quality Optimized** sends analysis, code, and all writing to OpenAI, or to Anthropic without an OpenAI key.
- **Cost Optimized** leaves everything to Ollama or the built-in model.

If none of the providers a profile prefers can be reached, the active provider answers.

### Cost Tracking

**Total spend** and **Today** (from local midnight) estimate what OpenAI and Anthropic calls cost, from the app's built-in price table. **Tokens, all requests** counts the tokens of the OpenAI, Anthropic, and Ollama calls it tracks; local models cost nothing. The totals survive restarts, and the details of each call are kept for 90 days in `usage-history.json` in the data folder. There are no breakdowns by model, conversation, or feature, and no budget caps.

### Answers

**Temperature** (0 to 2, 0.7 by default), **Max Tokens** (256 to 32,768, 4,096 by default), and **Context Window** (2,048 to 131,072, 8,192 by default). They apply to every conversation.

### Knowledge Vault

- **Passage Length (tokens)**: 128 to 2,048, 512 by default. No passage is longer than this.
- **Passage Overlap**: 0 to 256, 50 by default. It must be smaller than the passage length; otherwise nothing is saved, and the page says why.
- **Passages per Answer**: 1 to 20, 5 by default. How many passages Ask Your Files reads.
- **Auto-index watch folders** and **Watch Folders**: see [Knowledge Vault](#10-knowledge-vault).

A new passage length or overlap applies to documents indexed from then on. Re-index the others to change theirs.

### Research Mode

- **Web search in chat** lets the **Research** key in AI Chat add web search results to answers. It needs a **Search Provider** (Brave Search, Serper, or SearXNG) and, under **API Key or Instance URL**, the key for Brave or Serper or the address of your SearXNG instance. **Max Search Results** is 1 to 20 (10 by default), and **Cache Duration (minutes)** 5 to 1,440 (60 by default).
- **Screen awareness in Quick Chat** (off by default) adds the text of the window in front to your Quick Chat questions.

### Storage and Connections

- **Data Location** shows where the data folder is.
- **Local API** (on by default) serves the browser extension and the Android app on `http://localhost:9846`. Turning it on or off takes effect when you save. **API Token** has **Show**, **Copy**, and **Regenerate**; regenerating revokes the old token at once, so paired clients stop working until you paste the new one.

### Database encryption

Agent-X can encrypt the local SQLite database with SQLCipher (AES-256). The switch under **Database Encryption** reads **Encrypted** or **Not encrypted**. The key is managed automatically and tied to your Windows user account.

Before you turn it on:

1. Create a fresh backup.
2. If the data matters, check that the backup can be restored.
3. When you copy the data folder by hand, keep `encryption.info.json` with the encrypted database.

Turning encryption off is not supported in this release. Restoring a backup keeps encryption on: a backup made before encryption was turned on is encrypted with the current key as it is restored. Because the key is tied to this installation and Windows account, a backup of an encrypted database cannot be restored on another computer.

---

## 29. Command Palette, Jump To, and Shortcuts

### Command Palette

Open the command palette with `Ctrl+K` or `Ctrl+Shift+P`. Type to filter the pages and a few actions (New Conversation, Import Files, Toggle Theme) plus the shortcuts of the page you are on, press `Enter` to open the lit row (the best match stands first), and press `Esc` to close the palette.

### Jump To

Open Jump To with `Ctrl+P` to open a page, a document, or a conversation by name. It lists every page, including **Onboarding**, then your documents and conversations. The list shows up to 100 rows; every document and conversation can be found by typing its name.

### Keyboard Shortcuts list

Open the **Keyboard Shortcuts** list with `F1` or `Ctrl+Shift+/`. It lists the global shortcuts plus the ones the current page registers; it has no search box. Shortcuts are fixed in this release; they cannot be changed.

### Global shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+K` | Command Palette |
| `Ctrl+Shift+P` | Command Palette |
| `Ctrl+N` | New conversation in AI Chat |
| `Ctrl+I` | Knowledge Vault |
| `Ctrl+F` | Semantic Search |
| `Ctrl+Shift+F` | Semantic Search |
| `Ctrl+,` | Settings |
| `Ctrl+Shift+A` | Analytics |
| `Ctrl+Shift+O` | Operations |
| `Ctrl+D` | Dashboard |
| `Ctrl+Shift+W` | Workflows |
| `Ctrl+Shift+E` | Web Import |
| `Ctrl+G` | Knowledge Graph |
| `Ctrl+P` | Jump To |
| `F1` | Keyboard Shortcuts list |
| `Ctrl+Shift+/` | Keyboard Shortcuts list |
| `Ctrl+1` to `Ctrl+9` | Dashboard, AI Chat, Ask Your Files, Semantic Search, Knowledge Vault, Collections, Workflows, Model Manager, Settings |
| `Win+Shift+A` | Quick Chat, from anywhere in Windows |

### Page shortcuts

| Page | Shortcut | Action |
| --- | --- | --- |
| AI Chat | `Ctrl+Shift+N` | New conversation |
| AI Chat | `Ctrl+B` | Show or hide the conversation list |
| Knowledge Vault | `F5` | Refresh the document list |
| Settings | `Ctrl+S` | Save settings |

---

## 30. Instrument Strip, Notifications, and Tray

### Instrument strip

The strip along the bottom of the window belongs to every page. From left to right it holds:

- **Menu**: hides and shows the navigation rail.
- **Model**: the lamp is green when the active AI provider answers, and amber when it does not. The display beside it names the model in use, or says which provider is not available, and at its right the name of the [profile](#profiles) in use.
- **Queue**: how many documents wait to be indexed.
- **Vault**: how many documents the vault holds. In a narrow window the two counts are left out.
- **Inbox**: amber when items wait in the Smart Inbox, dark otherwise.
- **Sync**: green when sync is set up and in order, blue while a sync runs, red when the last one failed, dark when sync is not set up.
- **Jobs**: blue while a workflow runs, red when the latest run failed, amber when that could not be read, dark otherwise.
- **Backup**: green when the latest backup is at most a week old, amber when it is older, red when the last scheduled backup failed or the backup files cannot be found, dark when there is none.
- **Local** or **Network**: a green **Local** when nothing is set up to send data off this computer, an amber **Network** otherwise.
- The version of Agent-X.

Point at a lamp to read its state in words. Click a lamp, lit or dark, to open its page: **Model** opens Model Manager, **Inbox** the Smart Inbox, **Sync** Collaborative Sync, **Jobs** Operations, **Backup** Backup & Restore, and **Local** or **Network** Settings. Lamps change by themselves as the state changes; there is nothing to confirm. The strip reads most states every 30 seconds, and backups and jobs about every two minutes; a change of profile shows at once.

### Notifications

Short messages appear at the top right of the window for AI Chat (errors, and confirmations such as a new branch or a saved export) and for the download of the speech-to-text model. **Dismiss** closes one. Everything else is reported on its own page. Follow background work on the strip and in Operations.

### System tray

Closing the window leaves Agent-X running in the tray, so that watch folders, sync, and scheduled backups go on. Double-click the tray icon to open the window again. Its menu has:

- **Open Agent-X**
- **Quick Chat**
- **Settings**
- **Exit**, which ends the program

Its tooltip shows whether the AI provider is connected and the document count.

---

## 31. Privacy and Security

### Local-first security model

- Agent-X sends no telemetry: no usage analytics, crash reports, or logs of AI calls.
- The built-in local model is the default AI provider.
- The local API used by the browser extension and the Android app listens on `localhost:9846` only and requires its token, except for the check whether Agent-X is running.
- Log files hold no search texts, questions, or titles, only their length. Names of files, folders, collections, tags, workflows, and profiles do appear in them.
- The vault, settings, logs, embeddings, and conversations stay in the user's profile directory.
- Optional SQLCipher encryption protects the database at rest.
- DPAPI protects secrets tied to your Windows account: API keys, the Google client secret, the scheduled-backup password, and the database key.
- Network use is limited to what you set up or start (see [Optional external connections](#optional-external-connections)). **Screen awareness in Quick Chat** is off unless you turn it on in Settings.

### Provider keys

API keys are entered by you and stored locally, encrypted. They are only sent to their respective providers when those providers are used.

### Open-source license

Agent-X is free and open-source software released under the MIT License. Every capability is available to every user: there are no tiers, no activation, no document limits, and no subscription checks of any kind. **Open Third-Party Notices** on the Terms of Service page opens `THIRD-PARTY-NOTICES.txt`, the notices and licenses of the software, fonts, and models Agent-X is built with. The file is installed with the app.

---

## 32. Troubleshooting

### Ollama not detected

1. Run `ollama list`.
2. Confirm Ollama is listening on `http://localhost:11434`.
3. Check **Ollama address** in Settings > AI Providers and use **Test Connection**.
4. Restart Ollama.

### Models do not appear

1. Pull at least one model with `ollama pull <model-name>`.
2. Confirm `ollama list` shows it.
3. Test the connection to Ollama in Settings.
4. Choose **Refresh** on the Model Manager page. It lists the models of the active provider only.

### Another model answers than the one in Settings

1. Look at the strip: when it names a profile, that profile's model answers. Choose **Stop Using** on the Profiles page to return to the model from Settings.
2. Open the profile. If its model is missing, a line under **Model** says so, and the model from Settings answers.
3. If **Automatic routing** is on in Settings, another provider may have answered.

### Documents remain pending or fail

1. Read the reason on the document's row in the Knowledge Vault, in its preview, or under **Recently imported documents** on the Operations page.
2. Check that an embedding model is available: with the default **Embedding Model** setting, the built-in model must be installed or Ollama must be running with `all-minilm` pulled.
3. For audio files, install the speech-to-text model on the Model Manager page; waiting files are queued again.
4. Confirm the original file is still where it was imported from; indexing reads it again.
5. Use **Re-index** in the Knowledge Vault or **Retry Index** in Operations.

### Search returns no results

1. Confirm documents are indexed.
2. Try Hybrid mode.
3. Use fewer or other words.
4. Choose **Clear Filters**, or lower **Min relevance** under **Advanced**. While a profile with collections is in use, the search starts in those only; choose **All collections** to search every document.
5. Re-index after changing the embedding model.

### Ask Your Files gives weak citations

1. Choose a collection (single documents cannot be selected).
2. Use a more specific question.
3. Re-index the source documents.
4. Raise **Passages per Answer** in Settings, or put **Passage Length (tokens)** back to 512 and re-index.
5. Read the document's text in its preview to check that it was extracted completely.

### Workflow run fails

1. Open the run from Workflows or Operations.
2. Read the reason under **Step Outputs**.
3. Confirm the model or provider can be reached.
4. For a step with settings, read the message under its settings box.
5. Lower **Max Tokens** or **Context Window** if the model runs out of memory.

### Sync fails or changes do not arrive

1. Check that the sync folder can be reached from every computer.
2. Check that every computer uses the same encryption key and runs Agent-X 2.3.0 or later.
3. Read the reason under **Sync History**.
4. Choose **Sync Now**. A package that could not be read is tried again.

### Responses are slow

1. Use a smaller or quantized model; the Hardware Advisor suggests sizes for your GPU memory or RAM.
2. Lower **Context Window** or **Max Tokens** under Settings > Answers.
3. The built-in model uses an NVIDIA GPU only when the NVIDIA CUDA 12 Toolkit is installed; **Automatic GPU layers** under Settings > AI Providers then picks the layer count, or turn it off and set **GPU Layers** yourself. Ollama uses a supported GPU on its own.

A large model needs time to load before its first word. Agent-X waits up to 15 minutes for Ollama to begin an answer, and up to 5 minutes for OpenAI or Anthropic.

### High memory usage

1. Use a smaller or quantized model.
2. Lower **Context Window**.
3. Close other memory-heavy programs.
4. Follow the Hardware Advisor.

### App starts into onboarding unexpectedly

Check `%LocalAppData%\AgentX\settings.json`. If `"onboardingCompleted"` is missing or false, onboarding runs. Finish the wizard or set the value to `true` while the app is closed.

---

## 33. FAQ

**Does Agent-X send my data to the cloud?**

Not by default. The built-in model (the default provider) and an Ollama server on the same computer keep documents and prompts on your computer. Data is sent out only when you use a cloud provider, routing with a cloud key, an OpenAI embedding model, an Ollama server on another computer, a connector, or a web feature.

**Can I use Agent-X without a GPU?**

Yes. Models then run on the processor and are slower. Use smaller models and the Hardware Advisor.

**What is the difference between chat and embedding models?**

Chat models write text. Embedding models turn text into vectors, which Semantic Search, Ask Your Files, and the search for similar documents use.

**What happens when I delete a document?**

Agent-X asks first. Deleting removes the vault record, passages, embeddings, keyword entries, tags, collection memberships, and annotations; it cannot be undone. The original file on disk is never deleted.

**Where is my data?**

In `%LocalAppData%\AgentX\`.

**Can I move Agent-X to another computer?**

Backup & Restore moves the database and the pages saved by Web Import; files you imported from other folders are not in the backup, so copy them to the same paths or import them again. A backup of an encrypted database can only be restored by the installation and Windows account that created it. Collaborative Sync exchanges records only: no document files and no chat messages.

**Why should I use collections if search already works?**

They limit Ask Your Files, Semantic Search, document lookups in workflows, and sync to one project. To use several collections together, or a model of its own for the project, make a [profile](#profiles).

**When should I use Workflows instead of Quick Actions?**

Use Quick Actions for a single task on one document. Use Workflows when the same steps should be repeated, inspected, saved, or exported.

---

## 34. Supported File Types

### Documents

| Extension | Type | Processing |
| --- | --- | --- |
| `.pdf` | PDF | Text layer, page by page, with document metadata; scanned PDFs without a text layer are rejected (no OCR) |
| `.docx` | Word document | OpenXML paragraph text, including tables |
| `.doc` | Legacy Word | Not supported; save the file as `.docx` first |

Excel, PowerPoint, EPUB, and RTF files are not supported.

### Text and data

| Extension | Type | Processing |
| --- | --- | --- |
| `.txt` | Plain text | Direct text extraction |
| `.csv` | CSV | Read as plain text |
| `.log` | Log | Plain text extraction |
| `.xml` | XML | Plain text extraction |
| `.json` | JSON | Plain text extraction |
| `.yaml`, `.yml` | YAML | Plain text extraction |
| `.toml` | TOML | Plain text extraction |
| `.ini`, `.cfg` | Config | Plain text extraction |

### Markdown

| Extension | Type | Processing |
| --- | --- | --- |
| `.md` | Markdown | Markdown-aware text extraction |
| `.markdown`, `.mdx` | Markdown | Markdown-aware text extraction |

### Images

| Extension | Type | Processing |
| --- | --- | --- |
| `.png` | Image | Windows OCR in the languages of your Windows profile |
| `.jpg`, `.jpeg` | Image | Windows OCR in the languages of your Windows profile |
| `.bmp` | Image | Windows OCR in the languages of your Windows profile |
| `.tiff` | Image | Windows OCR in the languages of your Windows profile |

An image without text is kept with nothing to search; with no OCR language installed, the import fails with a message. Images are not sent to a vision model.

### Web shortcuts

| Extension | Type | Processing |
| --- | --- | --- |
| `.url`, `.webloc` | Web shortcut | Imports the page the shortcut points to (public internet addresses only) |

### Code

| Extension | Type |
| --- | --- |
| `.cs` | C# |
| `.js`, `.ts` | JavaScript / TypeScript |
| `.py` | Python |
| `.java` | Java |
| `.cpp`, `.c`, `.h` | C / C++ |
| `.go` | Go |
| `.rs` | Rust |
| `.swift` | Swift |
| `.kt` | Kotlin |
| `.rb` | Ruby |
| `.php` | PHP |
| `.html`, `.htm`, `.css`, `.scss` | Web source |
| `.sql` | SQL |
| `.sh` | Shell |
| `.xaml` | XAML |

Code files are read as text; passages follow blank lines and sentences, and there is no syntax-aware splitting.

### Audio

| Extension | Type | Processing |
| --- | --- | --- |
| `.wav` | WAV audio | Decoded by the app, converted to 16 kHz mono PCM, transcribed with Whisper |
| `.mp3`, `.m4a`, `.flac` | Compressed audio | Decoded with Windows Media Foundation, then converted and transcribed |
| `.ogg`, `.webm` | Compressed audio | Transcribed only when Windows has a codec installed for the format |

Audio is transcribed on your machine with the Whisper base model, on the CPU. The transcript starts with a short header (file name, detected language, duration, model) and has one line per segment, prefixed with its time range, such as `[00:01:05 --> 00:01:12]`. The language is detected automatically and cannot be forced, and there are no speaker labels (diarization is not implemented). Agent-X has no audio playback.

- Transcription needs the speech-to-text model. Install it with **Download** under **Speech-to-Text Model** on the Model Manager page; nothing downloads it on its own. The model file is `ggml-base.bin` in `%LocalAppData%\AgentX\Models\Whisper`.
- Without the model, voice input in AI Chat says to install it there, and an imported audio file is marked Failed with the reason "The speech-to-text model is not installed. Install it on the Model Manager page to transcribe this audio file." After the download, those files, and audio that earlier versions imported with a placeholder transcript, are queued for transcription again.
- Audio that cannot be decoded, or a Whisper runtime that cannot load on this computer, also marks the file Failed with its reason.
- Pick audio files with Import Files, or use Import Folder, a watch folder, or the drop zone of an empty vault.
- In AI Chat, click **Voice** to dictate, or right-click it to pick an audio file; the text is added to the message box.

---

*Agent-X is open-source software under the MIT License. Report problems and ideas in the [issues](https://github.com/Git-Rocky-Stack/Agent-X/issues) of its repository.*
