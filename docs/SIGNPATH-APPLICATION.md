# SignPath Foundation - Open-Source Code Signing Application

This document prepares and records Agent-X's application to the
**[SignPath Foundation](https://signpath.org/)** free code-signing program for open-source
projects. The text can be pasted into the application form. What is done so far is in the
[checklist](#9-application-checklist). SignPath Foundation issues a
certificate held in its HSM and signs submitted artifacts through a managed service - the private
key never leaves SignPath, and there is no annual fee for qualifying OSS projects.

> **Why this matters.** Agent-X ships a Windows installer. Without an Authenticode signature,
> Microsoft Defender SmartScreen shows an "Unknown Publisher" warning when it is installed. SignPath
> Foundation signs open-source software at no cost, and this goes together with the keyless
> [cosign + Rekor provenance](RELEASE-SIGNING.md#layer-2---ci-keyless-provenance-cosign--rekor)
> workflow in CI. Authenticode answers *"can Windows trust this publisher?"*; cosign/Rekor
> answers *"can I prove that this file is the one this repository released, unmodified?"* They are
> complementary, not substitutes.

---

## 1. One-paragraph summary (for the form)

Agent-X is a free, MIT-licensed, **local-first AI document-intelligence application for Windows**.
It indexes a user's own documents on the computer, searches them, and answers questions about them
with cited sources. By default the language model runs on the computer as well. There is no telemetry.
Cloud AI providers, web search, and calendar and email sync are optional and off until the user sets
them up. It is built on .NET 10 and WinUI 3 and distributed as a self-contained Windows installer. We
are requesting free Authenticode code signing so that users no longer meet a SmartScreen "Unknown
Publisher" warning when they install it.

---

## 2. Project facts

| Field | Value |
|---|---|
| **Project name** | Agent-X |
| **Description** | Local-first AI document-intelligence desktop app for Windows |
| **Repository** | https://github.com/Git-Rocky-Stack/Agent-X |
| **License** | MIT (OSI-approved) - `LICENSE`, which names the copyright holder |
| **Primary language** | C# (.NET 10), WinUI 3 / Windows App SDK |
| **Maintainer** | The owner of the GitHub account in [section 7](#7-maintainer--contact) |
| **Platform / target** | Windows 10 build 19041+ (x64) |
| **Artifacts to sign** | `AgentX.App.exe` (app) and the Inno Setup installer(s) |
| **Build tooling** | `dotnet publish` (self-contained, win-x64) + Inno Setup 6, via `scripts/build-installers.ps1` |
| **CI** | GitHub Actions - build/test + coverage gate, dependency & locale audits, format gate, browser extension, Android build (all public) |
| **Commercial model** | None. No paid tier and no paywalled features. |

---

## 3. Open-source eligibility

SignPath Foundation requires that the project be genuinely open source and that signed builds be
traceable to public source. Agent-X meets each criterion:

- **OSI-approved license.** MIT. The full license text is in `LICENSE` and is unmodified.
- **Public source, public build.** The entire application source and the installer build script
  (`scripts/build-installers.ps1`, `installer/AgentX-Setup.iss`) are in the public repository.
  There are no private build steps. Dependencies come from public NuGet packages, almost all under
  MIT, Apache-2.0 or BSD licenses. QuestPDF (PDF export) is used under its Community terms, which are
  MIT for open-source projects. A few parts of the installers have terms of their own: the Windows App
  SDK runtime and the Windows SDK assemblies (Microsoft license terms), the GCC runtime libraries that
  come with QuestPDF (GPL 3 with the GCC Runtime Library Exception) and, in the OFFLINE installer, the
  Llama 3.2 model file (Llama 3.2 Community License). `THIRD-PARTY-NOTICES.txt` lists every part with
  its license and is installed with the app.
- **No commercial gating.** The binary is the same software as the source - there is no "pro"
  edition, license server, or feature behind a paywall in the signed artifact.
- **Community benefit.** Agent-X is an alternative to cloud document AI: it can run models on the
  computer (the built-in GGUF model or Ollama) and keeps its data in a local SQLite database that the
  user can encrypt (SQLCipher). With a local model, documents and questions stay on the computer.
  Signing removes a warning that keeps less technical users from installing it.
- **Active and maintained.** The project has a tagged release history, a unit-test suite with a
  coverage gate in CI, security audits (their findings, AX-QA-001 to AX-QA-016 among them, are covered
  in `CHANGELOG.md` under 2.1.2), and a documented release
  process. The signature itself (AX-QA-007) is what this application is for.

---

## 4. Build & reproducibility

Signed artifacts must be traceable to public source. The release build is one script:

1. **Publish.** `dotnet publish src/AgentX.App/AgentX.App.csproj -c Release -r win-x64
   --self-contained true -p:Platform=x64 -p:WindowsPackageType=None` writes to `publish/win-x64/`.
2. **Provenance gate.** Before packaging, `build-installers.ps1` asserts the freshly published
   `AgentX.Core.dll` actually contains the security types `LocalApiSecurity` and
   `ResolveContainedPath`, and prints the source commit. This exists because the public v2.1.1
   asset was built from stale source (finding AX-QA-001); a build without these types now stops.
3. **Package.** Inno Setup 6 compiles two profiles from the same publish output:
   - **SLIM** - `AgentX-Setup-<ver>-x64.exe` (228 MB in 2.1.1; the first-run wizard offers to download
     the model; the GitHub release asset).
   - **OFFLINE** - `AgentX-Setup-<ver>-x64-offline.exe` (2.1 GB in 2.1.1; bundles the local GGUF model;
     hosted on Cloudflare R2).
4. **Hashes.** `installer-output/SHA256SUMS.txt` records the SHA-256 of every installer of the run plus
   the source commit. A release build makes both profiles in one run, so a single signed manifest
   proves the integrity of both regardless of where each is hosted.
5. **Keyless provenance (in CI).** When a release that carries `SHA256SUMS.txt` is published,
   `.github/workflows/release-provenance.yml` cosign-signs the manifest using GitHub's ambient OIDC
   identity (no secrets), records the signature in the public **Rekor** transparency log, and attaches
   the detached signature + certificate to the GitHub release.

**Toolchain:** .NET SDK 10.0.405 or a later 10.0 feature band (`global.json`); package versions fixed in
the project files; Inno Setup 6. A reviewer can rebuild from a clean checkout of a release tag. The
result is the same application but not the same bytes, because signatures and build times differ, so
`SHA256SUMS.txt` identifies the published files and not a rebuild.

**Status, December 2026:** the latest published installer is 2.5.1. It, 2.5.0 and 2.4.0 are signed through
Azure Artifact Signing (see [RELEASE-SIGNING.md](RELEASE-SIGNING.md)); the installers before them were
not signed.

---

## 5. What we need signed

| Artifact | Where | Signing need |
|---|---|---|
| `AgentX.App.exe` | inside both installers | Authenticode - the executed binary |
| `AgentX-Setup-<ver>-x64.exe` (SLIM) | GitHub release | Authenticode - what most users download and run |
| `AgentX-Setup-<ver>-x64-offline.exe` (OFFLINE) | Cloudflare R2 | Authenticode - alternative download |

> **Coordination note (OFFLINE size).** The OFFLINE installer (2.1 GB in 2.1.1) is large because it
> bundles the local model. If the signing service has a per-artifact size limit, the **SLIM**
> installer is the primary asset to sign; we will confirm the OFFLINE path with SignPath or, if
> necessary, restructure so the signed app/installer stub is decoupled from the bundled model.

---

## 6. Proposed signing integration

SignPath Foundation signs via a managed service (the certificate's private key stays in SignPath's
HSM). Two integration paths, in order of preference:

1. **CI submission (preferred).** Add the
   [`signpath/github-action-submit-signing-request`](https://github.com/SignPath/github-action-submit-signing-request)
   step to a release workflow: CI uploads the unsigned `AgentX.App.exe` / installer to SignPath, which
   signs and returns them. This keeps signing automated and auditable, and fits the existing keyless
   provenance job. It needs a workflow that builds the installers, which does not exist yet: today
   `build-installers.ps1` is run by hand.
2. **Portal/API submission (fallback).** The maintainer submits the artifacts produced locally by
   `build-installers.ps1` through the SignPath portal and downloads the signed results.

In `build-installers.ps1` all signing goes through one function, `Invoke-Sign`, which calls `signtool`
today. Local signing with an own certificate stays available.

---

## 7. Maintainer & contact

- **GitHub:** https://github.com/Git-Rocky-Stack
- **Role:** Project owner and sole maintainer
- **Name and e-mail address:** entered in the form only, not kept in this document

---

## 8. Links for the reviewer

- Repository: https://github.com/Git-Rocky-Stack/Agent-X
- License: `LICENSE` (MIT); third-party licenses: `THIRD-PARTY-NOTICES.txt`
- Release process & dual-layer signing model: `docs/RELEASE-SIGNING.md`
- Installer build script: `scripts/build-installers.ps1`
- Inno Setup definition: `installer/AgentX-Setup.iss`
- Keyless provenance workflow: `.github/workflows/release-provenance.yml`
- Security audits and what was done about them: `CHANGELOG.md` (2.1.2)

---

## 9. Application checklist

- [ ] Repository is public and the MIT `LICENSE` is present and unmodified.
- [ ] Submit the application at <https://signpath.org/apply> (or the current Foundation intake URL).
- [ ] Provide the project description from section 1 and the facts table from section 2.
- [ ] Link the repository and `docs/RELEASE-SIGNING.md`.
- [ ] On approval, add the SignPath project/organization/signing-policy slugs to repository secrets
      and wire `signpath/github-action-submit-signing-request` into the release workflow.
- [ ] Record the approval date and certificate subject here for the audit trail.
