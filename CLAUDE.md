# Agent-X

Local-first AI document intelligence for Windows. Native .NET 10 / WinUI 3 desktop app (`src/AgentX.App`), core library (`src/AgentX.Core`), tests (`tests/AgentX.Tests`), MAUI Android companion (`src/AgentX.Mobile`).

Build: `dotnet build -p:Platform=x64` (a bare `dotnet build` fails with win-anycpu). Tests live in `AgentX.Tests`; after App-project edits, never trust `--no-build` results.

## Design System

Always read `DESIGN.md` before making any visual or UI decisions.
Materials, colors, type, spacing, controls, motion and wording are defined there (Solid State: screwed metal plates, glass displays, rubber keys, lamps; the look of STX-Downloader).
No icons, glyphs, emoji, em dashes or pills on any surface.
Do not deviate without explicit user approval.
In QA mode, flag any code that does not match `DESIGN.md`.
The HighContrast theme is exempt from the hardware look and must stay bound to `SystemColor*` tokens.
Writing style for docs and code comments in this repo: no em dashes, no decorative glyphs, plain ASCII.
