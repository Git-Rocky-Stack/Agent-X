# Agent-X

**Local-first AI document intelligence for Windows.** Import your documents, search them by meaning or by word, and ask questions that are answered from them. Every source names the document, the page and the sentence behind the answer. The AI model runs on your own computer.

Free and open source. No account, no subscription, no telemetry.

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Windows-10%2019041%2B%20(x64)-0078d4)](docs/README.md)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![UI](https://img.shields.io/badge/WinUI-3-blue)](https://learn.microsoft.com/windows/apps/winui/)
[![Build and test](https://github.com/Git-Rocky-Stack/Agent-X/actions/workflows/build-test.yml/badge.svg)](docs/CI.md)

**[Download Agent-X 2.5.1](https://github.com/Git-Rocky-Stack/Agent-X/releases/tag/v2.5.1)** for Windows 10 and 11. See also: [Quick start](docs/user-guide/getting-started/quick-start.md), [User guide](docs/USER-GUIDE.md), [Changelog](CHANGELOG.md).

[![The film: a question about a lease, the answer from the built-in model, and the clause it comes from](docs/media/agent-x-2.3.0-preview.webp)](https://github.com/Git-Rocky-Stack/Agent-X/raw/main/docs/media/agent-x-2.3.0.mp4)

*The app at work, 38 seconds. [Download the film with sound](https://github.com/Git-Rocky-Stack/Agent-X/raw/main/docs/media/agent-x-2.3.0.mp4) (MP4, 7 MB). The lease is a sample; the answer is the built-in model's own, with the waiting time cut.*

## What It Does

- **Ask Your Files.** Answers from your documents, with sources. Each citation is checked against the passages the model read.
- **Semantic Search.** By meaning, by word, or both at once, with filters, saved searches and history.
- **Knowledge Vault.** Reads PDF, Word, Markdown, text and data files, source code, images (Windows OCR), audio (transcribed on your computer) and web pages. Import files or whole folders, or let watch folders pick up new and changed files. Documents are indexed and tagged in the background.
- **Collections, annotations and Knowledge Graph.** Group documents, note what matters, and see what they have in common.
- **Compare Documents.** Similarities, differences and contradictions between two or more documents, as a report.
- **Workspace Profiles.** One key switches the model and the collections for one kind of work. Your Settings stay as they are.
- **AI Chat.** Branches, folders, memories you can read and delete, and export to eight formats, among them Word, PowerPoint and PDF. Research Mode (optional) adds web results and names them.
- **Workflows and Quick Actions.** AI tasks in several steps that you run again and again; summaries, key points, translation and a search for duplicates.
- **Past Self.** Shows what you thought about a topic at an earlier time (texts in English), and drafts with the sentence length and tone of your own writing.
- **Smart Inbox and connectors.** Clip web pages with the browser extension. Read Google and Microsoft calendars and mail through your own OAuth app.
- **Backup, sync and encryption.** Scheduled backups, optional AES-256 encryption of the database, and sync between your computers through any shared folder (records, not files or deletions).
- **Plugins, a local REST API and an Android companion** that reads your vault over USB.

The app speaks English, German, Spanish, French, Japanese and Simplified Chinese. It has a dark and a light theme, follows the contrast themes of Windows, and names every control in words.

Every feature in detail: [product documentation](docs/README.md). What does not work yet: [known issues](docs/KNOWN-ISSUES.md).

## Screens

| | |
|---|---|
| [![Ask Your Files: a question, the answer and its source](docs/media/ask-your-files.png)](docs/media/ask-your-files.png) | [![Knowledge Graph: documents and the tags they share](docs/media/knowledge-graph.png)](docs/media/knowledge-graph.png) |
| **Ask Your Files.** The answer, and the page and sentence it comes from. | **Knowledge Graph.** How documents, collections and tags are connected. |
| [![Knowledge Vault in the light theme](docs/media/knowledge-vault-light.png)](docs/media/knowledge-vault-light.png) | [![Semantic Search with its results](docs/media/search.png)](docs/media/search.png) |
| **Knowledge Vault,** in the light theme. | **Semantic Search,** by meaning, by word or both. |

[![The Profiles page: one profile in use, with its model and its collections](docs/media/profiles.png)](docs/media/profiles.png)

**Profiles.** One profile in use, with its model and its collections. The documents in the pictures are samples.

## Models

| Provider | Where it runs | What you need |
|---|---|---|
| **Built-in model** (default) | Your computer | Nothing. Setup downloads Llama 3.2 3B Instruct (about 1.9 GB). It runs on the processor, or on an NVIDIA graphics card with the CUDA 12 Toolkit |
| **Ollama** | Your computer, or a server you name | [Ollama](https://ollama.com) and any of its models |
| **OpenAI** | Cloud | Your API key. GPT-4o mini unless you pick another model |
| **Anthropic** | Cloud | Your API key. Claude Sonnet 5 unless you pick another model |

Hardware Advisor recommends models that fit your memory and graphics card. Optional routing picks a model for each request by cost or quality.

## Privacy

Your documents, conversations and settings stay in `%LOCALAPPDATA%\AgentX` on your computer. Content leaves it only through what you set up or use: a cloud provider, an Ollama server or embedding model elsewhere, Research Mode, the calendar and email connectors, web import, a sync folder (encrypted), or a plugin. The full list is in [What Leaves the Computer and When](docs/README.md#privacy-what-leaves-the-computer-and-when).

Ask Your Files masks email addresses, phone numbers, card numbers and the like before any model sees a passage.

## Download and Install

You need Windows 10 (build 19041 or later) or Windows 11, on x64.

1. Download [`AgentX-Setup-2.5.1-x64.exe`](https://github.com/Git-Rocky-Stack/Agent-X/releases/tag/v2.5.1) (191 MB) and run it. It needs no administrator rights.
2. Follow the five steps of setup. **Download Model** fetches the built-in model.
3. Import a few documents and ask a question.

The installer is code-signed. SmartScreen may still ask you to confirm while a release is new. [How to check a download](docs/RELEASE-SIGNING.md#verifying-a-download).

For a computer without internet access, [build the OFFLINE installer](docs/DEVELOPER-GUIDE.md#115-release-build), which includes the model.

## What's New

- **2.5.1 "Chassis"** repairs a color that stayed wrong after high contrast was switched off, and an error in the log whenever Ollama was not running. [Release notes](docs/v2.5.1-RELEASE-NOTES.md)
- **2.5.0 "Chassis"** moves the app to Windows App SDK 2, the version Microsoft supports. [Release notes](docs/v2.5.0-RELEASE-NOTES.md)
- **2.4.0 "Preset"** makes Workspace Profiles work, searches several collections at once, moves to .NET 10, and takes about 460 MB less space. [Release notes](docs/v2.4.0-RELEASE-NOTES.md)
- **2.3.0 "Solid State"** brings the new look and repairs most of the app: imports become searchable by themselves, citations are checked, and the built-in model is much faster. [Release notes](docs/v2.3.0-RELEASE-NOTES.md)

Finished and not released yet: [Unreleased](CHANGELOG.md#unreleased). Every version: [changelog](CHANGELOG.md).

## Documentation

| For | Read |
|---|---|
| Using the app | [User guide](docs/USER-GUIDE.md), [FAQ](docs/user-guide/faq.md), [troubleshooting](docs/user-guide/troubleshooting.md), [keyboard shortcuts](docs/user-guide/keyboard-shortcuts.md), [glossary](docs/user-guide/glossary.md) |
| Ideas to start from | [Scenarios](docs/user-guide/scenarios/README.md), [templates](docs/user-guide/templates/README.md) |
| Features, settings and data | [Product documentation](docs/README.md), [known issues](docs/KNOWN-ISSUES.md) |
| Working on the code | [Architecture](docs/ARCHITECTURE.md), [developer guide](docs/DEVELOPER-GUIDE.md), [API reference](docs/API-REFERENCE.md), [database schema](DATABASE_SCHEMA.md), [design system](DESIGN.md), [CI](docs/CI.md) |
| Extending it | [Plugin guide](docs/PLUGIN-DEVELOPMENT-GUIDE.md), [REST API and outbound connections](API_ENDPOINTS.md) |
| Trust | [Security policy](SECURITY.md), [release signing](docs/RELEASE-SIGNING.md) |
| AI crawlers | [`llms.txt`](docs/llms.txt), [`long-llms.txt`](docs/long-llms.txt) |

## Build from Source

You need Windows and the .NET 10 SDK, 10.0.405 or later. Always pass the platform: a bare `dotnet build` fails.

```bash
git clone https://github.com/Git-Rocky-Stack/Agent-X.git
cd Agent-X
dotnet build -c Release -p:Platform=x64
dotnet run --project src/AgentX.App -c Release -p:Platform=x64
dotnet test tests/AgentX.Tests -c Release -p:Platform=x64
```

Installers: [product documentation](docs/README.md#build-from-source).

## Contributing

Issues and pull requests are welcome. [CONTRIBUTING.md](CONTRIBUTING.md) lists the checks a change has to pass: a build without warnings, all tests, the coverage floors, `dotnet format`, and every text in all six languages. Please report a vulnerability privately, as [SECURITY.md](SECURITY.md) describes, and follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

[MIT](LICENSE). Copyright (c) 2026 Rocky Elsalaymeh. Built by [Strategia-X](https://strategia-x.com).

The libraries, fonts and AI models keep their own licenses: see [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt). Built with Llama.
