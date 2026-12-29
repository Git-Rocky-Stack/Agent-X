# Agent-X

**Local-first AI document intelligence for Windows.** Agent-X turns your own documents into a knowledge base you can search and question. It is a native .NET 10 / WinUI 3 desktop app that runs on your computer. Your documents, embeddings, conversations and database stay on your device unless you choose a cloud model provider or turn on web search.

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Windows-10%2019041%2B%20(x64)-0078d4)](docs/README.md)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![UI](https://img.shields.io/badge/WinUI-3-blue)](https://learn.microsoft.com/windows/apps/winui/)
[![Build and test](https://github.com/Git-Rocky-Stack/Agent-X/actions/workflows/build-test.yml/badge.svg)](docs/CI.md)

[![The film: a question about a lease, the answer from the built-in model, and the clause it comes from](docs/media/agent-x-2.3.0-preview.webp)](https://github.com/Git-Rocky-Stack/Agent-X/raw/main/docs/media/agent-x-2.3.0.mp4)

*The app at work, 38 seconds. With sound: [download the film](https://github.com/Git-Rocky-Stack/Agent-X/raw/main/docs/media/agent-x-2.3.0.mp4) (MP4, 7 MB). The lease is a sample; the answer is the built-in model's own, with the waiting time cut.*

> **This version:** [2.5.1 "Chassis"](https://github.com/Git-Rocky-Stack/Agent-X/releases/tag/v2.5.1), with a code-signed installer. How releases are signed, and how to check a download: [`docs/RELEASE-SIGNING.md`](docs/RELEASE-SIGNING.md).
>
> **License:** MIT, see [LICENSE](LICENSE). Copyright (c) 2026 Rocky Elsalaymeh.

---

## What's New in 2.5 "Chassis"

Every change is in the [changelog](CHANGELOG.md); the [release notes](docs/v2.5.1-RELEASE-NOTES.md) say what to know before you upgrade.

- **2.5.1 repairs two small things:** a color that stayed wrong after high contrast was switched off, and an error in the log whenever Ollama was not running.
- **Windows App SDK 2.** Agent-X looks and works as before, on the version of Microsoft's app framework that gets fixes. Support for the one before ended in September 2025.

## What 2.4.0 "Preset" Brought

[![The Profiles page: one profile in use, with its model and its collections](docs/media/profiles.png)](docs/media/profiles.png)

- **Workspace Profiles work.** A profile holds a model and collections for one kind of work. Press **Use Profile** and its model answers, and Ask Your Files and Semantic Search start with its collections. The strip at the bottom of the window names the profile in use, your Settings stay as they are, and one profile can be used from the start of the app.
- **Search several collections at once,** through the profile in use.
- **.NET 10.** Support for .NET 8 ended in November 2026. .NET 10 is supported until November 2028.
- **About 460 MB smaller.** The app no longer carries the browser driver for macOS and Linux.
- **Third-party notices** for every library, font and model, installed with the app: [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt).

## What 2.3.0 "Solid State" Brought

A new look, and most of the app repaired. See its [release notes](docs/v2.3.0-RELEASE-NOTES.md).

**One piece of hardware**

- Every page, dialog and window, the browser extension and the Android companion are built from the same parts: metal plates, glass displays, rubber keys and lamps ([`DESIGN.md`](DESIGN.md)). There is a dark and a light theme, and High Contrast follows the colors you chose in Windows.
- Words only. There are no icons: every control, state and result is named in plain language, in all six languages.
- Every page works in a window as small as 960 x 600.

**Features that now work end to end**

- **PDFs from browsers and office programs are read.** Most of them used to end as Failed.
- **Imported documents become searchable on their own.** Before 2.3.0 nothing started the indexing, so new documents were never found by search or Ask Your Files.
- **Audio transcription, watch folders, scheduled backups, plugins, annotations and Past Self** were built but never connected. They are now.
- **Calendar and email connectors are set up in the app** with your own Google or Microsoft credentials, without editing a file or restarting.
- **Restore works on Windows.** It checks the backup first, keeps a safety copy, and rolls back if anything fails.
- **Research Mode** cites its web results, shows them under the answer, and keeps them with the message and in exports.

**Answers you can rely on**

- **Every answer can be checked.** Agent-X compares each citation with the passages it read, so a source names the page the answer comes from and quotes the sentence behind it, also when a small model wrote the wrong number.
- **The built-in model is faster.** It uses the fast instructions of your processor. On the test computer, indexing a short note went from 16 seconds to 1.2.
- Search finds text in every part of a document, filters apply to the whole vault, and a search that failed says so.
- An answer that streams in no longer freezes the window, Stop works at once, and half an answer is never presented as complete.
- A figure that cannot be read says so instead of showing zero, and every failure gives its reason.
- Sync packages reach every computer, no mail is skipped for good, and a scheduled backup that fails turns its lamp red.

**Safer**

- The log files no longer contain your searches, questions or document titles.
- Exports cannot run scripts or formulas from imported content, web import cannot be steered into your local network, and a crafted backup cannot write outside its folder.
- Personal information is redacted before any AI model sees retrieved text.

## Screens

| | |
|---|---|
| [![Ask Your Files: a question, the answer and its source](docs/media/ask-your-files.png)](docs/media/ask-your-files.png) | [![Knowledge Graph: documents and the tags they share](docs/media/knowledge-graph.png)](docs/media/knowledge-graph.png) |
| **Ask Your Files.** The answer, and the page and sentence it comes from. | **Knowledge Graph.** How documents, collections and tags are connected. |
| [![Knowledge Vault in the light theme](docs/media/knowledge-vault-light.png)](docs/media/knowledge-vault-light.png) | [![Semantic Search with its results](docs/media/search.png)](docs/media/search.png) |
| **Knowledge Vault,** in the light theme. | **Semantic Search,** by meaning, by word or both. |

The documents in the pictures are samples.

## Download and Install

| Installer | Size | Local model | Best for |
|---|---|---|---|
| [`AgentX-Setup-2.5.1-x64.exe` (SLIM)](https://github.com/Git-Rocky-Stack/Agent-X/releases/tag/v2.5.1) | 191 MB | Downloaded on first run | Most users |

The installer is code-signed, so Windows names its publisher. SmartScreen may still ask you to confirm while the release is new. `SHA256SUMS.txt` on the release page lists its SHA-256.

For a computer without internet access, build the OFFLINE installer, which includes the model, from source: [`docs/DEVELOPER-GUIDE.md`](docs/DEVELOPER-GUIDE.md#115-release-build). The installers of 2.1.1 lack later security fixes; do not use them.

Requirements: Windows 10 build 19041 or later, or Windows 11, on x64. No account, no subscription, no telemetry.

## What Agent-X Does

**Knowledge Vault and import**
- Import PDF, Word (.docx), Markdown, plain text and data files (.txt, .csv, .json, .xml, .yaml and more), source code (26 file types), images (text is read with Windows OCR), audio recordings (transcribed on your computer once you install the speech-to-text model on the Model Manager page), and web pages (Web Import, or .url and .webloc shortcuts). Import single files or whole folders, or let watch folders keep a folder in sync.
- Every document is split into passages, embedded and indexed in the background, auto-tagged by the active model, and checked for duplicates by content hash.
- Collections (rename, nest one level with Move into..., export, bulk delete) and annotations (select text in a document's preview to highlight it with a note; edit, filter and export them to Markdown on the Annotations page).
- **Smart Inbox:** pages clipped with the browser extension wait for your review. Generate AI Previews drafts a summary, collection and tags for each item; you accept, defer or reject it. Calendar and email items are imported automatically.

**Search and Ask Your Files (RAG)**
- **Ask Your Files** answers questions from your documents. Each source shows the document, the page and the sentence behind the answer.
- Hybrid retrieval: vector search (an HNSW index, with an exact scan for small vaults) and SQLite FTS5 keyword search (BM25), combined with Reciprocal Rank Fusion.
- HyDE for longer questions and LLM reranking, both on by default. Personal information is redacted before any model sees retrieved text.
- **Knowledge Graph:** a map of your documents, collections and tags that links documents sharing a collection or tag.

**Workspace Profiles**
- A profile keeps a model, a set of collections and your notes for one kind of work. While it is in use, its model answers in chat, Ask Your Files and everywhere else the chat model is used, and Ask Your Files and Semantic Search start with its collections. The model in Settings is never changed.

**AI chat and models**
- Streaming Markdown chat with branching, pinning, folders and history search. **Research Mode** (opt-in) adds web results from Brave, Serper or SearXNG and lists the sources under the answer. The context inspector shows what each answer was built from and the memories chat keeps about you, which you can delete.
- Export a conversation to Markdown, HTML, PDF, JSON, plain text, CSV, Word or PowerPoint, copy it as Markdown, or export all listed conversations.
- **Built-in local model:** Llama 3.2 3B Instruct (GGUF, run with LLamaSharp). GPU layers are set automatically for NVIDIA cards or by hand in Settings; offload needs the NVIDIA CUDA 12 Toolkit, otherwise the model runs on the CPU. The standard installer downloads the model on first run; the offline installer includes it.
- **Ollama** for any local model. Optional cloud providers: **OpenAI** (the chat models your API key can use, GPT-4o mini by default, including the o-series and GPT-5 reasoning models) and **Anthropic** (the models your key can use; Claude Opus 5.5, Claude Sonnet 5 and Claude Haiku 4.5 are listed when the model list cannot be fetched; Claude Sonnet 5 is the default).
- **Model Manager** downloads, removes and switches Ollama models and installs or removes the speech-to-text model. Optional multi-model routing picks a model per request with the Cost Optimized, Quality Optimized or Balanced profile. **Hardware Advisor** recommends model sizes for your memory and GPU.

**Document intelligence**
- **Document Comparison:** compare two or more documents (similarities, differences, contradictions, unique points and a summary) and export the report as Markdown.
- **Temporal Identity and Past Self:** Agent-X records what you believe, highlight and spend time reading, measures your writing voice, and shows the view you held on a topic at a time you choose. **Draft as Me** has your AI provider write a draft in that voice.
- **Weekly Digest** (the last seven days, computed locally without AI calls) and **Analytics** (usage, indexing health, 30-day trends).

**Automation and power use**
- **Workflows:** on-demand multi-step pipelines built from five step types (AI Prompt, Document Lookup, Text Transform, Conditional Branch, Output Format) in the Workflow Builder, with a run history.
- Command palette (Ctrl+K), Jump-To (Ctrl+P), a keyboard shortcut cheatsheet (F1), Quick Actions, and a Quick Chat window (Win+Shift+A).
- **Plugins:** manifest-validated, able to add file formats, with bulk enable, disable and uninstall. Plugins run inside Agent-X with your Windows user rights (they are not sandboxed), so install only plugins you trust.
- **Local REST API** on `localhost:9846`, protected by a bearer token, used by the browser extension and the Android companion.

**Data safety and sync**
- Optional SQLCipher (AES-256) database encryption, with the key protected by Windows DPAPI or by your passphrase. API keys and tokens are protected with DPAPI.
- **Backup and Restore** with optional AES-256-GCM password protection, scheduled backups, and a restore that validates the backup and rolls back on failure.
- **Sync** between your computers through encrypted package files in any shared folder (OneDrive, Google Drive, a NAS or a USB drive). No server and no account. Deletions and the documents in a collection are not synced.
- **Calendar and email connectors** for Google (Gmail, Google Calendar) and Microsoft (Outlook mail and calendar), with read-only access. Agent-X ships no shared OAuth credentials: you register your own app with Google or Microsoft and enter its client ID on the Calendar or Email page. OAuth tokens are stored encrypted. There is no CalDAV, IMAP or Exchange (EWS) support.

**Platform**
- Six UI languages: English, German, Spanish, French, Japanese and Simplified Chinese, chosen in Settings or taken from Windows. Pages, messages and the in-app user guide are translated.
- The Solid State design system ([`DESIGN.md`](DESIGN.md)): metal plates, glass displays and live status lamps, in a dark and a light theme, plus a High Contrast theme that follows Windows. No icons: every control is named in words.
- 29 pages, among them the in-app user guide, and a five-step setup at the first start. A structural test checks that every interactive control has an accessible name.
- A browser extension that clips pages into the Smart Inbox, and a read-only Android companion (.NET MAUI) that browses and searches your vault over USB (`adb reverse`) or from the Android emulator.

## Documentation

Product, architecture and developer documentation lives under [`docs/`](docs/README.md):

| Document | Description |
|---|---|
| [`docs/README.md`](docs/README.md) | Complete product documentation: features, install, build, configuration, architecture, data storage |
| [`docs/USER-GUIDE.md`](docs/USER-GUIDE.md) | User guide for every page and setting |
| [`docs/user-guide/getting-started/quick-start.md`](docs/user-guide/getting-started/quick-start.md) | Ten-minute setup walkthrough |
| [`docs/user-guide/faq.md`](docs/user-guide/faq.md) | Frequently asked questions |
| [`docs/user-guide/troubleshooting.md`](docs/user-guide/troubleshooting.md) | Solutions to common problems |
| [`docs/user-guide/glossary.md`](docs/user-guide/glossary.md) | Glossary |
| [`docs/user-guide/keyboard-shortcuts.md`](docs/user-guide/keyboard-shortcuts.md) | Keyboard shortcuts |
| [`docs/user-guide/scenarios/README.md`](docs/user-guide/scenarios/README.md) | Real-world scenarios |
| [`docs/user-guide/templates/README.md`](docs/user-guide/templates/README.md) | Built-in prompts, workflow templates and export templates |
| [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) | System architecture, startup sequence, data-layer design |
| [`docs/DEVELOPER-GUIDE.md`](docs/DEVELOPER-GUIDE.md) | Services, dependency injection, migrations, error handling, extension points |
| [`DESIGN.md`](DESIGN.md) | The Solid State design system: materials, color, type, spacing, controls, motion and wording |
| [`docs/API-REFERENCE.md`](docs/API-REFERENCE.md) | Public API reference |
| [`API_ENDPOINTS.md`](API_ENDPOINTS.md) | The local REST API, and every outbound connection the app can make |
| [`docs/PLUGIN-DEVELOPMENT-GUIDE.md`](docs/PLUGIN-DEVELOPMENT-GUIDE.md) | Plugin development |
| [`docs/RELEASE-SIGNING.md`](docs/RELEASE-SIGNING.md) | Release provenance: keyless cosign and Rekor attestation over SHA256SUMS |
| [`CHANGELOG.md`](CHANGELOG.md) | Keep a Changelog history of every release |

Indexes for AI crawlers: [`docs/llms.txt`](docs/llms.txt) and [`docs/long-llms.txt`](docs/long-llms.txt).

**Release notes:** [v2.5.1](docs/v2.5.1-RELEASE-NOTES.md), [v2.5.0 "Chassis"](docs/v2.5.0-RELEASE-NOTES.md), [v2.4.0 "Preset"](docs/v2.4.0-RELEASE-NOTES.md), [v2.3.0 "Solid State"](docs/v2.3.0-RELEASE-NOTES.md), [v2.2.0 "Command Console"](CHANGELOG.md), [v2.1.2](CHANGELOG.md), [v2.1.0 "Bedrock"](docs/v2.1.0-RELEASE-NOTES.md), [v2.1.0-preview.1](docs/v2.1.0-preview.1-RELEASE-NOTES.md), [v1.5.0](docs/v1.5.0-RELEASE-NOTES.md), [v1.4.0](docs/v1.4.0-RELEASE-NOTES.md), [v1.3.0](docs/v1.3.0-RELEASE-NOTES.md).

## Build from Source

You need Windows and the .NET 10 SDK, 10.0.405 or later.

```bash
git clone https://github.com/Git-Rocky-Stack/Agent-X.git
cd Agent-X

# The solution targets x64 explicitly. A bare `dotnet build` fails with a
# win-anycpu restore error, so always pass the platform:
dotnet build -c Release -p:Platform=x64

# Run the desktop app
dotnet run --project src/AgentX.App -c Release -p:Platform=x64

# Run the test suite with coverage, then check the coverage floors
dotnet test tests/AgentX.Tests/AgentX.Tests.csproj -c Release -p:Platform=x64 \
  --results-directory TestResults \
  --collect:"XPlat Code Coverage" --settings coverlet.runsettings
pwsh scripts/check-coverage.ps1 -CoverageFile TestResults
```

Full build instructions, installer packaging (the SLIM and OFFLINE Inno Setup profiles) and runtime identifiers are in [`docs/README.md`](docs/README.md). CI (build, tests and coverage floors, `dotnet format`, the locale audit, NuGet and npm audits, the Android build) is documented in [`docs/CI.md`](docs/CI.md).

## Contributing

Issues and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) for the full guide, [SECURITY.md](SECURITY.md) to report a vulnerability privately, and our [Code of Conduct](CODE_OF_CONDUCT.md).

Before you open a pull request:

1. `dotnet build -c Release -p:Platform=x64` builds with no warnings.
2. The full test suite passes (see [Build from Source](#build-from-source)).
3. `pwsh scripts/check-coverage.ps1 -CoverageFile TestResults` passes. Coverage floors are a ratchet: they only go up.
4. `dotnet format AgentX.sln` leaves nothing to change. CI verifies formatting.
5. New or changed strings exist in all six locales. CI's locale audit fails a locale below 98 percent coverage and reports missing and orphaned keys.

UI changes also have to pass the structural tests in `tests/AgentX.Tests/CodeQuality/`. They exist because WinUI fails silently in ways the compiler cannot see: a button with no handler swallows the click, a `[RelayCommand]` that nothing binds is dead weight that still counts as covered, and a misspelled resource key builds cleanly and throws when the page first opens. Among them:

- `NoUnwiredInteractiveControlsTests`: every interactive control invokes something.
- `NoUnreachableViewModelCommandsTests`: every command is reachable from a view or a code path.
- `NoUndefinedXamlResourceKeysTests`: every resource key used in XAML is defined.
- `InteractiveControlsHaveAccessibleNamesTests`: every control has a name for assistive technology.

## License

[MIT](LICENSE). Copyright (c) 2026 Rocky Elsalaymeh. Built by [Strategia-X](https://strategia-x.com).

The libraries, fonts and AI models Agent-X is built with keep their own licenses: see [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt). Built with Llama.
