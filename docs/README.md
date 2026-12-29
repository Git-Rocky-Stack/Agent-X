# Agent-X - Intelligence Hub

**Local-first AI document intelligence for Windows**

Agent-X is a native Windows desktop application that turns the documents on your computer into a knowledge base you can search and question in plain language. You import files, web pages and audio; Agent-X extracts their text, splits it into passages, embeds the passages and adds them to a keyword index. You can then search by meaning or by keyword, ask questions that are answered from your own documents with citations, and chat with a language model that keeps facts you told it.

The default AI model runs inside Agent-X on your computer. Text leaves the computer only through services you configure: a cloud AI provider (OpenAI or Anthropic), an Ollama server on another machine, an OpenAI embedding model, web search for Research Mode, the calendar and email connectors, Web Import, and model downloads. [Privacy: What Leaves the Computer and When](#privacy-what-leaves-the-computer-and-when) lists every case. Agent-X sends no telemetry and needs no account.

**What makes Agent-X different:**

- **Built-in local model.** Llama 3.2 3B Instruct (a Q4_K_M GGUF file of about 2 GB) runs inside the app through LLamaSharp, with no separate server. The OFFLINE installer bundles it; with the default SLIM installer the onboarding wizard downloads it from Hugging Face (`src/AgentX.Core/AI/BuiltInModelCatalog.cs`).
- **A retrieval pipeline for Ask Your Files.** Multi-query expansion, a hypothetical answer (HyDE) for long questions, hybrid semantic and keyword search merged with Reciprocal Rank Fusion, PII redaction, reranking, parent-passage expansion, compression and numbered citations (`src/AgentX.Core/Search/RagPipeline.cs`).
- **One local database.** SQLite with 37 Entity Framework Core tables, a vector table and an FTS5 keyword index; optional SQLCipher encryption; an HNSW index once the vault holds more than 10,000 embeddings.
- **29 pages on the navigation rail and six UI languages**, a Command Palette and Jump To, and a local REST API for the browser extension and the Android companion.
- **Optional NVIDIA GPU offload** of the built-in model, sized from the GPU's video memory. It needs the NVIDIA CUDA 12 Toolkit on the computer (`src/AgentX.Core/AI/Providers/LocalLlmProvider.cs`).

> **Version:** 2.5.1 "Chassis", December 29, 2026; see the [CHANGELOG](../CHANGELOG.md)
> **Scope:** 29 navigation pages (`src/AgentX.App/MainWindow.xaml`), 37 database tables (`src/AgentX.Core/Data/AgentXDbContext.cs`), 6 UI languages (`src/AgentX.App/Strings/`)
> **Publisher:** Rocky Elsalaymeh (Strategia-X)
> **Platform:** Windows 10 version 2004 (build 19041) or later, x64
> **License:** MIT, see [LICENSE](../LICENSE)

---

## Table of Contents

1. [Release Status](#release-status)
2. [Feature Overview](#feature-overview)
3. [Privacy: What Leaves the Computer and When](#privacy-what-leaves-the-computer-and-when)
4. [Prerequisites](#prerequisites)
5. [Installation](#installation)
6. [Build from Source](#build-from-source)
7. [Configuration](#configuration)
8. [Application Architecture](#application-architecture)
9. [Pages and Navigation](#pages-and-navigation)
10. [Core Service Layer](#core-service-layer)
11. [Data Storage](#data-storage)
12. [Backup, Sync and Connectors](#backup-sync-and-connectors)
13. [Companion Apps and Plugins](#companion-apps-and-plugins)
14. [Keyboard Shortcuts](#keyboard-shortcuts)
15. [Pricing](#pricing)
16. [Project Structure](#project-structure)
17. [Technology Stack](#technology-stack)
18. [Further Documentation](#further-documentation)
19. [Contributing](#contributing)
20. [License](#license)

---

## Release Status

Version 2.5.1 "Chassis" is the version in this source tree. It repairs two small things in 2.5.0, the version that moved Agent-X to Windows App SDK 2, which Microsoft supports. The [release notes](v2.5.1-RELEASE-NOTES.md) say what to know before an upgrade, and the [CHANGELOG](../CHANGELOG.md) has the details. Coming from 2.3.0, read the [release notes of 2.4.0](v2.4.0-RELEASE-NOTES.md) too: that version made Workspace Profiles take effect and moved Agent-X to .NET 10. Coming from 2.2.0 or earlier, read the [release notes of 2.3.0](v2.3.0-RELEASE-NOTES.md) first: that version rebuilt every page in the Solid State design ([DESIGN.md](../DESIGN.md)) and repaired most of what is behind the pages.

The [v2.5.1 release](https://github.com/Git-Rocky-Stack/Agent-X/releases/tag/v2.5.1) has a code-signed SLIM installer, and so have 2.5.0 and 2.4.0. Versions 2.1.2, 2.2.0 and 2.3.0 are source code and release notes only.

---

## Feature Overview

Every feature is free and available to every user. The built-in model and Ollama run on your computer; OpenAI and Anthropic are optional and use your own API keys.

### Documents and Knowledge

| Feature | What it does |
|---|---|
| **Import** | Import Files (a file picker), Import Folder (every supported file in a folder and its subfolders), drag and drop onto the Knowledge Vault while it is empty, watch folders, Web Import, and pages clipped with the browser extension. A file whose SHA-256 hash matches a document already in the vault is reported as a duplicate before it is processed. |
| **File formats** | PDF (text layer), Word `.docx`, text and data files, Markdown, source code, images (text read with Windows OCR), audio (transcribed on the computer) and web shortcuts (`.url`, `.webloc`). See [Document Processing Pipeline](#document-processing-pipeline). |
| **Indexing** | Each document is split into passages (Passage Length 512 tokens and Passage Overlap 50 by default), embedded, and added to the keyword index. The AI then proposes tags from the first 2,000 characters. |
| **Knowledge Vault** | Filters for file type and status, and under **Advanced** for Collection, tag and import date; sorting, a box that filters by file name or tag, **Select** to re-index or delete several documents, and a Document Preview with details, tags, the reason a file could not be read, **Generate Title** (an AI title), the indexed text under Document Text and the document's annotations. Deleting asks first and never deletes the file on disk. |
| **Annotations** | In the Document Preview, select text in a passage, add an optional note and click **Save Annotation**. The Annotations page lists every annotation, filters by color, edits notes and colors, and exports them with **Export as Markdown**. Annotations are not highlighted inside the passage text. |
| **Collections** | Groups of documents that nest one level deep, with **Add Documents**, **Rename**, **Move**, deletion of one or several (the documents stay in the vault) and **Export**, a ZIP with a manifest and a README listing the documents (not the files themselves). |
| **Watch folders** | Settings > Knowledge Vault > Watch Folders: Agent-X imports the supported files in each folder (with **Include subfolders**, its subfolders too) and keeps importing new and changed files while it runs. |
| **Web Import** | Web pages and YouTube transcripts from a list of URLs, every item of an RSS or Atom feed (read once, at import), or up to 100 pages from a sitemap. A page built by scripts is rendered in a headless Chromium when Playwright's browser is installed. |
| **Knowledge Graph** | Documents, Collections and tags drawn as a force-directed graph with a search for its items, filters for the three kinds, a list of the most connected items, details of the picked item and zoom. The graph shows memberships and shared tags; it does not extract entities from the text. |
| **Compare Documents** | Two or more documents compared by the AI, with an optional focus topic and a detail level: similarities, differences, contradictions, unique points and a summary, saved with **Export Report** as Markdown. |

### Search and Answers

| Feature | What it does |
|---|---|
| **Semantic Search** | Semantic (the default), Keyword (BM25) and Hybrid modes; filters for Collection (one, or those of the profile in use) and file type, and under **Advanced** for minimum relevance (30% by default), maximum results (20 by default, up to 100) and import dates; four sort orders; Search History; and Saved Searches: **Save Search** keeps the words, the mode, the filters and the sort order. Results are cached for five minutes, and the cache is cleared when documents change. |
| **Hybrid search** | Semantic and keyword search run in parallel, each asked for three times as many results (at most 500), and are merged with Reciprocal Rank Fusion (k = 60). |
| **Ask Your Files** | Answers from your indexed documents with numbered citations and a Sources panel, optionally limited to one Collection or to the collections of the profile in use. **Passages per Answer** in Settings (default 5) sets how many passages an answer keeps. |
| **Research Mode** | With **Web search in chat** on in Settings and the **Research** button on in AI Chat, the message is also sent to a web search provider (Brave, Serper or a SearXNG instance), and the results are added to the answer with their sources. |

### Conversation and AI

| Feature | What it does |
|---|---|
| **AI Chat** | Streaming chat with the active provider: pinning, folders (Work, Research, Personal, Archive or a name of your own), search over titles and message text, ten built-in system prompts, a model picker, branching with **Branch**, three suggested follow-up questions under Ask next, voice input, and **Export** as Markdown, HTML, PDF, JSON, plain text, CSV, Word or PowerPoint. |
| **Message actions** | **Copy**, **Delete**, **Good** / **Poor**, **Regenerate** (the latest answer only) and **Edit** with **Save and resend**, which removes the edited message and everything after it and sends the new text. |
| **Answer modes** | Solo (one model call), Multi (facts and objections, then a closing answer that draws on both; three calls) and Debate (facts, objections and ideas answer each other over two rounds before the closing answer; seven calls). |
| **Memories** | After each reply Agent-X asks the model, in the background, to note facts worth keeping. Up to eight stored memories whose meaning is close to a new message (similarity 0.65 or more) are added to its context, whichever conversation they came from. The Memories part of the Context panel lists them, deletes one, or deletes all after a confirmation. |
| **Context** | The **Context** button shows what an answer was built from: how messages were chosen, the conversation summary, messages from other conversations, and the stored memories. |
| **Quick Actions** | Summarize, Key Points, Translate (ten languages; long text is translated in parts), Duplicates (**Find Identical Files** and **Find Similar Documents**; nothing is deleted) and Organize (a collection and tags suggested for up to 20 documents that are in no collection). |
| **Workflows** | Multi-step pipelines built from five step types (AI prompt, Document lookup, Text transform, Condition, Output format), four templates, import and export as JSON. A workflow runs when you start it. |
| **Past Self** | Temporal Identity keeps a local record of the beliefs you state in chat, insights and your writing voice. Past Self lists the topics, shows what you thought about one when it was first recorded or at a time you choose, and what you think today when that changed; **Draft as Me** writes in your measured voice. Belief tracking recognizes English phrasing only. |
| **Quick Chat** | `Win+Shift+A` opens a small always-on-top window for a one-off question to the active provider, also while the main window is hidden. |
| **Workspace Profiles** | A profile holds a model, a set of collections and your notes for one kind of work. While it is in use, its model answers, and Ask Your Files and Semantic Search start with its collections. The model in Settings is not changed. One profile can be used from the start of Agent-X. |
| **Multi-Model Routing** | Optional (Settings > Multi-Model Routing): picks a provider and model for each reply by task type, with the Cost Optimized, Quality Optimized or Balanced profile. With a cloud API key saved, it can send prompts to that provider. |
| **Cost tracking** | Estimated spend for OpenAI and Anthropic from a built-in price list (local models count as free), shown in Settings as Total spend, Today and Tokens, all requests. The records are kept in `usage-history.json` for 90 days, at most 20,000 of them, so the figures survive a restart. |

### Interface

| Feature | What it does |
|---|---|
| **Navigation** | A navigation rail with 29 pages (28 in four groups, and Settings in the footer), a Command Palette (`Ctrl+K`), Jump To (`Ctrl+P`) for pages, documents and conversations, and a Keyboard Shortcuts dialog (`F1`). |
| **Instrument strip** | The strip along the bottom of the window: **Menu**, which shows or hides the navigation rail; the model in use and, beside it, the profile in use; the counts Queue (documents waiting to be indexed) and Vault (documents in the vault); the lamps Model, Inbox, Sync, Jobs, Backup, and Local or Network; and the version. A click on a lamp opens its page. The strip is refreshed when the AI service has started, every 30 seconds after that, and when another profile is used. |
| **Window size** | The smallest window is 960 x 600. In a window narrower than 1222 the navigation rail folds away by itself (**Menu** brings it back) and the strip leaves out the counts. |
| **Themes** | Dark (the default), Light and System Default. A Windows contrast theme switches the app to the system contrast colors. |
| **Display language** | Settings > Appearance > Language: Windows default, or English, Spanish, German, French, Japanese or Chinese (Simplified), each listed under its own name. The choice is saved at once; **Restart Agent-X**, which appears below it, shows every page in the new language. |
| **Notification area** | Closing the window hides Agent-X in the notification area; the icon's menu has Open Agent-X, Quick Chat, Settings and Exit. |

---

## Privacy: What Leaves the Computer and When

Agent-X keeps its database, settings, models and logs in `%LOCALAPPDATA%\AgentX`. Nothing is sent anywhere until you set up one of the services below, and Agent-X has no telemetry, crash reporting or update check. The log files hold the length of a search, a question or a title, not its text; names of files, folders, collections and profiles do appear in them. Speech-to-text, OCR, the built-in model, the search indexes and backups stay on the computer.

| When | What leaves the computer | Where it goes |
|---|---|---|
| The active provider is OpenAI or Anthropic Claude | The text of every AI request: chat messages with the context Agent-X adds (passages from your documents, memories, summaries), and the text the other AI features send: auto-tagging (the first 2,000 characters of each newly indexed document), AI titles, Quick Actions, Compare Documents, Workflows, Smart Inbox previews, Draft as Me, conversation summaries (opening Analytics can refresh up to four), memory extraction after each reply, and follow-up questions | The provider's API (`api.openai.com`, `api.anthropic.com`, or the API address you set) |
| The active provider is Ollama and its Ollama address is not this computer | The same request text | That Ollama server |
| The Embedding Model setting names an OpenAI model (`text-embedding-...`) | Every passage that is indexed, and every search query and question | OpenAI |
| **Automatic routing** is on and an OpenAI or Anthropic key is saved | Prompts the router assigns to a cloud model | That provider |
| Research Mode is on (**Web search in chat** in Settings and the **Research** button in AI Chat) | The chat message | Brave Search, Serper, or your SearXNG instance, which forwards it to public search engines |
| You connect an account on the Calendar or Email page | Sign-in through your own OAuth app; with **Sync on a schedule** on (or after **Sync Now**), Agent-X reads events or mail (read-only) | Google or Microsoft |
| You use Web Import or import a `.url` / `.webloc` file | Requests for the pages, feeds and sitemaps you name | Those web sites (YouTube for transcripts) |
| You download a model | The download request | Hugging Face (the built-in models and the speech-to-text model); with Ollama active, **Download** in the Model Manager asks your Ollama server to fetch from the Ollama library |
| You install and enable a plugin | Whatever the plugin does: plugins run with the same rights as Agent-X and are not sandboxed | Plugin-dependent |
| Collaborative Sync is configured | Encrypted `.axs` packages written to the sync folder you choose; if a cloud service syncs that folder, the packages travel with it | Your sync folder |

With **Screen awareness in Quick Chat** turned on in Settings (Research Mode section; off by default), Quick Chat adds text read by OCR from the window in front to its question, and that text goes to the active provider.

The Dashboard's privacy line and the Local/Network lamp report a cloud or remote AI provider, an embedding model that runs at OpenAI or on another machine, model routing with a cloud key, a configured web search provider, and calendar or email sync.

The local REST API listens on `http://localhost:9846`, the loopback name, and is deliberately not opened to the network ([MOBILE-TRANSPORT.md](MOBILE-TRANSPORT.md)); every route except the extension's health probe requires the API token. Database encryption at rest (SQLCipher) is optional and off until you turn it on in Settings; API keys and other secrets in `settings.json` are always encrypted with Windows DPAPI for your account. Nothing is stored in Windows Credential Manager.

---

## Prerequisites

### Required

| Requirement | Minimum | Notes |
|---|---|---|
| Windows | 10 version 2004 (build 19041) | The installer refuses older versions; Windows 11 works too |
| Architecture | x64 | The installers package win-x64 only |
| Disk space | The program, plus about 2 GB for the built-in model | The database grows with your documents and their embeddings |

### Optional

| Component | What it enables |
|---|---|
| NVIDIA GPU and the NVIDIA CUDA 12 Toolkit | GPU offload of the built-in model. LLamaSharp tries its CUDA 12 backend only when the Toolkit is installed (`CUDA_PATH`), because Agent-X does not ship `cudart64_12.dll` or `cublas64_12.dll`. Without the Toolkit the model runs on the CPU. |
| [Ollama](https://ollama.com) | Chat and embedding models served by Ollama, by default at `http://localhost:11434` |
| OpenAI or Anthropic API key | Cloud chat models, billed by the provider |
| Brave or Serper API key, or a SearXNG instance | Research Mode |
| Your own Google or Microsoft OAuth app | The calendar and email connectors |
| Windows codecs for OGG and WebM | Transcribing audio in those formats |
| Playwright's Chromium | Rendering script-built pages in Web Import |

### Build Prerequisites

| Requirement | Notes |
|---|---|
| .NET 10 SDK, 10.0.405 or later | Pinned in [`global.json`](../global.json) with `rollForward: latestFeature` |
| Windows | Windows 10 version 2004 or later; the app project targets `net10.0-windows10.0.22621.0` |
| Visual Studio 2026 (optional) | Version 18 or later, because this SDK needs MSBuild 18; with the .NET desktop and WinUI workloads. The CLI alone also works |
| Inno Setup 6 | Only to build the installers |
| Node 20 | Only for `browser-extension/` |
| MAUI Android workload and JDK 21 | Only for `src/AgentX.Mobile` (`dotnet workload install maui-android`) |

---

## Installation

### Installers

There are two kinds of installer:

- **SLIM**: `AgentX-Setup-2.5.1-x64.exe` (191 MiB), attached to the [v2.5.1 release](https://github.com/Git-Rocky-Stack/Agent-X/releases/tag/v2.5.1). It does not contain the model; the onboarding wizard downloads it on first run.
- **OFFLINE**: `AgentX-Setup-2.5.1-x64-offline.exe` (about 2 GiB). It contains the model, so the computer never needs a connection. It has not been published for 2.5.1; build it yourself ([Build from Source](#build-from-source)).

The published installer is code-signed, so Windows names its publisher. SmartScreen may still ask you to confirm while the release is new. The installers of 2.1.1 are not signed and lack later security fixes, among them the token that protects the local REST API; do not use them.

### Setup

1. Run the installer. By default it installs for the current user, without administrator rights, to `%LocalAppData%\Programs\Agent-X`; the installer also offers an install for all users, which needs administrator rights.
2. The installer closes a running Agent-X, creates `%LOCALAPPDATA%\AgentX\Logs` and `%LOCALAPPDATA%\AgentX\Models`, and (OFFLINE only) places the model in `Models`. A Start Menu entry is always created; a desktop icon only when you tick it.
3. On first launch the setup wizard runs, in five steps: Overview, Built-in Model (with **Download Model**), Ollama, Cloud Providers (fields for OpenAI and Anthropic keys) and Summary. **Finish Setup** saves the choices. Leaving the wizard any other way counts as skipping it; `Ctrl+P` > Onboarding opens it again.

### Uninstall

Use Settings > Apps in Windows or Uninstall Agent-X in the Start Menu. The uninstaller removes the program and the log files. Everything else in `%LOCALAPPDATA%\AgentX` is kept: the database, settings, models (including one installed by the OFFLINE installer), backups saved there, and plugins. Delete that folder to remove it all.

---

## Build from Source

### Clone and Build

```bash
git clone https://github.com/Git-Rocky-Stack/Agent-X.git
cd Agent-X
dotnet build -p:Platform=x64
```

The platform argument is required: a bare `dotnet build` fails because the solution has no AnyCPU configuration.

### Run

```bash
dotnet run --project src/AgentX.App -c Release -p:Platform=x64
```

### Test

```bash
dotnet restore tests/AgentX.Tests/AgentX.Tests.csproj
dotnet build   tests/AgentX.Tests/AgentX.Tests.csproj -c Release -p:Platform=x64 --no-restore
dotnet test    tests/AgentX.Tests/AgentX.Tests.csproj -c Release -p:Platform=x64 --no-build
```

After editing anything in `src/AgentX.App`, build again before testing: the test project compiles some App files, so `--no-build` would test stale code. Some tests drive a headless Chromium through Playwright; [CONTRIBUTING.md](../CONTRIBUTING.md) shows how to install it.

### Publish

The installers package a self-contained, unpackaged, ReadyToRun build that needs neither the .NET runtime nor the Windows App Runtime on the target computer:

```bash
dotnet publish src/AgentX.App/AgentX.App.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:WindowsPackageType=None -o publish/win-x64
```

The project also lists the `win-x86` and `win-arm64` runtime identifiers (`src/AgentX.App/AgentX.App.csproj`), but only win-x64 is packaged.

### Build the Installers

`scripts/build-installers.ps1` publishes the app and compiles the installers with Inno Setup 6 (`ISCC.exe` from the usual install folders or the PATH):

```powershell
./scripts/build-installers.ps1                    # publish, then SLIM and OFFLINE
./scripts/build-installers.ps1 -Profiles slim     # SLIM only
./scripts/build-installers.ps1 -SkipPublish       # reuse publish/win-x64 (not for a release)
```

- The OFFLINE profile needs `models\llama-3.2-3b-instruct-q4_k_m.gguf`; `scripts/download-model.ps1` fetches it.
- The output is `installer-output\AgentX-Setup-2.5.1-x64.exe` and `installer-output\AgentX-Setup-2.5.1-x64-offline.exe`, plus `SHA256SUMS.txt`.
- The script stops if the published `AgentX.Core.dll` lacks the security types of the audit fixes (a provenance check). Signing is optional: pass `-CertificateThumbprint` or `-CertificatePath` (with `-CertificatePassword`), and `-RequireSign` to fail without a certificate (it refuses `-SkipPublish`). See [RELEASE-SIGNING.md](RELEASE-SIGNING.md).

---

## Configuration

### Settings Page

Changes on the Settings page are saved with **Save Settings** (`Ctrl+S`), except where the table says otherwise. **Reset to Defaults** asks first; it clears the OpenAI, Anthropic and web search keys and keeps the API token, the theme, the language, the watch folders and the database encryption.

| Section | Setting | Default | Notes |
|---|---|---|---|
| AI Providers | Active Provider | Built-in model | Built-in model, Ollama, OpenAI or Anthropic Claude. API keys are stored encrypted with DPAPI |
| AI Providers > Built-in model | Automatic GPU layers | On | Gives an NVIDIA GPU 16, 28 or 33 layers by its video memory (none below 2 GB) |
| | GPU Layers | - | 0 to 999 with Automatic off; 0 keeps the model on the CPU. Saving reloads the built-in model. Layers reach the GPU only with the CUDA 12 Toolkit |
| AI Providers > Ollama | Ollama address | `http://localhost:11434` | **Test Connection** checks it |
| | Default Chat Model | `llama3.2` | |
| | Embedding Model | `all-minilm` | Also decides where passages are embedded ([Embeddings](#embeddings)) |
| AI Providers > OpenAI | API Key, API address, Default Model | -, `https://api.openai.com/v1/`, `gpt-4o-mini` | An OpenAI-compatible server can be set as API address |
| AI Providers > Anthropic Claude | API Key, API address, Default Model | -, `https://api.anthropic.com/v1/`, `claude-sonnet-5` | Anthropic has no embedding API |
| Appearance | Theme | Dark | Dark, Light, System Default; applies at once |
| | Language | Windows default | Saved at once; **Restart Agent-X** shows every page in the new language |
| Multi-Model Routing | Automatic routing | Off | |
| | Routing Profile | Balanced | Cost Optimized, Quality Optimized, Balanced |
| Cost Tracking | Total spend, Today, Tokens, all requests | - | Read-only; Today starts at local midnight |
| Answers | Temperature | 0.7 | 0 to 2 |
| | Max Tokens | 4096 | 256 to 32768 |
| | Context Window | 8192 | 2048 to 131072 |
| Knowledge Vault | Passage Length (tokens) | 512 | 128 to 2048. A new value applies to documents indexed after it; re-index the others |
| | Passage Overlap | 50 | 0 to 256, and less than the passage length |
| | Passages per Answer | 5 | 1 to 20; passages Ask Your Files keeps for an answer |
| | Auto-index watch folders | On | |
| | Watch Folders | None | **Add Folder** and **Include subfolders**; adding or removing a folder takes effect at once |
| Research Mode | Web search in chat | Off | Lets the **Research** button in AI Chat search the web |
| | Search Provider | Brave | Brave, Serper or SearXNG |
| | API Key or Instance URL | - | A Brave or Serper API key, or the SearXNG URL |
| | Max Search Results | 10 | 1 to 20 |
| | Cache Duration (minutes) | 60 | 5 to 1440 |
| | Screen awareness in Quick Chat | Off | Quick Chat adds the text of the window in front to its question |
| Storage | Data Location | `%LOCALAPPDATA%\AgentX` | Read-only |
| Database Encryption | Encrypted / Not encrypted | Not encrypted | Turning it on encrypts the database at once. It cannot be turned off |
| Connections | Local API | On | Takes effect when you save |
| | API Token | Generated on first start | Masked; **Show**, **Copy** and **Regenerate** (which revokes the old token at once) |

The version appears at the bottom of the page ("Agent-X v2.5.1") and in the instrument strip.

### settings.json

`%LOCALAPPDATA%\AgentX\settings.json` holds the settings as camelCase JSON. Agent-X creates it on first launch and rewrites it whenever it saves settings, so edit it only while Agent-X is closed. Secrets are stored encrypted with DPAPI for the current Windows user: `openAiApiKey`, `anthropicApiKey`, `webSearchApiKey`, `localApiToken`, the OAuth client secrets and the scheduled-backup password. A file that cannot be read is kept as `settings.json.corrupt-<time>` and defaults are used; secrets that cannot be decrypted (for example after copying the file to another account) are cleared, and the original is kept as `settings.json.undecryptable-<time>`.

| Key | Default | Set by |
|---|---|---|
| `onboardingCompleted` | `false` | The onboarding wizard (finished or skipped) |
| `theme` | `"Dark"` | Appearance > Theme |
| `languageOverride` | `null` (Windows default) | Appearance > Language |
| `activeProviderId` | `"local"` | Active Provider: `local`, `ollama`, `openai` or `anthropic` |
| `localModelFileName` | `"llama-3.2-3b-instruct-q4_k_m.gguf"` | File only: the GGUF file in `Models` |
| `localContextSize` | `8192` | File only: the built-in model's context size |
| `localGpuLayers` | `0` | `0` Automatic, a positive number of layers, or a negative number for CPU only (Automatic GPU layers and GPU Layers) |
| `ollamaEndpoint`, `defaultModel`, `embeddingModel` | `"http://localhost:11434"`, `"llama3.2"`, `"all-minilm"` | Ollama |
| `openAiApiKey`, `openAiEndpoint`, `openAiDefaultModel` | none, `"https://api.openai.com/v1/"`, `"gpt-4o-mini"` | OpenAI |
| `anthropicApiKey`, `anthropicEndpoint`, `anthropicDefaultModel` | none, `"https://api.anthropic.com/v1/"`, `"claude-sonnet-5"` | Anthropic Claude |
| `temperature`, `maxTokens`, `contextWindow` | `0.7`, `4096`, `8192` | Answers |
| `chunkSize`, `chunkOverlap`, `topKResults` | `512`, `50`, `5` | Knowledge Vault |
| `autoIndexWatchFolders` | `true` | Auto-index watch folders (the folders themselves are kept in the database) |
| `enableModelRouting`, `activeRoutingProfileId` | `false`, `"balanced"` | Multi-Model Routing |
| `enableResearchMode`, `webSearchProvider`, `webSearchApiKey`, `maxSearchResults`, `searchCacheTtlMinutes` | `false`, `0`, none, `10`, `60` | Research Mode (`webSearchProvider`: `0` Brave, `1` Serper, `2` SearXNG) |
| `enableScreenAwareness` | `false` | Screen awareness in Quick Chat: lets Quick Chat add OCR text from the window in front |
| `localApiEnabled`, `localApiToken` | `true`, generated | Connections |
| `enableHnswIndex`, `hnswM`, `hnswEfConstruction`, `hnswEfSearch`, `hnswFallbackThreshold` | `true`, `16`, `200`, `50`, `10000` | File only: the vector index |
| `oAuth` | Empty Google and Microsoft client IDs and secrets; redirect URIs `http://localhost:8400/oauth/callback` (Google) and `http://localhost:8401/oauth/callback` (Microsoft); Microsoft `tenantId` `"common"`; `tokenRefreshBufferMinutes` `5`; `authTimeoutSeconds` `300` | Credentials beside the account on the Calendar and Email pages (client IDs and secret); the rest file only |
| `calendarConnector` | `enableCalendarSync` `false`, `syncIntervalMinutes` `15`, `daysPastToSync` `90`, `daysFutureToSync` `30`, `conflictResolution` `"RemoteWins"`, `includeAttendeeDetails` `true`, `includeDescriptions` `true` | Calendar page (`conflictResolution` is saved but not used) |
| `emailConnector` | `enableEmailSync` `false`, `syncIntervalMinutes` `10`, `messagesPerSync` `50`, `daysBackToSync` `30`, `includeAttachmentMetadata` `false`, `enableAiCategorization` `true`, `includeBodyContent` `true` | Email page (`enableAiCategorization` and `includeBodyContent` are not used) |
| `backupSchedule` | `enabled` `false`, `intervalHours` `168`, `maxBackupsToKeep` `5`, `destinationPath` `""` (the data folder), `encryptionPassword` none | Backup & Restore > Scheduled Backups |
| `storagePath` | `%LOCALAPPDATA%\AgentX` | Shown as Data Location. Leave it at the default: the database, settings and logs always stay in `%LOCALAPPDATA%\AgentX`, while models, Web Import pages, exports and the vector store follow this value (see [KNOWN-ISSUES](KNOWN-ISSUES.md)) |

### appsettings.json and RagPrompts.json

Both files ship next to `AgentX.App.exe`.

- `appsettings.json` has a `Rag` section, read when Agent-X starts (a change needs a restart), that tunes retrieval, for example `DefaultSearchMode` (`Hybrid`), `RetrievalMultiplier` (`3`), `RetrievalCap` (`500`), `EnableLlmReranking` (`true`), `EnableHyde` (`true`), `HydeMinQueryLength` (`80`), `EnablePiiRedaction` (`true`) and `PiiRedactionMask` (`***`). Passage overlap, the embedding model and Research Mode are not set here: they come from `settings.json`, as does everything about the vector index.
- `RagPrompts.json` holds the prompt templates of the retrieval pipeline; changes to it apply without a restart.

### Environment Variables

The only environment variable Agent-X reads itself is `CUDA_PATH`, to find the CUDA 12 Toolkit. API keys and other settings are never read from environment variables.

### Logging

Logs are written to `%LOCALAPPDATA%\AgentX\Logs\agentx-YYYYMMDD.log`, one file per day, and the last 7 files are kept. The level is Debug. Each line looks like this:

```
2026-09-27 14:32:01.123 [INF] Generated a new local REST API token
```

A search, a question, a title or a branch name appears in a line as its length, for example `[42 characters]`. The logs help with indexing failures, provider connection problems and database errors. The Operations page shows the state of indexing, sync, workflows and connectors without opening them.

---

## Application Architecture

`AgentX.sln` holds the desktop app, its core library and the tests. The desktop app depends on the core library; the core library has no WinUI dependency.

```
AgentX.sln
  src/AgentX.App           WinUI 3 desktop app (views, view models, shell, UI services)
  src/AgentX.Core          Services, AI providers, search, data layer
  tests/AgentX.Tests       xUnit tests for Core, plus App view models and services compiled in by link
  tools/LocaleAudit        Translation key parity checker (with tests/LocaleAudit.Tests)
```

Outside the solution: `src/AgentX.Mobile` (the MAUI Android companion), `browser-extension/` (the Agent-X Web Clipper) and `plugins/sample-plugin/`.

### AgentX.App

- **Composition root.** `App.xaml.cs` builds the host with `Microsoft.Extensions.Hosting`, registers the services, loads `appsettings.json` and `RagPrompts.json`, and configures Serilog.
- **Shell.** `MainWindow` hosts the `NavigationView` rail and the page `Frame`, the Command Palette, Jump To (`MainWindow.JumpTo.cs`), keyboard shortcut routing (`ShortcutCatalog`, `ShortcutInputRouter`), the folding of the rail (`MainWindow.Rail.cs`), the instrument strip, the notification-area icon and the onboarding flow (`MainWindow.StatusTrayOnboarding.cs`), and the window backdrop (Mica Alt, then Desktop Acrylic, then a solid background, in `ChromeService`).
- **Views and view models.** Pages in `Views/`, view models in `ViewModels/` built with `CommunityToolkit.Mvvm` (`ObservableObject`, `[ObservableProperty]`, `[RelayCommand]`). Pages keep their instance in the `Frame` cache (`NavigationCacheMode="Enabled"`), except the Knowledge Graph and Onboarding, which are rebuilt on each visit. Pages create their view model with `PageViewModelFactory.Create<T>()`, which uses `ActivatorUtilities` so the root container does not hold a view model after its page is gone; code outside constructors resolves services with `App.GetService<T>()`.
- **Resources.** UI text comes from `Strings/<locale>/Resources.resw` through `x:Uid`; styles and theme dictionaries follow the Solid State design system in [DESIGN.md](../DESIGN.md).

### AgentX.Core

| Folder | Contents |
|---|---|
| `AI/` | Provider interface and providers, `AiService`, embeddings, context window management, model routing, multi-agent orchestration, hardware detection, the built-in model catalog and download |
| `Configuration/` | `RagConfiguration` (the `Rag` section of `appsettings.json`) |
| `Data/` | `AgentXDbContext`, entities, EF Core migrations and the migration runner, the encrypted connection factory, vector stores |
| `Documents/` | `DocumentService`, file processors, chunking |
| `Search/` | Semantic, keyword and hybrid search, and the stages of the retrieval pipeline |
| `Services/` | Analytics, Annotations, Api, Audio, Backup, Chat, Collections, Export, FeatureFlags, Feedback, Inbox, Indexing, Intelligence, Localization, OAuth, Plugins, Privacy, Screen, Search (web search), Security, Settings, Shortcuts, Sync, Tagging, TemporalIdentity, Web, Workflows, Workspace |
| Other | `Constants/`, `Exceptions/`, `Helpers/`, `Math/`, `Observability/`, `Validation/` |

### Startup Sequence

1. `OnLaunched` builds the host and applies the saved UI language before any window exists, so the shell loads in that language.
2. The main window is created and shown, and the notification-area icon is set up.
3. `InitializeCoreServicesAsync` finishes or undoes an encryption change a crash interrupted, then unlocks the database: with the DPAPI-wrapped key, or for an older passphrase keystore by asking for the passphrase.
4. The startup orchestrator applies pending EF Core migrations and, only if that succeeds, starts the local REST API and the built-in connectors. If migration fails, Agent-X starts no data feature and shows "Agent-X could not start" with recovery steps.
5. The FTS5 keyword index is initialized, auto-sync resumes when it was on, workflow runs left running by an earlier session are marked as interrupted, and the profile marked **Use this profile when Agent-X starts** is put into use.
6. The AI service creates the active provider, with the model of the profile in use if there is one, and checks its connection (this loads the built-in model when it is the active provider). Then the instrument strip starts its readings, and feature flags, the theme, enabled plugins, scheduled backups, the indexing pipeline and the watch folders start. Japanese and Chinese documents indexed by version 2.5.1 or earlier get their keyword entries again, once, in the background.
7. If onboarding has not been completed, the shell hides the navigation rail and opens the onboarding wizard.

One copy runs for each data folder. Starting Agent-X a second time shows the window of the copy that is running, also when it was closed to the notification area.

---

## Pages and Navigation

The rail in `MainWindow.xaml` has 29 pages: 28 in four groups and Settings in its footer. The tag is the page's navigation key. Onboarding is not on the rail; it opens from Jump To.

| Group | Page | Tag | What it shows |
|---|---|---|---|
| INTELLIGENCE | Dashboard | `Dashboard` | Documents, storage, conversations and the system; the privacy line; Next Steps; Operations Overview; recent documents and conversations; Document Types; Top Collections; Your Belief Evolution; a search box that opens Semantic Search with the query |
| | Operations | `Operations` | One view of conversation summaries, workflow runs, the Smart Inbox and recently imported documents, sync, and connectors and plugins. Next Steps offers what needs doing: **Refresh Summaries**, **Run Sync Now**, **Retry Index**, **Generate Previews**, **Enable Connector** |
| | Weekly Digest | `Digest` | **Generate Digest** builds a report of the last seven days: new documents, conversations, searches, tokens used and the storage change. Reports are kept; there is no schedule |
| | Analytics | `Analytics` | Totals, Activity over the last 30 days, Workflows, Response time, Models, Document Types, Conversation summaries, Conversation Themes and Find past messages |
| | Past Self | `PastSelf` | The recorded topics, the view held on the picked one (First recorded, A week ago, A month ago, A year ago or On a date), and Draft as Me |
| | AI Chat | `Chat` | Conversations with the active provider (see [Conversation and AI](#conversation-and-ai)) |
| | Ask Your Files | `AskFiles` | Questions answered from indexed documents, with citations and a Sources panel |
| | Quick Actions | `QuickActions` | Summarize, Key Points, Translate, Duplicates, Organize |
| | Workflows | `Workflows` | New Workflow, Import Workflow, templates, Run, Copy as JSON, Recent Runs, and saving a result to the Knowledge Vault |
| KNOWLEDGE | Knowledge Vault | `KnowledgeVault` | The document library, its filters and the Document Preview with passages and annotations |
| | Web Import | `WebImport` | URLs, RSS or Atom feeds, and sitemaps |
| | Smart Inbox | `Inbox` | Pages clipped with the browser extension, to **Accept**, **Defer** or **Reject** one at a time or with **Accept All Waiting**; **Generate AI Previews** and **Delete Accepted and Rejected**. Calendar and email items are accepted into the vault automatically; a plugin connector can add items for review or as already accepted |
| | Collections | `Collections` | Create, rename, move, delete and export Collections; add and remove documents |
| | Semantic Search | `Search` | Semantic, Keyword and Hybrid search with filters, Saved Searches and Search History |
| | Knowledge Graph | `KnowledgeGraph` | The force-directed graph of documents, Collections and tags |
| | Compare Documents | `Comparison` | AI comparison of two or more documents |
| | Annotations | `Annotations` | Every annotation, with search, color filter, editing and Export as Markdown |
| SYSTEM | Model Manager | `ModelManager` | The active provider's installed models (**Set Active**, **Copy** the name, **Delete** after a confirmation); **Download** by name (an Ollama library model, or with the built-in provider one of its two catalog files); and the **Speech-to-Text Model** section (Download, Cancel download, Remove) |
| | Hardware Advisor | `HardwareAdvisor` | Graphics card, processor, memory and neural processor, how large a model may be, and Ollama models that fit, to download |
| | Backup & Restore | `BackupRestore` | Create Backup, Scheduled Backups and Restore from Backup, with the backups made so far |
| | Profiles | `WorkspaceProfiles` | **Create Profile**, **Use Profile**, **Stop Using**, **Duplicate** and **Delete Profile**. A profile holds a model (picked from the installed ones, or **Model from Settings**), collections, a description and notes for yourself. **Use this profile when Agent-X starts** marks the one a start begins with. All profiles share one vault, one set of conversations and one set of settings |
| | Plugins | `PluginManager` | Install, enable, disable and uninstall plugins |
| | Collaborative Sync | `SyncSettings` | Sync Folder, Encryption Key, Sync Interval, Sync Scope, Sync automatically, Sync Now and Sync History |
| | Calendar | `CalendarSettings` | Google Calendar and Outlook Calendar accounts with their credentials, and sync settings |
| | Email | `EmailSettings` | Gmail and Outlook accounts with their credentials, sync settings and Folders to sync |
| SUPPORT | User Guide | `UserGuide` | The in-app guide, in all six languages |
| | Privacy Policy | `PrivacyPolicy` | The privacy policy |
| | Terms of Service | `TermsOfService` | The terms of service, with **Open Third-Party Notices** |
| (footer) | Settings | `Settings` | See [Settings Page](#settings-page) |
| (not on the rail) | Onboarding | `Onboarding` | The first-run wizard; `Ctrl+P` > Onboarding opens it again |

---

## Core Service Layer

### AI Providers

Each backend implements `IAiProvider` (`src/AgentX.Core/AI/IAiProvider.cs`):

```csharp
public interface IAiProvider : IDisposable
{
    string ProviderId { get; }
    string DisplayName { get; }
    bool IsAvailable { get; }

    Task<bool> CheckConnectionAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AiModel>> ListModelsAsync(CancellationToken ct = default);
    Task PullModelAsync(string modelName, IProgress<ModelDownloadProgress>? progress = null, CancellationToken ct = default);
    Task DeleteModelAsync(string modelName, CancellationToken ct = default);
    IAsyncEnumerable<string> StreamChatAsync(IReadOnlyList<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default);
    Task<string> ChatAsync(IReadOnlyList<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default);
    Task<float[]> GenerateEmbeddingAsync(string text, string modelName, CancellationToken ct = default);
    Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(IReadOnlyList<string> texts, string modelName, CancellationToken ct = default);
}
```

| Id | Class | Transport and behavior |
|---|---|---|
| `local` | `LocalLlmProvider` | LLamaSharp 0.19.0 inside the app, loading a GGUF file from `Models` with an 8,192-token context. Two catalog models: Llama 3.2 3B Instruct Q4_K_M (the default) and Llama 3.2 1B Instruct Q4_K_M, both from Hugging Face. A download is used only when it has the SHA-256 the catalog lists. Picking a model with Set Active in Model Manager lasts for the session only |
| `ollama` | `OllamaProvider` | OllamaSharp 4.0.6 over HTTP to the Ollama address. The connection check gives up after 3 seconds, so a missing Ollama server is reported quickly |
| `openai` | `OpenAiProvider` | `HttpClient` to the Chat Completions API, streamed with server-sent events. Reasoning models (o1, o3, o4 and gpt-5 families) get `max_completion_tokens` and no sampling parameters |
| `anthropic` | `AnthropicProvider` | `HttpClient` to the Messages API, streamed with server-sent events. The model list comes from the Models API, with a fallback list (Claude Opus 5.5, Claude Sonnet 5, Claude Haiku 4.5). Temperature is sent only to older model families, clamped to 0 to 1. No embeddings |

Cloud usage is recorded by the cost tracker (`src/AgentX.Core/AI/Models/CostTracker.cs`).

While a workspace profile is in use, `ActiveProfileService` (`src/AgentX.Core/Services/Workspace/`) has `AiService` answer with the model of the profile. Settings are not written, and when the active provider does not have that model, the one from Settings answers.

### Embeddings

`EmbeddingTargetResolver` picks the embedding provider from the Embedding Model setting, independently of the chat provider:

1. A `text-embedding-...` name embeds with OpenAI, the only way document text is embedded in the cloud.
2. A `.gguf` file name embeds with the built-in provider.
3. Any other name except the default is an Ollama model.
4. The default, `all-minilm`, uses the built-in model when its file is installed, and Ollama's `all-minilm` otherwise.

Sizes differ by model: `all-minilm` gives 384 dimensions, `nomic-embed-text` 768, `text-embedding-3-small` 1,536 and the built-in 3B model 3,072. Passages embedded with another model are left out of semantic search, so re-index the vault after changing the embedding model (Knowledge Vault: **Select**, **Select All**, **Re-index**).

### Hybrid Search and RRF Fusion

`HybridSearchOrchestrator` runs a `SearchQuery` in one of three modes:

- **Semantic:** `SemanticSearchService` embeds the query and asks `IVectorStore` for the nearest passages (cosine similarity).
- **Keyword:** `KeywordSearchService` queries the `fts_chunks` FTS5 table with BM25 ranking. Stop words are dropped, the remaining terms are combined with OR, and scores are relative to the best match.
- **Hybrid:** both run in parallel with `TopK` multiplied by `RetrievalMultiplier` (3, at most `RetrievalCap`, 500). Each side first drops results below the minimum score on its own scale, then the lists are merged with Reciprocal Rank Fusion:

```
RRF_score = sum(1 / (k + rank_i))   k = 60, over each list the passage appears in
```

The fused score is divided by the highest possible score, 2 / (k + 1), to fall between 0 and 1. If one backend fails, the results of the other are returned.

### Vector Store

Embeddings are stored as float BLOBs with a precomputed magnitude in the `vec_embeddings` table of the main database. `VectorStoreFactory` picks the store from `settings.json`:

- `enableHnswIndex` `true` (the default): `HnswVectorStore` builds an in-memory HNSW index (HnswLite; `hnswM` 16, `hnswEfConstruction` 200) and uses it once there are more than `hnswFallbackThreshold` (10,000) embeddings. Below that, and for a query embedding of another size, it scans all embeddings. The index is saved as `hnsw-index.bin`, `hnsw-index.json` and `hnsw-stale-ids.json` in the data folder while the database is not encrypted; with encryption on it is kept in memory only and rebuilt at each start.
- `enableHnswIndex` `false`: `SqliteVecStore` always scans.

The database uses WAL journal mode, so searches can run while documents are indexed.

### Document Processing Pipeline

1. `DocumentService.ImportFileAsync` computes the file's SHA-256 hash. A match with a document in the vault stops the import as a duplicate, unless you chose **Import All** in the duplicate warning.
2. The processor for the file's extension extracts the text and metadata. A file that cannot be read (encrypted, damaged, no text) is still saved, as Failed, with the reason.
3. The document is saved as pending. It keeps the path to the original file, which is not copied; pages from Web Import, the browser extension and the connectors are saved under the data folder.
4. `IndexingService` receives the `DocumentPendingIndexing` event and queues the document. It indexes one document at a time, records each run in `indexing_jobs`, and at startup queues the documents still pending from an earlier session.
5. Indexing splits the text with `IChunkingService` (Passage Length, Passage Overlap), saves the passages, embeds them in batches through `IEmbeddingService`, writes the vectors through `IVectorStore`, and adds the passages to `fts_chunks`.
6. `IAutoTagService` asks the AI for tags from the first 2,000 characters (the `ai.auto_tagging` feature flag, on by default). A failure here does not affect the index.

| Extensions | Processor | Notes |
|---|---|---|
| `.pdf` | `PdfProcessor` | PdfPig; reads the text layer (no OCR for scanned PDFs) |
| `.docx` | `DocxProcessor` | DocumentFormat.OpenXml |
| `.txt`, `.csv`, `.log`, `.json`, `.xml`, `.yaml`, `.yml`, `.toml`, `.ini`, `.cfg` | `TextProcessor` | |
| `.md`, `.markdown`, `.mdx` | `MarkdownProcessor` | Markdig |
| `.cs`, `.js`, `.ts`, `.py`, `.java`, `.cpp`, `.c`, `.h`, `.go`, `.rs`, `.swift`, `.kt`, `.rb`, `.php`, `.html`, `.htm`, `.css`, `.scss`, `.sql`, `.sh`, `.xaml` | `CodeFileProcessor` | Records the programming language |
| `.png`, `.jpg`, `.jpeg`, `.bmp`, `.tiff` | `ImageProcessor` | Windows OCR; images over 4096 pixels on a side are scaled down first |
| `.mp3`, `.wav`, `.m4a`, `.flac`, `.ogg`, `.webm` | `AudioProcessor` | Whisper base (`ggml-base.bin`, about 142 MB) on the CPU, once it is downloaded in Model Manager; language detected automatically, no speaker labels. Without the model the file is saved as Failed and transcribed after the download |
| `.url`, `.webloc` | `WebProcessor` | Fetches the linked page; addresses on this computer or the local network are refused |

Plugins can add formats that no built-in processor handles. The Import Files picker, drag and drop and Import Folder all take every supported format, including those of active plugins (the picker asks for the list each time it opens).

### Retrieval Pipeline (Ask Your Files)

`RagPipeline.AskAsync` runs these stages; a stage that fails is skipped and the answer continues with what it has:

1. **Multi-query:** the model writes three variations of the question.
2. **HyDE:** for a question of 80 characters or more, the model writes a hypothetical answer that is searched as well.
3. **Hybrid search** for every query, in the chosen collections or the whole vault, and the results are merged.
4. **PII redaction:** email addresses, phone numbers, social security numbers, credit card numbers, API keys and IP addresses in the passages are masked before any text is sent to the model (again after parent retrieval).
5. **Reranking:** a heuristic pass (duplicates, diversity, query terms), then a model pass when more than two passages remain.
6. **Parent retrieval** widens passages with their neighbors, and **compression** trims them to what answers the question when they do not fit the context window.
7. The model writes the answer from the numbered passages. Each citation is checked against the passages, moved when another passage contains the words and figures of its sentence, and then resolved to the document and page.

The number of passages kept is Passages per Answer (Settings, default 5). The prompts are in `RagPrompts.json`.

### Conversation Memory

The desktop app uses `SemanticMemoryService`. After each completed reply it extracts memories with a background model call, in categories such as `user_preference`, `project_context` and `technical_preference`, each with a confidence. For every new message it retrieves up to 8 memories whose embedding similarity to the message is 0.65 or more and adds them to the context. `ConversationMemoryService` reads and deletes the stored memories for the Context panel, asks the model for the three suggested follow-up questions after a reply, and extracts memories itself only when no semantic memory service is registered. Long conversations also get durable summaries (`ConversationSummaryService`), which are part of the context and appear in the Context panel and on the Analytics page.

### Knowledge Graph Construction

`KnowledgeGraphService.BuildGraphAsync`:

1. Loads the documents with their Collections and tags, all Collections and all tags.
2. Creates nodes: a document node grows with its passage count (14 + 2 per passage, at most 40), Collection nodes are 32 and tag nodes 16.
3. Creates edges from documents to their Collections and tags, and between documents that share a Collection or tag of at most 50 documents, weighted by how many they share.
4. Places the nodes at random positions from a fixed seed (42), so the layout is the same each time.
5. Runs 100 iterations of a force-directed layout: repulsion between all nodes (strength 5000), attraction along edges (strength 0.01, ideal length 100), gravity toward the center (0.01) and damping (0.85).

The page draws the result on a `Canvas`, scaled to the window, and zooms in from the whole graph up to 4 times; zoomed in, it scrolls.

### Local REST API

`ApiHostService` listens on `http://localhost:9846/` while **Local API** is on. Every route except `GET /api/extension/health` needs the header `Authorization: Bearer <API Token>`.

| Method and path | Purpose |
|---|---|
| `GET /api/health` | Status of the app |
| `GET /api/documents`, `GET /api/documents/{id}` | Documents |
| `GET /api/conversations`, `GET /api/conversations/{id}` | Conversations |
| `GET /api/collections` | Collections |
| `POST /api/search` | Search the vault |
| `POST /api/inbox/clip` | Add a clipped page to the Smart Inbox |
| `GET /api/auth/check` | Check a token |
| `GET /api/extension/health` | Health probe for the browser extension (no token) |

[API-REFERENCE.md](API-REFERENCE.md) documents the requests and responses.

---

## Data Storage

All data lives under `%LOCALAPPDATA%\AgentX\`:

```
%LOCALAPPDATA%\AgentX\
    agentx.db (-wal, -shm)          SQLite database; SQLCipher-encrypted when encryption is on
    settings.json                   Settings, with secrets encrypted by DPAPI
    encryption.info.json            The DPAPI-wrapped database key (only once encryption is on)
    usage-history.json              Cost tracking records
    hnsw-index.bin, hnsw-index.json, hnsw-stale-ids.json
                                    Saved vector index (only while the database is not encrypted)
    agentx-backup-<date>.agentxbak  Backups saved to the default folder
    Logs\                           agentx-YYYYMMDD.log, the last 7 days
    Models\                         Built-in model GGUF files
    Models\Whisper\                 Speech-to-text model (ggml-base.bin)
    Plugins\<plugin id>\            Installed plugins and their data
    WebImports\                     Pages saved by Web Import
    Clips\                          Pages clipped with the browser extension
    Inbox\External, Inbox\Accepted  Connector items, and the files of accepted items
    Exports\                        Exported conversations, collections and reports
    Temp\                           Audio conversion files, and workflow results saved to the vault
```

### Database Schema

`AgentXDbContext` maps 37 entity types, one table each; `vec_embeddings`, the `fts_chunks` FTS5 table and `__EFMigrationsHistory` are managed outside the model. [DATABASE_SCHEMA.md](../DATABASE_SCHEMA.md) has the columns.

| Area | Tables |
|---|---|
| Documents and organization | `documents`, `document_chunks`, `collections`, `document_collections`, `tags`, `document_tags`, `annotations`, `watch_folders`, `indexing_jobs` |
| Conversations | `conversations`, `messages`, `conversation_tags`, `conversation_summary_snapshots`, `conversation_summary_states`, `conversation_theme_clusters`, `conversation_theme_daily_metrics`, `conversation_theme_memberships`, `memories`, `system_prompts`, `feedback` |
| Search and reports | `search_history`, `digest_reports` |
| Automation and integration | `workflows`, `workflow_steps`, `workflow_runs`, `inbox_items`, `sync_logs`, `plugins`, `oauth_credentials`, `backups`, `workspace_profiles`, `user_settings` |
| Temporal Identity | `temporal_beliefs`, `belief_conflicts`, `insight_moments`, `engagement_metrics`, `voice_profiles` |

EF Core migrations are applied at startup by the migration runner, which adopts databases created before migrations existed.

### Encryption at Rest

Settings > Database Encryption turns on SQLCipher (AES-256) encryption of `agentx.db`. The database is converted with `sqlcipher_export` and checked before the switch; a failed attempt leaves it unencrypted. The key is a random 256-bit key, wrapped with DPAPI for your Windows account and kept outside the database in `encryption.info.json`, so Windows unlocks it at startup without a prompt. Keystores created by older versions with a passphrase (PBKDF2-HMAC-SHA256, 600,000 iterations) still work and ask for the passphrase at startup.

- Encryption cannot be turned off again.
- Without `encryption.info.json` the database cannot be opened; keep it with any copy of `agentx.db`.
- A backup of an encrypted database can be restored only by the same installation under the same Windows account.
- The app opens its database connections through `IEncryptedConnectionFactory`, which applies the key before any query.

---

## Backup, Sync and Connectors

### Backup & Restore

- **Create Backup** writes `agentx-backup-<date>.agentxbak`, a ZIP archive with the database (`database/agentx.db`), a `manifest.json` and, with **Include pages saved by Web Import**, the pages saved by Web Import. **Destination Folder** defaults to `%LOCALAPPDATA%\AgentX`; **Encrypt backup (AES-256)** protects the file with a password (AES-256-GCM, PBKDF2 with 600,000 iterations); **Notes (optional)** are stored with it. Settings, API keys, models and plugins are not included.
- **Restore from Backup** checks the file, stages the restore and rolls back if it fails. Restart Agent-X afterwards with the key that appears.
- **Scheduled Backups** (**Back up automatically**, **Interval (hours)** 1 to 720, default 168; **Scheduled backups to keep**, default 5, 0 keeps all; **Destination Folder**; **Encrypt scheduled backups (AES-256)**; **Save Schedule**) run while Agent-X is running. Manual backups are never deleted by the schedule. A scheduled backup that fails turns the Backup lamp red and is tried again within the hour.

### Collaborative Sync

The Collaborative Sync page exchanges encrypted `.axs` packages (AES-256-GCM, key derived with PBKDF2-SHA256, 100,000 iterations) through a shared **Sync Folder**, with the same **Encryption Key** on every installation. **Sync automatically** repeats every **Sync Interval** (30 minutes by default); **Sync Scope** takes everything or only the **Collections to Sync**, their documents and the annotations on those.

Every installation reads every package once and remembers which it has read; packages are not renamed. When the same record changed in two places, the later change wins. Changing the folder, the key or the scope writes everything again. Every installation needs version 2.3.0 or later: 2.2 renamed the packages it read, which hid them from the others.

A package carries document records, Collections, tags, conversations, annotations and system prompts. It does not carry document files, passages or embeddings, chat messages, settings, deletions, or which Collections a document is in. A document arrives pending when its file exists at the same path on the receiving computer. The sync configuration, including the key, is stored in the database (`user_settings`).

### Calendar and Email Connectors

The Calendar page connects Google Calendar or Outlook Calendar, and the Email page connects Gmail or Outlook mail. Both read only.

1. Agent-X ships no OAuth client credentials. On either page, open **Credentials** beside the account and enter your own: for Google a **Client ID** and **Client secret** of an OAuth client of type Desktop app; for Microsoft the **Application (client) ID** of an app registration (the **Redirect URI** is shown to copy into it). **Save Credentials** applies them at once. Disconnect an account before changing its client ID.
2. **Connect** opens the provider's sign-in in the browser; the consent must be completed within 300 seconds, and **Cancel** stops waiting for it. The two pages share one sign-in per provider. Tokens are stored encrypted with DPAPI in `oauth_credentials`. An account whose token cannot be refreshed shows "Reconnect required".
3. Sync settings: on both pages **Sync on a schedule** and **Interval (minutes)** (15 for the calendar, 10 for email); on the Calendar page **Days back** (90), **Days ahead** (30), **Include attendee details** and **Include event descriptions**; on the Email page **Messages per sync, at most** (50), **Days back** (30), **Include attachment names in search index** and **Folders to sync** (the inbox by default; with no folder selected nothing is synced). **Save Settings** and **Sync Now** are on both pages.
4. The first calendar sync of a day, and the first after **Days back** or **Days ahead** changed, reads the whole range; the others read only what changed.

Synced events and messages are accepted into the vault automatically as documents. Only Google and Microsoft are supported; there is no IMAP, CalDAV or Exchange Web Services.

---

## Companion Apps and Plugins

### Browser Extension

`browser-extension/` holds the Agent-X Web Clipper, a Manifest V3 extension written in TypeScript. Paste the API Token from Settings > Connections into its popup and choose **Pair**; it then sends pages to `POST /api/inbox/clip`, and they wait in the Smart Inbox. **All Tabs** asks the browser for access to all sites, reads the tabs of the window and gives the access back. The popup reads "Connected" when paired, "Not paired" without an accepted token and "Not running" when Agent-X or its local API is off.

### Android Companion

`src/AgentX.Mobile` is a .NET MAUI app for Android with Documents, Search, Chats and Settings pages. It only reads. Paste the API Token from Settings > Connections into its Settings page and tap **Connect**. Because the local API answers on the PC's loopback address only, the phone reaches it through the Android emulator (`http://10.0.2.2:9846`) or over USB with `adb reverse tcp:9846 tcp:9846`; there is no connection over the local network. See [MOBILE-TRANSPORT.md](MOBILE-TRANSPORT.md).

### Plugins

A plugin is a `.agentx-plugin` package (a ZIP archive with `manifest.json` at its root), installed on the Plugins page into `%LOCALAPPDATA%\AgentX\Plugins\<plugin id>`. A new plugin is disabled until you enable it. Plugins load into a collectible `AssemblyLoadContext`, and initializing or activating one may take at most 30 seconds. They are not sandboxed: a plugin runs with the same rights as Agent-X. The host uses two plugin types today, document processors (formats no built-in processor reads) and data connectors (items for the Smart Inbox); the other declared types (AI provider, quick action, workflow step, theme, custom) load but nothing calls them. Uninstalling asks first and deletes the plugin's folder with its data. See [PLUGIN-DEVELOPMENT-GUIDE.md](PLUGIN-DEVELOPMENT-GUIDE.md) and `plugins/sample-plugin/`.

---

## Keyboard Shortcuts

Global shortcuts are defined in `ShortcutCatalog` (`src/AgentX.App/Services/ShortcutCatalog.cs`) and routed by `ShortcutInputRouter` from the root grid's `PreviewKeyDown`; pages add their own while they are open. The Command Palette and the Keyboard Shortcuts dialog read the same registry. [keyboard-shortcuts.md](user-guide/keyboard-shortcuts.md) has the full list.

| Shortcut | Action |
|---|---|
| `Ctrl+K`, `Ctrl+Shift+P` | Command Palette |
| `Ctrl+P` | Jump To (pages, documents, conversations) |
| `F1`, `Ctrl+Shift+/` | Keyboard Shortcuts |
| `Ctrl+N` | New Conversation |
| `Ctrl+,` | Settings |
| `Ctrl+D`, `Ctrl+I`, `Ctrl+F` or `Ctrl+Shift+F`, `Ctrl+G` | Dashboard, Knowledge Vault, Semantic Search, Knowledge Graph |
| `Ctrl+Shift+W`, `Ctrl+Shift+E`, `Ctrl+Shift+A`, `Ctrl+Shift+O` | Workflows, Web Import, Analytics, Operations |
| `Ctrl+1` to `Ctrl+9` | Dashboard, AI Chat, Ask Your Files, Semantic Search, Knowledge Vault, Collections, Workflows, Model Manager, Settings |
| `Win+Shift+A` | Quick Chat, system-wide |
| `Ctrl+Shift+N`, `Ctrl+B` (AI Chat) | New conversation, show or hide the conversation pane |
| `F5` (Knowledge Vault) | Refresh the document list |
| `Ctrl+S` (Settings) | Save settings |

---

## Pricing

Agent-X is free and open-source under the MIT License ([LICENSE](../LICENSE)). There are no paid tiers, subscriptions, activation, document limits or feature gates. Cloud providers (OpenAI, Anthropic) and web search services bill you directly under your own accounts.

---

## Project Structure

```
Agent-X/
    AgentX.sln                  Desktop app, core library, tests, LocaleAudit
    Directory.Build.props       Version, C# 14, shared build settings
    global.json                 .NET SDK 10.0.405, rollForward latestFeature
    THIRD-PARTY-NOTICES.txt     Licenses of the libraries, fonts and AI models; ships with the app
    src/
        AgentX.App/             WinUI 3 desktop app
            Program.cs          Entry point: one copy for each data folder
            App.xaml.cs         Host, service registration, startup, logging
            MainWindow.*        Shell: navigation, Command Palette, Jump To, instrument strip,
                                tray, onboarding
            Assets/             Icon and the images of the hardware look
            Controls/           Plates, displays, lamps, readouts, chat messages, notifications,
                                connector accounts
            Converters/, Helpers/, Models/, Selectors/
            Services/           Shortcuts, localization, theme, tray, instrument strip, Operations
            Strings/<locale>/   Resources.resw for en-US, de, es, fr, ja, zh-CN
            Styles/, Themes/    Resource dictionaries (Solid State design system)
            ViewModels/         Page and dialog view models
            Views/              Pages, dialogs, Quick Chat window
            appsettings.json    Rag section
            RagPrompts.json     Retrieval prompts
        AgentX.Core/            Services, AI, search, data (no WinUI)
            AI/, Configuration/, Constants/, Data/, Documents/, Exceptions/,
            Helpers/, Math/, Observability/, Search/, Services/, Validation/
        AgentX.Mobile/          MAUI Android companion (not in AgentX.sln)
    tests/
        AgentX.Tests/           xUnit tests
        LocaleAudit.Tests/      Tests for the locale audit tool
    tools/LocaleAudit/          Translation key parity checker (CI gate)
    browser-extension/          Agent-X Web Clipper (Manifest V3, TypeScript)
    plugins/sample-plugin/      Sample document processor plugin
    installer/AgentX-Setup.iss  Inno Setup 6 script (SLIM and OFFLINE profiles)
    scripts/                    build-installers.ps1, publish-offline-installer.ps1,
                                download-model.ps1, check-coverage.ps1, uia-nav-smoke.ps1
                                and localization helpers
    models/                     The GGUF file the OFFLINE installer bundles (empty in git)
    docs/                       Documentation
```

---

## Technology Stack

| Category | Package | Version |
|---|---|---|
| UI framework | Microsoft.WindowsAppSDK (WinUI 3, self-contained) | 2.7.2 |
| MVVM | CommunityToolkit.Mvvm | 8.2.2 |
| WinUI controls and animations | CommunityToolkit.WinUI.Controls.Primitives, CommunityToolkit.WinUI.Animations | 8.1.240916 |
| Hosting and DI | Microsoft.Extensions.Hosting | 10.0.16 |
| ORM | Microsoft.EntityFrameworkCore.Sqlite.Core | 10.0.16 |
| SQLite driver | Microsoft.Data.Sqlite.Core | 10.0.16 |
| SQLite with encryption | SQLitePCLRaw.bundle_e_sqlcipher | 2.1.11 |
| Vector index | HnswLite | 1.0.6 |
| AI abstractions | Microsoft.Extensions.AI.Abstractions | 9.0.0-preview.9.24525.1 |
| Built-in model runtime | LLamaSharp, LLamaSharp.Backend.Cpu, LLamaSharp.Backend.Cuda12.Windows | 0.19.0 |
| Ollama client | OllamaSharp | 4.0.6 |
| Speech-to-text | Whisper.Net, Whisper.Net.Runtime | 1.5.0 |
| Audio | NAudio | 2.2.1 |
| PDF reading | PdfPig | 0.1.16 |
| PDF export | QuestPDF | 2024.12.2 |
| Word and PowerPoint | DocumentFormat.OpenXml | 3.2.0 |
| Markdown | Markdig | 0.37.0 |
| HTML parsing | HtmlAgilityPack | 1.11.67 |
| Headless browser | Microsoft.Playwright | 1.59.0 |
| Logging | Serilog, Serilog.Sinks.File | 4.4.2, 6.0.0 |
| System information | System.Management | 10.0.16 |
| Notification-area icon | H.NotifyIcon.WinUI | 2.1.3 |
| Tests | xunit, Moq, FluentAssertions | 2.9.2, 4.20.72, 6.12.2 |
| Installer | Inno Setup | 6 |
| Language | C# 14 | .NET 10 |
| Target framework | net10.0-windows10.0.22621.0 (minimum 10.0.19041) | |

---

## Further Documentation

| Document | Contents |
|---|---|
| [USER-GUIDE.md](USER-GUIDE.md) | The user guide |
| [Quick start](user-guide/getting-started/quick-start.md) | First steps |
| [FAQ](user-guide/faq.md), [Troubleshooting](user-guide/troubleshooting.md), [Glossary](user-guide/glossary.md), [Keyboard shortcuts](user-guide/keyboard-shortcuts.md) | Answers, fixes, terms and keys |
| [KNOWN-ISSUES.md](KNOWN-ISSUES.md) | Current limitations |
| [ARCHITECTURE.md](ARCHITECTURE.md), [DEVELOPER-GUIDE.md](DEVELOPER-GUIDE.md), [SERVICE-REFERENCE.md](SERVICE-REFERENCE.md) | Architecture, development and services |
| [API-REFERENCE.md](API-REFERENCE.md), [MOBILE-TRANSPORT.md](MOBILE-TRANSPORT.md) | Local REST API and the Android connection |
| [PLUGIN-DEVELOPMENT-GUIDE.md](PLUGIN-DEVELOPMENT-GUIDE.md) | Writing plugins |
| [CI.md](CI.md), [RELEASE-SIGNING.md](RELEASE-SIGNING.md) | CI workflows and signing releases |
| [DESIGN.md](../DESIGN.md) | The Solid State design system |
| [CHANGELOG](../CHANGELOG.md), release notes of [2.5.1](v2.5.1-RELEASE-NOTES.md), [2.5.0](v2.5.0-RELEASE-NOTES.md), [2.4.0](v2.4.0-RELEASE-NOTES.md) and [2.3.0](v2.3.0-RELEASE-NOTES.md) | What changed, and what to know before an upgrade |

---

## Contributing

[CONTRIBUTING.md](../CONTRIBUTING.md) covers building, the tests, what CI checks (build and tests, formatting, locale parity, dependency audit, the extension and the Android build) and the code conventions. Report security problems as described in [SECURITY.md](../SECURITY.md), and see [CODE_OF_CONDUCT.md](../CODE_OF_CONDUCT.md). Bugs and feature requests go to [GitHub Issues](https://github.com/Git-Rocky-Stack/Agent-X/issues).

---

## License

Copyright (c) 2026 Rocky Elsalaymeh.

Agent-X is released under the MIT License; see [LICENSE](../LICENSE) at the repository root. You may use, copy, modify, merge, publish, distribute, sublicense and sell copies of the software, provided the copyright notice and the permission notice are included.

The libraries, fonts and AI models Agent-X is built with keep their own licenses. [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt) lists them and is installed with the app.
